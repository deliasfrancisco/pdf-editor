using PdfEditor.Core.Rendering;

namespace PdfEditor.Pdf.Pdfium;

/// <summary>Viewing engine backed by PDFium (via PDFiumCore).</summary>
public sealed class PdfiumRenderer : IPdfRenderer
{
    public IRenderDocument Open(string path, string? password = null)
    {
        PdfiumLibrary.EnsureInitialized();
        return PdfiumDocument.Open(path, password);
    }

    public IRenderDocument Open(byte[] data, string name, string? password = null)
    {
        PdfiumLibrary.EnsureInitialized();
        return PdfiumDocument.Open(data, name, password);
    }
}
