# PageSmith OCR specification

## Purpose and scope

This specification describes the existing Windows OCR tool and its observable
behavior so that an AI agent or developer can build another implementation.
It also records the user's proposed graphical interface separately. The current
tool is a script and launcher, not a full desktop editor.

The tool converts scanned handwriting or printed text in image files and PDFs
into editable plain text. OCR output is a draft: words, punctuation, names, and
reading order can be wrong and need human review.

An alternative implementation may use a different language, user interface,
OCR engine, or packaging approach. It should preserve the applicable user-facing
behavior below; it need not reproduce the current internal commands or file
layout. No particular transcription accuracy is guaranteed.

## Current tool: input and interaction

- Runs on Windows. The provided launcher accepts one or more file paths,
  including by dragging files onto it. When started without paths, it opens a
  multi-file chooser. Canceling the chooser makes no changes.
- Accepts PDF, JPG, JPEG, PNG, TIFF, TIF, BMP, and WebP files, with extensions
  matched without regard to case. TIFF processing currently uses only the first
  frame.
- Processes selected files independently and in the order supplied. A failure
  in one file is reported and does not prevent attempts on subsequent files.
- Processes every page of a PDF in page order. A PDF that requires a password
  must be unlocked before processing; an empty PDF is rejected.
- Does not modify source files. OCR processing runs locally and does not upload
  document contents. Installing dependencies may require internet access.
- Reports which file is being processed, page progress for PDFs, the output
  location, and errors. The command-line process returns a nonzero exit status
  if any selected file fails.

## Current tool: processing

For each image, the tool applies EXIF orientation, composites transparency over
white, and converts the image to RGB for processing. Each PDF page is rendered
to an image at 200 DPI. Temporary page images and intermediate OCR output are
created in a temporary directory, removed after processing, and not treated as
the user's deliverables.

The current recognition pipeline segments page images into text lines and
recognizes the lines using Kraken. It can handle handwriting and printed or
typed text, including mixed pages. It performs no assistant-based interpretation,
name correction, or manual proofreading.

The implementation uses the following components:

- Python 3.12; Pillow for image preparation; PyMuPDF for PDF rendering.
- Kraken 7.3, its bundled `blla.mlmodel` baseline segmenter, and the PP-OCRv6
  medium multilingual handwriting/print recognition model,
  `medium.safetensors`.
- Model source: <https://zenodo.org/records/21788410>; model license: Apache
  License 2.0. Redistributors should check applicable licenses and notices for
  all bundled components.

These are details of the current implementation, not a requirement that every
alternative use Kraken. A replacement should document any meaningful changes in
supported formats, language coverage, processing location, or output behavior.

## Current tool: output and safety

- Produces one UTF-8 plain-text file per input, adjacent to the source file.
- For `example.jpg` or `example.pdf`, the first candidate is `example.ocr.txt`.
  If that name already exists, it uses `example.ocr-2.txt`, then
  `example.ocr-3.txt`, and so on. It creates output exclusively and never
  overwrites an existing file.
- Image output contains the recognized text followed by a newline.
- PDF output combines all pages into one text file, in order. Each page starts
  with `--- Page N ---`, a blank line, and the page's text; page sections are
  separated by a blank line.
- A file is written only after processing all its pages. A recognition failure
  is reported rather than silently presenting partial output as complete.
- Missing input files, unsupported formats, missing models, unreadable or
  password-protected PDFs, OCR failures, and output write errors should produce
  actionable errors. Avoid silent failure and do not replace the input.

## Approved Windows graphical interface

The graphical implementation will provide:

- An icon ribbon to open an image or PDF, start transcription, export output,
  select OCR engines, and access review tools.
- A source preview on the left and recognized text in an editable pane on the
  right.
- An editable transcription so a person can correct recognition mistakes
  before saving.
- PDF page thumbnails and navigation, with the displayed page clearly
  identified.
- Rotate and crop controls that create processing derivatives without changing
  the source.
- Synchronized source/result review with confidence highlights and details.
- Copy-to-clipboard, TXT, DOCX, searchable-PDF, and two-layer PDF export
  actions.
