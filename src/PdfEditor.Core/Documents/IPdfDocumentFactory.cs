namespace PdfEditor.Core.Documents;

/// <summary>
/// Creates and inspects PDFs through the editing engine (iText).
/// Phase 0 only needs the basics; editing commands arrive in Phase 2.
/// </summary>
public interface IPdfDocumentFactory
{
    /// <summary>Creates a new PDF with one page per entry, each showing that text.</summary>
    void CreateTextPdf(string outputPath, IReadOnlyList<string> pageTexts);

    DocumentInfo ReadInfo(string path);
}

public sealed record DocumentInfo(int PageCount, string? Title, string? Author, string PdfVersion);
