namespace PdfEditor.Core.Text;

/// <summary>A search hit: a character range on a page and its highlight rectangles.</summary>
public sealed record TextMatch(int PageIndex, int Start, int Length, IReadOnlyList<TextRect> Rects);

public static class TextSearch
{
    /// <summary>Finds every non-overlapping occurrence of <paramref name="query"/> on the page.</summary>
    public static IReadOnlyList<TextMatch> Find(PageText page, string query, bool matchCase = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrEmpty(query) || page.Text.Length == 0) return [];

        // Ordinal comparison keeps match indexes aligned with the per-char boxes.
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = new List<TextMatch>();
        var index = page.Text.IndexOf(query, comparison);
        while (index >= 0)
        {
            matches.Add(new TextMatch(page.PageIndex, index, query.Length, page.GetRects(index, query.Length)));
            index = page.Text.IndexOf(query, index + query.Length, comparison);
        }
        return matches;
    }
}