- Dark and light themes, zoom controls, and large-text-compatible layout. The
  initial theme defaults to the Windows app theme.
- A reflow option that joins wrapped OCR lines into paragraphs while preserving
  blank-line paragraph boundaries. Kraken reflow uses ALTO text-block regions
  and unusually large vertical gaps as paragraph signals.
- The editable transcription supports rich formatting: bold, italic, bullet
  lists, numbered lists, and two-column tables. Formatting is retained in DOCX
  and layered PDF exports; searchable PDF remains a hidden selectable-text
  layer by design.
- Scroll-wheel zoom on the loaded source preview, with the zoom range clamped
  for readable interaction.

For PDFs, the interface needs page navigation so the user can inspect all
pages. It should make clear which page is displayed and preserve edits when
navigating. The OCR work should not freeze the interface, and progress and
errors should be visible. Opening a different file or closing the application
must not silently discard unsaved edits; saving should allow the user to select
an output location and must not overwrite an existing file without confirmation.

The initial desktop release is one file at a time. Batch queue support is a
subsequent implementation slice. Batch processing must retain the existing
per-file independence and ordering behavior.

## Approved implementation plan

This section is the working project plan. It records goals, architectural
decisions, deliverables, checkpoints, and progress. Historical behavioral
requirements above remain the source of truth unless a dated decision in this
section explicitly replaces them.

### Product goals

1. Provide a practical Windows GUI for reviewing OCR from handwritten,
   printed, newspaper, form/table, and book/article pages.
2. Keep document inference local. Models may be downloaded on first use, but
   document images and recognized text must not be uploaded by the app.
3. Support GPU acceleration where available while retaining CPU fallback.
4. Treat OCR output as a draft and make low-confidence review efficient.
5. Preserve source files, protect edits, avoid accidental overwrites, and
   report actionable failures.
6. Select sensible OCR defaults by document profile while allowing the user
   to override the engine.
7. Measure real accuracy and reading order; successful execution is not an
   acceptable substitute for quality assessment.

### Product scope

- Primary application: Windows desktop GUI.
- OCR language: English for the initial release.
- Input formats: PDF, JPG/JPEG, PNG, TIFF/TIF, BMP, and WebP, case-insensitively.
- Document profiles:
  - Automatic
  - Printed / typed
  - Handwritten
  - Newspaper / dense layout
  - Forms / tables
  - Book / article
- Initial workflow: one open file at a time.
- Later workflow: ordered batch queue with per-file status and failure prompts.

The first release is considered complete only when the core review and export
features are implemented and the applicable acceptance scenarios pass. Batch
processing and final packaging are separate checkpoints because the initial
workflow is explicitly single-file.

### Architecture decision

The approved architecture is a .NET 11 WPF desktop shell with a Python 3.12 OCR
worker. WPF was selected for mature Windows desktop behavior, high-DPI and
large-text support, native file interaction, and a well-supported asynchronous
MVVM architecture. Python was selected because it is the natural runtime for
Kraken and allows free engine candidates to be evaluated without coupling
them to the GUI.

OCR runs out of process for crash and GPU isolation. The UI and worker exchange
structured requests and events for:

- Worker health and engine/model availability
- Job start, progress, result, warning, failure, and cancellation
- Page and region geometry
- Recognized words and confidence values
- Temporary-file cleanup status

The worker boundary must expose an engine adapter rather than embedding one
engine in the application:

- `PrepareDocument`
- `DetectLayout`
- `RecognizeLine`
- `RecognizePage`
- `Cancel`
- `HealthCheck`

Preferred packaging candidates are per-user MSIX and portable ZIP. The choice
is deferred until installer size, model updates, GPU runtime behavior, and
enterprise compatibility have been tested.

### OCR engine strategy

All evaluated engines must be free to use for the intended distribution and
must have reviewed license notices. Initial candidates are:

1. **Kraken 7.3** for handwriting and mixed handwriting/print.
2. **PaddleOCR / PP-OCR** for speed and layout-aware printed or newspaper text.
3. **Windows OCR** for fast typed-text recognition when the required Windows
   language pack is available.
