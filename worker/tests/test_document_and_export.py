from __future__ import annotations

import hashlib
import tempfile
import unittest
from pathlib import Path

import fitz
from PIL import Image, ImageDraw

from pagesmith_worker.document import apply_page_transform, inspect_document
from pagesmith_worker.engines import (
    parse_alto,
    recognize_document,
    reflow_line_wraps,
    reflow_paragraphs,
    suggest_joined_word,
)
from pagesmith_worker.exporting import export_document


class DocumentAndExportTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.preview = self.root / "preview"
        self.preview.mkdir()

    def tearDown(self) -> None:
        self.temporary.cleanup()

    @staticmethod
    def _progress(_message: str, _current: int, _total: int) -> None:
        return None

    def _create_image(self) -> Path:
        path = self.root / "source.png"
        image = Image.new("RGBA", (800, 400), (255, 255, 255, 0))
        draw = ImageDraw.Draw(image)
        draw.rectangle((30, 40, 760, 360), outline="black", width=4)
        draw.text((70, 100), "PageSmith test document", fill="black")
        image.save(path)
        return path

    def _create_pdf(self) -> Path:
        path = self.root / "source.pdf"
        document = fitz.open()
        for number in (1, 2):
            page = document.new_page()
            page.insert_text((72, 72), f"PDF page {number}")
        document.save(path)
        document.close()
        return path

    def test_image_inspection_preserves_source_and_composites_rgb(self) -> None:
        source = self._create_image()
        before = hashlib.sha256(source.read_bytes()).digest()

        result = inspect_document(source, self.preview, dpi=200, progress=self._progress)

        self.assertEqual(hashlib.sha256(source.read_bytes()).digest(), before)
        self.assertEqual(len(result["pages"]), 1)
        with Image.open(result["pages"][0]["preview_path"]) as preview:
            self.assertEqual(preview.mode, "RGB")

    def test_pdf_inspection_renders_every_page_in_order(self) -> None:
        source = self._create_pdf()

        result = inspect_document(source, self.preview, dpi=200, progress=self._progress)

        self.assertEqual([page["page_number"] for page in result["pages"]], [1, 2])
        self.assertTrue(all(Path(page["preview_path"]).exists() for page in result["pages"]))

    def test_password_pdf_is_rejected(self) -> None:
        source = self._create_pdf()
        protected = self.root / "protected.pdf"
        with fitz.open(source) as document:
            document.save(
                protected,
                encryption=fitz.PDF_ENCRYPT_AES_256,
                owner_pw="owner",
                user_pw="secret",
            )

        with self.assertRaisesRegex(ValueError, "password-protected"):
            inspect_document(
                protected,
                self.preview,
                dpi=200,
                progress=self._progress,
            )

    def test_stub_ocr_and_docx_pdf_exports(self) -> None:
        source = self._create_pdf()
        inspection = inspect_document(
            source, self.preview, dpi=200, progress=self._progress
        )
        result = recognize_document(
            source,
            self.preview,
            inspection["pages"],
            {
                "engine": "stub",
                "profile": "automatic",
                "language": "en",
                "use_gpu": False,
            },
            progress=self._progress,
        )
        result["pages"][0]["text"] = "Edited first page"
        result["pages"][1]["text"] = "Edited second page"

        docx_path = self.root / "output.docx"
        pdf_path = self.root / "output.pdf"
        export_document(
            "docx",
            source,
            docx_path,
            result["pages"],
            False,
            progress=self._progress,
        )
        export_document(
            "pdf",
            source,
            pdf_path,
            result["pages"],
            False,
            progress=self._progress,
        )

        from docx import Document

        docx_text = "\n".join(
            paragraph.text for paragraph in Document(docx_path).paragraphs
        )
        self.assertIn("Edited first page", docx_text)
        with fitz.open(pdf_path) as exported:
            self.assertEqual(exported.page_count, 2)
            extracted = "\n".join(page.get_text() for page in exported)
        self.assertIn("Edited first page", extracted)
        self.assertIn("Edited second page", extracted)

    def test_export_never_overwrites_existing_output_without_confirmation(self) -> None:
        source = self._create_image()
        output = self.root / "output.txt"
        output.write_text("keep", encoding="utf-8")

        with self.assertRaises(FileExistsError):
            export_document(
                "txt",
                source,
                output,
                [{"page_number": 1, "text": "replace"}],
                False,
                progress=self._progress,
            )
        self.assertEqual(output.read_text(encoding="utf-8"), "keep")

    def test_layered_pdf_contains_source_and_transcription_groups(self) -> None:
        source = self._create_pdf()
        inspection = inspect_document(
            source, self.preview, dpi=200, progress=self._progress
        )
        pages = inspection["pages"]
        pages[0]["text"] = "First corrected transcription\n• Bullet item\nTable cell"
        pages[0]["formatted_xaml"] = _formatted_xaml()
        pages[1]["text"] = "Second corrected transcription"
        output = self.root / "layered.pdf"

        export_document(
            "layered-pdf",
            source,
            output,
            pages,
            False,
            progress=self._progress,
        )

        with fitz.open(output) as document:
            self.assertEqual(document.page_count, 2)
            groups = {
                group["name"]: group
                for group in document.get_ocgs().values()
            }
            self.assertEqual(
                sorted(groups),
                ["Editable Transcription", "Original Source"],
            )
            self.assertTrue(groups["Original Source"]["on"])
            self.assertFalse(groups["Editable Transcription"]["on"])
            with fitz.open(source) as original:
                for exported_page, source_page in zip(document, original):
                    self.assertAlmostEqual(
                        exported_page.rect.width, source_page.rect.width
                    )
                    self.assertAlmostEqual(
                        exported_page.rect.height, source_page.rect.height
                    )
            text_while_hidden = "\n".join(page.get_text() for page in document)
            self.assertNotIn("First corrected transcription", text_while_hidden)
            transcription_xrefs = [
                xref
                for xref, group in document.get_ocgs().items()
                if group["name"] == "Editable Transcription"
            ]
            document.set_layer(
                -1,
                basestate="ON",
                on=transcription_xrefs,
                off=[],
            )
            toggled_output = self.root / "layered-toggled.pdf"
            document.save(toggled_output)
            with fitz.open(toggled_output) as toggled:
                text = "\n".join(page.get_text() for page in toggled)
                self.assertIn("First corrected transcription", text)
                self.assertIn("Second corrected transcription", text)
            self.assertTrue(document.get_ocgs())

    def test_docx_preserves_lists_and_tables_from_wpf_xaml(self) -> None:
        source = self._create_pdf()
        inspection = inspect_document(
            source, self.preview, dpi=200, progress=self._progress
        )
        pages = inspection["pages"][:1]
        pages[0]["text"] = "Intro\nBullet item\nA\nB"
        pages[0]["formatted_xaml"] = _formatted_xaml()
        output = self.root / "formatted.docx"

        export_document(
            "docx",
            source,
            output,
            pages,
            False,
            progress=self._progress,
        )

        from docx import Document

        document = Document(output)
        self.assertTrue(
            any("Bullet item" in paragraph.text for paragraph in document.paragraphs)
        )
        self.assertEqual(len(document.tables), 1)
        self.assertEqual(document.tables[0].cell(0, 0).text, "A")
        self.assertEqual(document.tables[0].cell(0, 1).text, "B")

    def test_rotate_and_crop_create_only_derivatives(self) -> None:
        source = self._create_image()
        before = hashlib.sha256(source.read_bytes()).digest()
        transformed = self.root / "transformed.png"

        apply_page_transform(source, transformed, 90, [20, 30, 400, 200])

        self.assertTrue(transformed.exists())
        self.assertEqual(hashlib.sha256(source.read_bytes()).digest(), before)
        with Image.open(transformed) as image:
            self.assertEqual(image.size, (200, 400))

    def test_line_reflow_preserves_paragraph_breaks(self) -> None:
        self.assertEqual(
            reflow_line_wraps(
                "This is the first\nwrapped line.\n\nThis is a second para-\ngraph.\n"
            ),
            "This is the first wrapped line.\n\nThis is a second paragraph.\n",
        )

    def test_ocr_can_preserve_original_line_breaks(self) -> None:
        source = self._create_image()
        inspection = inspect_document(
            source, self.preview, dpi=200, progress=self._progress
        )

        result = recognize_document(
            source,
            self.preview,
            inspection["pages"],
            {
                "engine": "stub",
                "profile": "automatic",
                "language": "en",
                "use_gpu": False,
                "reflow_line_wraps": False,
            },
            progress=self._progress,
        )

        self.assertIn(
            f"PageSmith controlled OCR stub for page-0001.png",
            result["pages"][0]["text"],
        )

    def test_alto_regions_preserve_paragraph_boundaries(self) -> None:
        alto = self.root / "sample.xml"
        alto.write_text(
            """<?xml version=\"1.0\" encoding=\"utf-8\"?>
            <alto xmlns=\"http://www.loc.gov/standards/alto/ns-v4#\">
              <Layout><Page><PrintSpace>
                <TextBlock HPOS=\"20\" VPOS=\"20\" WIDTH=\"400\" HEIGHT=\"120\">
                  <TextLine HPOS=\"20\" VPOS=\"20\" WIDTH=\"180\" HEIGHT=\"30\"><String CONTENT=\"First line\" WC=\"0.90\"/></TextLine>
                  <TextLine HPOS=\"20\" VPOS=\"60\" WIDTH=\"200\" HEIGHT=\"30\"><String CONTENT=\"continues\" WC=\"0.88\"/></TextLine>
                </TextBlock>
                <TextBlock HPOS=\"20\" VPOS=\"300\" WIDTH=\"400\" HEIGHT=\"80\">
                  <TextLine HPOS=\"20\" VPOS=\"300\" WIDTH=\"190\" HEIGHT=\"30\"><String CONTENT=\"Second paragraph\" WC=\"0.91\"/></TextLine>
                </TextBlock>
              </PrintSpace></Page></Layout>
            </alto>""",
            encoding="utf-8",
        )

        parsed = parse_alto(alto)

        self.assertEqual(
            parsed["paragraphs"],
            [["First line", "continues"], ["Second paragraph"]],
        )
        self.assertAlmostEqual(parsed["words"][0]["confidence"], 0.90)
        self.assertEqual(
            reflow_paragraphs(parsed["paragraphs"]),
            "First line continues\n\nSecond paragraph\n",
        )

    def test_alto_indentation_starts_a_new_paragraph(self) -> None:
        alto = self.root / "indented.xml"
        alto.write_text(
            """<?xml version=\"1.0\" encoding=\"utf-8\"?>
            <alto xmlns=\"http://www.loc.gov/standards/alto/ns-v4#\">
              <Layout><Page><PrintSpace>
                <TextBlock HPOS=\"20\" VPOS=\"20\" WIDTH=\"500\" HEIGHT=\"180\">
                  <TextLine HPOS=\"20\" VPOS=\"20\" WIDTH=\"300\" HEIGHT=\"30\"><String CONTENT=\"First line\"/></TextLine>
                  <TextLine HPOS=\"22\" VPOS=\"65\" WIDTH=\"320\" HEIGHT=\"30\"><String CONTENT=\"of the first paragraph.\"/></TextLine>
                  <TextLine HPOS=\"90\" VPOS=\"110\" WIDTH=\"300\" HEIGHT=\"30\"><String CONTENT=\"Indented new paragraph\"/></TextLine>
                  <TextLine HPOS=\"21\" VPOS=\"155\" WIDTH=\"320\" HEIGHT=\"30\"><String CONTENT=\"continues at the margin.\"/></TextLine>
                </TextBlock>
              </PrintSpace></Page></Layout>
            </alto>""",
            encoding="utf-8",
        )

        parsed = parse_alto(alto)

        self.assertEqual(
            parsed["paragraphs"],
            [
                ["First line", "of the first paragraph."],
                ["Indented new paragraph", "continues at the margin."],
            ],
        )

    def test_joined_word_suggestion_is_review_only(self) -> None:
        self.assertEqual(suggest_joined_word("showingas"), "showing as")
        self.assertIsNone(suggest_joined_word("grandparents"))


if __name__ == "__main__":
    unittest.main()


def _formatted_xaml() -> str:
    return """<FlowDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">
      <Paragraph><Run FontWeight=\"Bold\">First corrected transcription</Run></Paragraph>
      <List MarkerStyle=\"Disc\"><ListItem><Paragraph><Run>Bullet item</Run></Paragraph></ListItem></List>
      <Table>
        <Table.Columns><TableColumn Width=\"1*\"/><TableColumn Width=\"1*\"/></Table.Columns>
        <TableRowGroup><TableRow>
          <TableCell><Paragraph><Run>A</Run></Paragraph></TableCell>
          <TableCell><Paragraph><Run>B</Run></Paragraph></TableCell>
        </TableRow></TableRowGroup>
      </Table>
    </FlowDocument>"""
