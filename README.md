# PageSmith

PageSmith is a Windows desktop OCR review application for images and PDFs.
It keeps source documents unchanged, runs OCR locally, and lets the user edit
and export the draft transcription.

The tracked product requirements, architecture, deliverables, checkpoints, and
acceptance scenarios are in [OCR_SPEC.md](OCR_SPEC.md).

## Features

- JPG/JPEG, PNG, TIFF/TIF, BMP, WebP, and multipage PDF input
- Local Kraken, Windows OCR, and PaddleOCR engine adapters
- Automatic and manual document profiles
- Per-file progress, cancellation, and ordered batch processing
- PDF page thumbnails, page navigation, zoom, rotate, and crop
- Rich editable transcription with bold, italic, bullet lists, numbered lists,
  tables, and word-confidence highlighting
- Wrapped editable transcription with paragraph and line-break preservation
- Windows spell checking plus review suggestions for words joined by OCR
- Safe TXT, DOCX, searchable-PDF, and two-layer PDF export
- Dark theme that defaults to the Windows app theme, large-text controls,
  keyboard shortcuts, and drag-and-drop
- Optional line-wrap reflow that creates paragraphs from adjacent OCR lines
- CPU fallback and no cloud OCR upload

## Prerequisites

- Windows 10 or 11 x64
- .NET 11 SDK for development
- Python 3.12
- Internet access during initial package/model installation

Document recognition runs locally after the selected runtime and models are
available.

## Development setup

From PowerShell:

```powershell
.\scripts\bootstrap-worker.ps1 -Kraken -DownloadKrakenModel
dotnet build PageSmith.sln
dotnet run --project src\PageSmith.App\PageSmith.App.csproj
```

To install PaddleOCR in an isolated environment:

```powershell
.\scripts\bootstrap-worker.ps1 -Paddle
```

PaddleOCR is intentionally isolated from Kraken because the current packages
have incompatible Click requirements. The desktop application detects
`.venv-paddle` and uses it only for Paddle jobs.

Windows OCR requires the `winsdk` dependency from `worker\requirements.txt`
and an installed Windows OCR language pack.

## VS Code

Open the repository folder in VS Code and install the recommended C# and Python
extensions. The workspace configuration provides:

- `Ctrl+Shift+B` - build the WPF app and class libraries.
- **Tasks: Run Test Task** - run all .NET and Python tests.
- `F5` - launch the WPF app with the .NET debugger.
- **PageSmith: debug worker tests** - debug the Python worker tests.
- **PageSmith: worker health** - print all local engine availability.

The configured tasks use `scripts\vscode-tool.ps1`, which finds `dotnet` on
`PATH` or in the per-user .NET installation and uses the repository's
`.venv` for Python. The selected Python interpreter is also exposed to the VS
Code Test Explorer.

## Engines

The profile matrix is configurable and engine-overridable in the UI:

| Profile | Default route |
| --- | --- |
| Automatic / mixed | Kraken, then PaddleOCR, then Windows OCR |
| Printed / typed | Windows OCR, then PaddleOCR, then Kraken |
| Handwritten | Kraken |
| Newspaper / forms / book | PaddleOCR, then Kraken/Windows OCR |

The controlled stub engine is for workflow testing only and is not a production
recognition engine.

The ribbon's **Reflow wraps** option is enabled by default. It joins adjacent
OCR lines with spaces, joins common hyphenated line endings, and uses Kraken's
ALTO region boundaries plus unusually large vertical gaps to create paragraph
breaks. A line indented noticeably beyond the block's baseline margin also
starts a paragraph. Blank-line paragraph boundaries are retained for engines
without layout metadata. Turn it off before recognition to retain every source
line break.

The **Spell check** option enables the Windows spelling dictionary in the
editable transcription pane. Kraken words that are likely accidental joins
are additionally highlighted in blue and listed in Confidence review with a
suggested split. Select a suggestion and use **Apply suggestion** to update the
text explicitly; PageSmith never applies spelling or word-split changes
silently.

Use the transcription toolbar's **Check spelling** button to review ordinary
dictionary errors one at a time. PageSmith selects the next misspelling and
opens its suggestion menu. Choose a suggestion or **Ignore All** to continue,
choose **Skip this error** to move forward without changing it, and choose
**Stop spelling check (Esc)** or press Esc to cancel the guided review.

**Layered PDF** export creates a review document with two PDF Optional Content
Groups: **Original Source** and **Editable Transcription**. The layers are
overlaid, the transcription is hidden by default, and every page retains the
source page dimensions. PDF viewers that support layers can show, hide, or
inspect either group independently.
The transcription editor uses native WPF RichTextBox formatting. Bold, italic,
bullets, numbered lists, and tables are stored per page and retained in DOCX
and layered PDF exports. Searchable PDF intentionally keeps hidden searchable
text instead of visual formatting.

The Kraken adapter runs the same command pipeline as the original launcher:
`kraken -a -i page.png output.xml segment -bl ocr -m medium.safetensors`.
The ALTO serializer preserves Kraken's CLI inference defaults while exposing
line geometry, region boundaries, and confidence values. No additional OCR
pass is required.

## Tests

```powershell
$env:PYTHONPATH = (Join-Path $PWD 'worker')
.\.venv\Scripts\python.exe -m unittest discover -s worker\tests -v
dotnet test PageSmith.sln
```

The current worker tests cover image preparation, multipage PDF rendering,
password-protected PDF rejection, source preservation, OCR workflow, rotate,
crop, exclusive output behavior, DOCX export, and searchable-PDF export.

## Packaging

Create a self-contained Windows application archive:

```powershell
.\scripts\publish.ps1
```

The resulting archive contains the self-contained WPF application, worker
source, setup script, requirements, and notices. On the target PC, extract the
archive and run:

```powershell
.\bootstrap-worker.ps1 -Kraken -DownloadKrakenModel -Paddle
.\PageSmith.App.exe
```

Python OCR packages and downloaded models are not embedded in the archive.
This keeps the application shell distributable without silently downloading or
uploading OCR data and lets the user choose optional engines.

## Privacy

OCR and export are local. PageSmith does not upload source pages or recognized
text. Installing Python packages or downloading models does require network
access. Model cache files are stored in `%USERPROFILE%\.pagesmith\models`;
PaddleOCR uses its own cache under `%USERPROFILE%\.paddlex`.

## Limitations

- English is the implemented initial language profile.
- OCR output remains a draft and requires manual review.
- Confidence values are unavailable for Windows OCR.
- Searchable PDF text is present as an invisible selectable layer and may not
  preserve exact visual glyph placement after manual editing.
- TIFF input uses the first frame.
- PaddleOCR package/runtime compatibility is reported as a health/error state
  when a selected environment cannot execute.
- Real-world handwriting/newspaper accuracy requires representative sample
  documents and benchmark ground truth before a release-quality claim.

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) before redistributing the
application, engines, or models.