4. **TrOCR or an equivalent transformer engine**, only if handwriting
   benchmarks justify its model and latency cost.

Initial benchmark routes, not fixed product guarantees:

| Profile | Preferred candidate | Fallback candidate |
| --- | --- | --- |
| Printed / typed | Windows OCR or PaddleOCR | Kraken |
| Handwritten | Kraken | Transformer engine |
| Automatic / mixed | Kraken | PaddleOCR, then Windows OCR |
| Newspaper / dense | PaddleOCR / layout-aware engine | Kraken segmentation |
| Forms / tables | Layout-aware engine | Region OCR with line-order correction |
| Book / article | Column-aware engine | Column sorting with Kraken |

Automatic mode should explain its selected profile and engine. It is a review
aid, not a guarantee that a page's document type has been classified
correctly. The user can always override the selected engine.

### Page and editing model

Each page has:

- An immutable source reference and derived preview.
- A derived OCR image that is never written over the source.
- Editable text owned by that page.
- Region, line, word, and confidence records when supplied by the engine.
- A per-page dirty state.
- A status: pending, preparing, processing, ready, warning, failed, or
  cancelled.

Navigation must preserve edits. PDF exports are assembled page by page in source
order. PDF TXT output retains the numbered page headings defined above. Manual
edits take precedence over stale OCR output in every export.

### Model management

- Download a model only after the user selects or confirms the associated
  profile/engine.
- Display the model name, license summary, download size, and cache destination.
- Verify an available checksum or signature.
- Detect incomplete or corrupt models and provide retry/remove controls.
- Cache models in application data rather than in source documents.
- Keep document content and OCR output out of model-download telemetry.
- Record local diagnostics without embedding recognized text.

### Save and export rules

The approved behavior combines automatic adjacent output with explicit Save
As:

- Default output uses `name.ocr.txt`, then `name.ocr-2.txt`, and so on.
- Automatic output uses exclusive file creation and never overwrites.
- Save As permits a selected destination but asks before overwriting.
- A save operation can never target and replace the source file silently.
- Unsaved changes are tracked after OCR and manual editing.
- Switching files or closing prompts to save, discard, or cancel.
- TXT is UTF-8 and uses the specified PDF page headings.
- DOCX preserves page headings, paragraphs, and line breaks.
- Searchable PDF preserves visible source pages and adds selectable OCR text
  over them. The chosen output resolution must be recorded after testing
  quality and file size.
- Layered PDF export overlays the original source and corrected transcription
  on pages matching the source dimensions. It assigns them to independently
  toggleable PDF Optional Content Groups named `Original Source` and
  `Editable Transcription`; the transcription group is hidden by default.

### Confidence and source synchronization

- Store confidence values, or an explicit unavailable state, per recognized
  word.
- Highlight words below an adjustable warning threshold.
- Show recognized text and confidence in a tooltip.
- Show page and document confidence summaries.
- The editable transcription pane remains light in dark mode for predictable
  reading and editing contrast.
- Keep confidence separate from correctness; it is a review priority, not a
  guarantee.
- Selecting an OCR region can focus its page and text area.
- After edits, any original source coordinates remain review metadata and must
  not be represented as exact coordinates for newly inserted text.

### Error and cancellation requirements

In addition to the existing errors, the GUI must report:

- Missing/incomplete/corrupt worker runtime or model.
- Unsupported GPU initialization and a successful or failed CPU fallback.
- PDF rendering failure.
- DOCX or searchable-PDF export failure.
- Worker crash or unresponsive worker.
- User cancellation and temporary-file cleanup.
- Disk or permission failure.

Cancellation must stop work and remove temporary artifacts safely. No failed
file or failed page is to be presented as a complete result.

### Accessibility and appearance

- Keyboard access for open, OCR, copy, save, cancel, page navigation, and
  queue actions.
- High-DPI, zoom, resizable panes, and large-text-compatible layouts.
- Theme-aware focus indicators and controls.
- Confidence indicators use text or icons in addition to color.
- Screen-reader support is a checkpoint after the WPF prototype and must be
  verified before it is claimed.

