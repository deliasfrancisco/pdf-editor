using PdfEditor.Core.Text;

namespace PdfEditor.Tests;

public class PageTextTests
{
    // "ab\r\ncd": two lines, 10pt wide chars, 12pt tall lines; the line break has no box.
    private static PageText TwoLines() => new(0, "ab\r\ncd",
    [
        new TextRect(0, 0, 10, 12),
        new TextRect(10, 0, 20, 12),
        TextRect.Empty,
        TextRect.Empty,
        new TextRect(0, 20, 10, 32),
        new TextRect(10, 20, 20, 32),
    ]);

    [Fact]
    public void Rects_merge_chars_on_a_line_and_split_lines()
    {
        var rects = TwoLines().GetRects(0, 6);

        Assert.Equal([new TextRect(0, 0, 20, 12), new TextRect(0, 20, 20, 32)], rects);
    }

    [Fact]
    public void Hit_test_prefers_the_nearest_char_on_the_closest_line()
    {
        var page = TwoLines();

        Assert.Equal(1, page.HitTest(15, 6));   // inside 'b'
        Assert.Equal(1, page.HitTest(80, 5));   // far right of line 1 -> last char of line 1
        Assert.Equal(4, page.HitTest(-5, 26));  // left of line 2 -> 'c'
    }

    [Fact]
    public void Selection_works_backwards_and_spans_lines()
    {
        var selection = TextSelection.Begin(TwoLines(), 15, 26)!.ExtendTo(5, 6);

        Assert.Equal(0, selection.Start);
        Assert.Equal("ab\r\ncd", selection.Text);
        Assert.Equal(2, selection.Rects.Count);
    }

    [Fact]
    public void Search_honours_match_case()
    {
        var page = new PageText(0, "Ab ab", [.. Enumerable.Repeat(new TextRect(0, 0, 1, 1), 5)]);

        Assert.Equal(2, TextSearch.Find(page, "ab").Count);
        Assert.Single(TextSearch.Find(page, "ab", matchCase: true));
        Assert.Empty(TextSearch.Find(page, ""));
    }

    [Fact]
    public void Box_count_must_match_text_length()
    {
        Assert.Throws<ArgumentException>(() => new PageText(0, "abc", [TextRect.Empty]));
    }
}
