# Phase 2 - MVP editing (done, v0.1)

Scope:
- Create: blank PDF, PDF from images, PDF from text (iText layout API).
- Annotations: highlight, underline, sticky note, freehand, shapes.
- New content: text boxes and images.
- Page ops: reorder, rotate, delete, insert, merge, split.
- Undo/redo, save, save-as.

Milestone: MVP used daily (v0.1).

Design: `WorkingDocument` holds the PDF bytes; every edit is `IPdfEditor` bytes -> bytes; undo swaps snapshots; the PDFium view reloads from the bytes.