## Roadmap and checkpoints

Status values are `Not started`, `In progress`, `Blocked`, and `Complete`.
Update this section in the same change that completes or changes a checkpoint.

### Phase 1: Core desktop shell

**Status:** Complete

**Goal:** Open a supported image or PDF, show it, run a controlled OCR stub, edit
the result, and save safely without freezing the UI.

**Deliverables:**

- .NET 11 WPF solution using MVVM.
- Image/PDF preview, page navigation, editable result pane, and zoom.
- Structured Python worker protocol with progress and cancellation.
- EXIF orientation, transparency compositing, and RGB preparation.
- Unsaved-change, Save As, and exclusive adjacent-output handling.
- UTF-8 TXT export.
- Automated workflow tests using a controlled OCR stub.

**Checkpoint:** A user can open an image or multipage PDF, invoke the stub OCR,
edit page text, navigate without losing edits, cancel work, and save with no
source or existing-file overwrite.

### Phase 2: OCR integration

**Status:** Complete

**Goal:** Replace stub recognition with a local, installable OCR route.

**Deliverables:**

- Python 3.12 OCR worker.
- Kraken integration using the models identified in the current-tool section.
- Image/PDF page extraction and ordered aggregation.
- Model download, verification, cache, repair, and missing-model errors.
- GPU attempt with CPU fallback.
- Temporary-file cleanup and actionable worker failures.

**Checkpoint:** Supported files process locally with visible progress; all
existing processing/output rules pass using Kraken, and a GPU failure does not
prevent CPU processing.

### Phase 3: Profiles and engine benchmarks

**Status:** In progress

**Goal:** Choose evidence-based profile defaults while retaining explicit user
override.

**Deliverables:**

- Engine adapters and health checks for at least Kraken, a layout-aware
  printed-text engine, and Windows OCR.
- Document profile selection and engine override.
- Fixed sample set covering the document categories in this spec.
- Accuracy, reading-order, speed, peak memory, GPU/CPU, and failure-rate
  measurements.
- License and redistribution review for each included model and runtime.

**Checkpoint:** Each profile has a measured default and fallback. A failed or
unavailable engine produces a clear error or fallback prompt; no document is
sent to a cloud service.

### Phase 4: Review and export

**Status:** Complete

**Goal:** Make manual correction and export practical for real documents.

**Deliverables:**

- Page thumbnails, synchronized source/result navigation, and region review.
- Confidence highlighting, tooltips, thresholds, and page/document summaries.
- Rotate and crop derivatives.
- DOCX export preserving page headings, paragraphs, and line breaks.
- Searchable PDF export with a visible source and selectable text layer.
- Copy-to-clipboard and theme/large-text controls.

**Checkpoint:** Edits, confidence navigation, crop/rotation, and all three
export formats agree on page order and contain the user's corrected text.

### Phase 5: Batch queue and packaging

**Status:** In progress

**Goal:** Extend the validated single-file workflow to multiple files and
produce a deployable Windows package.

**Deliverables:**

- Ordered batch queue and per-file status.
- Prompt to continue after a file failure, with skip/cancel controls.
- MSIX and/or portable packaging evaluation and selected release path.
- Signed/disclosed engine and model assets as required.
- Final keyboard, theme, high-DPI, accessibility, and cleanup checks.

**Checkpoint:** The batch scenarios pass, including one invalid input, and the
chosen package installs/runs on a clean supported Windows environment.

### Progress log

