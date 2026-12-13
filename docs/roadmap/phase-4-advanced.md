# Phase 4 - Advanced (v1.0)

## Scope

- Edit existing text (cover-and-redraw): pick text, cover the old area, draw new text with a matching font. No reflow; for short fixes.
- True redaction with iText pdfSweep (AGPL): removes underlying text/images, not just covers them.
- OCR to searchable PDF: Tesseract, invisible text layer (needs tessdata files).
- Compress, password protect/encrypt, export pages to images.

## Risks

- Fonts may not match (subset or missing glyphs); long edits overflow. Fallback: system font.
- Redaction correctness: test by extracting text after redaction; it must be gone.

## Done when

- Each feature has engine tests in `PdfEditor.Tests`, including redaction text-extraction checks.
- Milestone v1.0.
