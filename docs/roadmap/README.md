# Roadmap

Source: `PDF Editor – Desktop Roadmap.pdf` (Dec 8, 2026). Load only the file of the phase you are working on.

## Phases

| Phase | File | Status | Milestone |
|-------|------|--------|-----------|
| 0 Foundations | [phase-0-foundations.md](phase-0-foundations.md) | Done | Opens a PDF, renders page 1 |
| 1 Viewer | [phase-1-viewer.md](phase-1-viewer.md) | Done | Read-only viewer, lazy render |
| 2 MVP editing | [phase-2-mvp-editing.md](phase-2-mvp-editing.md) | Done | v0.1 |
| 3 Forms and signatures | [phase-3-forms-signatures.md](phase-3-forms-signatures.md) | Next | v0.2 |
| 4 Advanced | [phase-4-advanced.md](phase-4-advanced.md) | Planned | v1.0 |
| 5 Polish | [phase-5-polish.md](phase-5-polish.md) | Planned | Personal-use polish |

## Assumptions

- Windows only, local, offline, personal use (never distributed), free libraries only.
- iText 9 is AGPL: fine only while the app stays personal. If that changes, swap to PDFsharp or publish the code.

## Cross-phase risks

- Malformed PDFs: add real-world files to `tests/PdfEditor.Tests/Corpus/`.
- Performance: lazy rendering and bitmap cache for large files.
- Two engines (PDFium view, iText edit): the view reloads from the edited bytes after every change.
