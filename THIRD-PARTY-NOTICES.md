# Third-party notices

PageSmith includes or can interoperate with third-party software. Before
redistribution, verify current package versions and preserve the required
license and attribution notices for every distributed artifact.

## Python and application libraries

- **Kraken 7.3** — Apache License 2.0  
  <https://pypi.org/project/kraken/>
- **PP-OCRv6 medium model** — Apache License 2.0 according to the model record  
  <https://zenodo.org/records/21788410>
- **Pillow** — HPND-style license  
  <https://python-pillow.org/>
- **PyMuPDF** — dual licensing; evaluate redistribution terms  
  <https://pymupdf.readthedocs.io/>
- **python-docx** — MIT License  
  <https://python-docx.readthedocs.io/>
- **PaddleOCR and PaddlePaddle** — Apache License 2.0  
  <https://github.com/PaddlePaddle/PaddleOCR>
- **Windows SDK Python bindings (`winsdk`)** — see package terms  
  <https://pypi.org/project/winsdk/>
- **wordninja** — MIT License  
  <https://pypi.org/project/wordninja/>
- **PyTorch and related Kraken dependencies** — BSD/third-party notices are
  included by their distributions.

## .NET

PageSmith targets .NET 11. Self-contained .NET distributions include Microsoft
runtime files governed by the .NET license and notices. Review the notice
contents produced by the SDK and publish tool.

## Model provenance

The Kraken model downloader uses:

- Record: <https://zenodo.org/records/21788410>
- File: `medium.safetensors`
- Official size: 63,779,644 bytes
- Official MD5 checksum: `e3411a453ce3b9e9efae3f8631d85762`

PaddleOCR downloads model files from Paddle's configured model hosters during
first use. Review the model provenance and redistribution terms before
bundling those files in an installer.
