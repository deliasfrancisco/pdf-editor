# PDF Editor

Personal Windows desktop app for creating and editing PDFs.
C# / .NET 10 / WPF (MVVM). Runs locally, offline, never distributed.

## Stack

| Role | Library | License |
|------|---------|---------|
| Viewing (render pages) | PDFium via PDFiumCore | BSD / Apache-2.0 |
| Creating and editing | iText Core 9 | AGPL (fine for personal use only) |
| Fallback editing | PDFsharp 6 | MIT |
| MVVM | CommunityToolkit.Mvvm | MIT |
| DI, hosting | Microsoft.Extensions.Hosting | MIT |
| Logging | Serilog (file sink) | Apache-2.0 |

> AGPL note: iText is free here only because the app is never shared. If that changes,
> replace iText with PDFsharp or publish the source.

## Layout

```
src/PdfEditor.App    WPF shell (views, view models, DI, logging)
src/PdfEditor.Core   Model, commands (undo/redo), engine interfaces. No UI, no PDF libs.
src/PdfEditor.Pdf    Adapters: PDFium renderer, iText document factory
tests/PdfEditor.Tests  xUnit tests + Corpus/ folder for real-world PDFs
```

## Build

Requires the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`).

```powershell
.\build.ps1            # restore, build, test
.\build.ps1 -Run       # and start the app
.\build.ps1 -Publish   # single-file exe in artifacts\publish
```

Logs: `%LOCALAPPDATA%\PdfEditor\logs`.

## Status

Phase 0 (Foundations): solution, WPF shell, DI, logging, PDFium win-x64 natives, build script.
Milestone: open a PDF (Ctrl+O, or `PdfEditor.exe file.pdf`) and render page 1.

Phase 1 (Viewer):

| Feature | How |
|---------|-----|
| Continuous scrolling | All pages laid out up front; only pages near the viewport keep a bitmap, rendered one at a time in the background |
| Zoom | Ctrl+wheel, Ctrl++ / Ctrl+-, Ctrl+1 actual size, Ctrl+2 fit width, Ctrl+0 fit page, View > Zoom presets (10%-500%) |
| Thumbnails | Virtualized side panel, click to jump; follows the current page |
| Search | Ctrl+F, Enter / F3 next, Shift+Enter / Shift+F3 previous, Esc clears; optional match case |
| Select and copy | Drag over text on a page, Ctrl+C (selection stays within one page) |
| Recent files | File > Open Recent and the start screen; stored in `%LOCALAPPDATA%\PdfEditor\recent.json` |
