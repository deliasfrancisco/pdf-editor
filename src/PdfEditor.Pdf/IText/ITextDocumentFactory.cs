using iText.Kernel.Pdf;
using iText.Layout;
using iText.Layout.Element;
using PdfEditor.Core.Documents;

namespace PdfEditor.Pdf.IText;

/// <summary>
/// Editing engine backed by iText Core 9 (AGPL: fine while the app stays personal).
/// </summary>
public sealed class ITextDocumentFactory : IPdfDocumentFactory
{
    public void CreateTextPdf(string outputPath, IReadOnlyList<string> pageTexts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(pageTexts);
        if (pageTexts.Count == 0) throw new ArgumentException("At least one page is required.", nameof(pageTexts));

        using var writer = new PdfWriter(outputPath);
        using var pdf = new PdfDocument(writer);
        using var document = new Document(pdf);

        for (var i = 0; i < pageTexts.Count; i++)
        {
            if (i > 0) document.Add(new AreaBreak(iText.Layout.Properties.AreaBreakType.NEXT_PAGE));
            document.Add(new Paragraph(pageTexts[i]).SetFontSize(28));
        }
    }

    public DocumentInfo ReadInfo(string path)
    {
        try
        {
            using var reader = new PdfReader(path);
            using var pdf = new PdfDocument(reader);
            var info = pdf.GetDocumentInfo();
            return new DocumentInfo(
                pdf.GetNumberOfPages(),
                NullIfEmpty(info.GetTitle()),
                NullIfEmpty(info.GetAuthor()),
                pdf.GetPdfVersion().ToString());
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or ArgumentException))
        {
            throw new PdfOpenException($"Could not read '{Path.GetFileName(path)}': {ex.Message}", ex);
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
