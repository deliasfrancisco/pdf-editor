using PdfEditor.Core.Rendering;

namespace PdfEditor.Core.Editing;

/// <summary>
/// The editing engine. Every operation takes a PDF as bytes and returns a new PDF, so it is
/// free of side effects (undo is a snapshot swap) and safe to run on a background thread.
/// Page indexes are 0-based. Throws <see cref="PdfEditException"/> when the PDF cannot be edited.
/// </summary>
public interface IPdfEditor
{
    // ---- Create

    byte[] CreateBlank(int pageCount, PageSize size);

    /// <summary>One page per image, each page the size of its image (at the image's DPI, 96 if unknown).</summary>
    byte[] CreateFromImages(IReadOnlyList<byte[]> images);

    /// <summary>Plain text flowed onto as many pages as needed.</summary>
    byte[] CreateFromText(string text, TextDocumentOptions options);

    // ---- Pages

    int GetPageCount(byte[] pdf);

    /// <summary>Rotates pages clockwise by a multiple of 90 degrees (negative = counter-clockwise).</summary>
    byte[] RotatePages(byte[] pdf, IReadOnlyCollection<int> pages, int degrees);

    byte[] DeletePages(byte[] pdf, IReadOnlyCollection<int> pages);

    /// <summary>Reorders pages: <paramref name="newOrder"/>[i] is the old index of the page that ends up at position i.</summary>
    byte[] ReorderPages(byte[] pdf, IReadOnlyList<int> newOrder);

    /// <summary>Inserts blank pages before <paramref name="index"/> (pageCount = append).</summary>
    byte[] InsertBlankPages(byte[] pdf, int index, int count, PageSize size);

    /// <summary>Inserts all pages of <paramref name="other"/> before <paramref name="index"/>.</summary>
    byte[] InsertPages(byte[] pdf, int index, byte[] other);

    // ---- Merge and split

    byte[] Merge(IReadOnlyList<byte[]> pdfs);

    /// <summary>Copies the given pages, in that order, into a new PDF.</summary>
    byte[] Extract(byte[] pdf, IReadOnlyList<int> pages);

    // ---- Annotations and new content

    byte[] AddMarkup(byte[] pdf, PageMarkup markup);
}

/// <summary>Thrown when the editing engine cannot read or change a PDF.</summary>
public sealed class PdfEditException(string message, Exception? inner = null) : Exception(message, inner);