| Date | Checkpoint | Status | Notes |
| --- | --- | --- | --- |
| 2026-12-19 | Product and implementation plan approved | Complete | WPF/.NET 11 shell, Python worker, local inference, profile routing, review tools, and phased delivery recorded in this spec. |
| 2026-12-19 | Core WPF/Python contract | Complete | Structured inspect/OCR/export requests, progress events, cancellation, and worker health checks are implemented. |
| 2026-12-19 | Worker and .NET automated tests | Complete | 8 Python workflow/export/reflow tests and 14 .NET output/document-rule/cancellation/zoom tests pass. |
| 2026-12-19 | Ribbon and wheel zoom | Complete | The top toolbar is grouped as an icon ribbon, and scroll-wheel input over a loaded source preview adjusts zoom by 10% steps between 25% and 400%. |
| 2026-12-19 | Desktop OCR end-to-end smoke | Complete | The running UI opened a PNG, completed local Kraken OCR, exposed confidence values, accepted edited text, and displayed the unsaved-change guard. |
| 2026-12-19 | Engine adapter smoke | Complete | Kraken, Windows OCR, and isolated PaddleOCR executed through the local worker; PaddleOCR required MKL-DNN to be disabled on the tested Windows CPU runtime. |
| 2026-12-19 | Kraken CLI parity | Complete | Handwritten/Kraken now executes the original `kraken -i ... segment -bl ocr -m medium.safetensors` pipeline. The prior in-process API path changed bidirectional-reordering and line-extraction defaults and produced different low-confidence text on the same image. |
| 2026-12-19 | Kraken paragraph geometry | Complete | Kraken uses ALTO output from the same CLI pipeline to retain line confidence, BLLA text-block region boundaries, and large-gap paragraph signals for reflow without a second OCR pass. |
| 2026-12-19 | Self-contained release package | Complete | `scripts\publish.ps1` produced a win-x64 archive; its published executable started without machine-wide .NET. |
| 2026-12-19 | Profile accuracy benchmark | In progress | Engine smoke results are recorded, but real handwritten/newspaper/form/book samples and ground truth are still required before default-route accuracy claims. |
| 2026-12-19 | Clean-machine engine bootstrap | In progress | Bootstrap and portable packaging scripts are implemented; a clean-machine run with freshly downloaded optional engines remains to be performed. |

### Decisions requiring evidence

These are not unresolved product ambiguities; they are decisions intentionally
deferred until a working prototype or benchmark can provide evidence:

- Use 200 DPI or 300 DPI for OCR input.
- Choose profile defaults after the documented engine benchmark.
- Choose MSIX, portable ZIP, or both as distribution formats.
- Choose searchable-PDF output resolution based on quality and file size.
- Choose whether a transformer handwriting engine is worthwhile.
- Decide when and whether screen-reader support is supportable and verified.

## Acceptance scenarios

Implementations can use controlled OCR stubs to verify workflow independently
of recognition accuracy, then use real sample documents for end-to-end checks.

1. Select an image containing text. It is processed locally, its source remains
   unchanged, and an editable UTF-8 text result is produced.
2. Select a PDF with multiple pages. All pages are processed in order and the
   single output includes the correct numbered page headings.
3. Process multiple inputs, including one invalid input. The error is visible,
   other inputs are still attempted, and the overall result indicates failure.
4. Repeat a transcription where the default output already exists. The
   existing file remains unchanged and a new numbered output is created.
5. Try a password-protected PDF or a missing model. The user sees the problem;
   no successful-looking output is created for that input.
6. For a graphical implementation, preview an image and each PDF page, start
   OCR, edit the result, navigate between pages, and save the edited text.
   Verify that edits survive navigation and that unsaved-change and overwrite
   protections work.
7. Select a document profile, then override the selected OCR engine. Verify
   that progress, diagnostics, and exported text identify the actual route.
8. Crop or rotate a page, then run OCR. Verify that the source file is unchanged
   byte for byte and later exports reflect the manual edits.
9. Export edited OCR to DOCX and searchable PDF. Verify page order, corrected
   text, paragraphs, line breaks, and selectable PDF text.
10. Disable GPU use or force GPU initialization failure. Verify that a clear
    message is shown and CPU fallback either succeeds or reports an actionable
    failure.
11. Cancel OCR. Verify that the UI remains responsive, work stops, temporary
    files are cleaned, and no complete-looking output is produced.
12. Process a batch containing a bad file. Verify the user is prompted to
    continue, and the selected files that follow are handled independently.

Quality assessment should compare output with source pages, including difficult
handwriting and printed text. Exact OCR wording is model-dependent; successful
execution alone does not establish accuracy.
