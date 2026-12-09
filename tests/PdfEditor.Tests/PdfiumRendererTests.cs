using PdfEditor.Core.Documents;
using PdfEditor.Pdf.IText;
using PdfEditor.Pdf.Pdfium;

namespace PdfEditor.Tests;

/// <summary>Phase 0 milestone: open a PDF and render page 1.</summary>
public class PdfiumRendererTests
{
    private readonly ITextDocumentFactory _factory = new();
    private readonly PdfiumRenderer _renderer = new();

    [Fact]
    public void Opens_pdf_created_by_itext_and_reports_page_count()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["Page one", "Page two", "Page three"]);

        using var document = _renderer.Open(temp.FilePath);

        Assert.Equal(3, document.PageCount);
    }

    [Fact]
    public void Renders_page_one_at_requested_dpi_with_visible_content()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["Hello PDF Editor"]);

        using var document = _renderer.Open(temp.FilePath);
        var size = document.GetPageSize(0);
        var page = document.RenderPage(0, dpi: 144);

        // iText default page is A4: 595 x 842 points. 144 dpi = 2x.
        Assert.Equal(595, size.Width, precision: 0);
        Assert.Equal(842, size.Height, precision: 0);
        Assert.Equal((int)Math.Round(size.Width * 2), page.PixelWidth);
        Assert.Equal((int)Math.Round(size.Height * 2), page.PixelHeight);
        Assert.Equal(page.Stride * page.PixelHeight, page.Pixels.Length);

        // The text must have produced some non-white pixels.
        Assert.Contains(page.Pixels, b => b < 128);
    }

    [Fact]
    public void Opens_files_with_unicode_paths()
    {
        using var temp = new TempPdf($"ação-日本-{Guid.NewGuid():N}.pdf");
        _factory.CreateTextPdf(temp.FilePath, ["Unicode path"]);

        using var document = _renderer.Open(temp.FilePath);

        Assert.Equal(1, document.PageCount);
    }

    [Fact]
    public void Missing_file_throws_PdfOpenException()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");

        Assert.Throws<PdfOpenException>(() => _renderer.Open(path));
    }

    [Fact]
    public void Corrupt_file_throws_PdfOpenException()
    {
        using var temp = new TempPdf();
        File.WriteAllText(temp.FilePath, "this is not a pdf");

        var ex = Assert.Throws<PdfOpenException>(() => _renderer.Open(temp.FilePath));
        Assert.Contains("corrupted", ex.Message);
    }

    [Fact]
    public void Page_index_out_of_range_throws()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["Only page"]);
        using var document = _renderer.Open(temp.FilePath);

        Assert.Throws<ArgumentOutOfRangeException>(() => document.RenderPage(1));
    }
}
