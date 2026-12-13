using PdfEditor.Core.Text;
using PdfEditor.Pdf.IText;
using PdfEditor.Pdf.Pdfium;

namespace PdfEditor.Tests;

public class PdfiumTextTests
{
    private readonly ITextDocumentFactory _factory = new();
    private readonly PdfiumRenderer _renderer = new();

    [Fact]
    public void Extracts_text_with_one_box_per_char_inside_the_page()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["Hello PDF Editor"]);
        using var document = _renderer.Open(temp.FilePath);

        var text = document.GetPageText(0);
        var size = document.GetPageSize(0);

        Assert.Contains("Hello PDF Editor", text.Text);
        Assert.Equal(text.Text.Length, text.Boxes.Count);

        var h = text.Boxes[text.Text.IndexOf('H')];
        Assert.False(h.IsEmpty);
        Assert.InRange(h.Left, 0, size.Width);
        Assert.InRange(h.Bottom, 0, size.Height);
        // iText writes the paragraph at the top margin: top-left origin puts it in the upper half.
        Assert.True(h.Top < size.Height / 2, $"Expected 'H' near the top, got Top={h.Top}");
    }

    [Fact]
    public void Search_finds_matches_case_insensitively_across_pages()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["no fruit here", "Apple and apple", "one APPLE"]);
        using var document = _renderer.Open(temp.FilePath);

        var matches = Enumerable.Range(0, document.PageCount)
            .SelectMany(i => TextSearch.Find(document.GetPageText(i), "apple"))
            .ToList();

        Assert.Equal([1, 1, 2], matches.Select(m => m.PageIndex));
        Assert.All(matches, m => Assert.Single(m.Rects));
        Assert.True(matches[0].Rects[0].Right <= matches[1].Rects[0].Left);
    }

    [Fact]
    public void Selecting_between_two_points_copies_the_chars_in_between()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["Hello PDF Editor"]);
        using var document = _renderer.Open(temp.FilePath);
        var text = document.GetPageText(0);

        var start = text.Text.IndexOf("PDF", StringComparison.Ordinal);
        var first = text.Boxes[start];
        var last = text.Boxes[start + 2];

        var selection = TextSelection.Begin(text, first.Left + 1, first.CenterY)!
            .ExtendTo(last.Right - 1, last.CenterY);

        Assert.Equal("PDF", selection.Text);
        Assert.Single(selection.Rects);
    }

    [Fact]
    public void Blank_page_has_no_text()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, [""]);
        using var document = _renderer.Open(temp.FilePath);

        var text = document.GetPageText(0);

        Assert.Equal(string.Empty, text.Text.Trim());
        Assert.Equal(-1, PageText.Empty(0).HitTest(10, 10));
    }
}
