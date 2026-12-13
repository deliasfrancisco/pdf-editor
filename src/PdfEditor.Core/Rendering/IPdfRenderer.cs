using PdfEditor.Core.Text;

namespace PdfEditor.Core.Rendering;

/// <summary>Opens PDF files for viewing (rasterizing pages).</summary>
public interface IPdfRenderer
{
    IRenderDocument Open(string path, string? password = null);

    /// <summary>Opens a PDF held in memory (the document being edited). <paramref name="name"/> is used in messages.</summary>
    IRenderDocument Open(byte[] data, string name, string? password = null);
}

/// <summary>An open document that can rasterize its pages. Dispose to release native memory.</summary>
public interface IRenderDocument : IDisposable
{
    string Path { get; }

    int PageCount { get; }

    /// <summary>Page size in PDF points (1/72 inch).</summary>
    PageSize GetPageSize(int pageIndex);

    /// <summary>Renders a page at the given DPI (72 = 100% of PDF points).</summary>
    RenderedPage RenderPage(int pageIndex, double dpi = 96);

    /// <summary>Extracts the page's text with per-character boxes in page points (top-left origin).</summary>
    PageText GetPageText(int pageIndex);
}

public readonly record struct PageSize(double Width, double Height);
