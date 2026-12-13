using System.Globalization;

namespace PdfEditor.Core.Editing;

/// <summary>Parses page ranges typed by the user, such as "1-3, 5, 8-".</summary>
public static class PageRanges
{
    /// <summary>
    /// Parses a comma separated list of 1-based pages and ranges ("2", "4-6", "8-" = to the end, "-3" = from the start).
    /// Returns each range as a list of 0-based page indexes, in the order typed.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> ParseGroups(string text, int pageCount)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (pageCount <= 0) throw new FormatException("The document has no pages.");

        var groups = new List<IReadOnlyList<int>>();
        foreach (var rawPart in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = rawPart.Replace('–', '-');
            int first, last;
            var dash = part.IndexOf('-');
            if (dash < 0)
            {
                first = last = ParsePage(part, pageCount);
            }
            else
            {
                var left = part[..dash].Trim();
                var right = part[(dash + 1)..].Trim();
                first = left.Length == 0 ? 1 : ParsePage(left, pageCount);
                last = right.Length == 0 ? pageCount : ParsePage(right, pageCount);
            }

            var step = first <= last ? 1 : -1;
            var group = new List<int>();
            for (var p = first; ; p += step)
            {
                group.Add(p - 1);
                if (p == last) break;
            }
            groups.Add(group);
        }

        if (groups.Count == 0) throw new FormatException("Enter at least one page, for example 1-3, 5.");
        return groups;
    }

    /// <summary>Like <see cref="ParseGroups"/>, flattened to distinct 0-based indexes in ascending order.</summary>
    public static IReadOnlyList<int> Parse(string text, int pageCount) =>
        ParseGroups(text, pageCount).SelectMany(g => g).Distinct().Order().ToList();

    /// <summary>Splits pages 0..pageCount-1 into consecutive chunks of <paramref name="size"/> pages.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> Chunks(int pageCount, int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        return Enumerable.Range(0, pageCount).Chunk(size).Select(c => (IReadOnlyList<int>)c).ToList();
    }

    /// <summary>Formats 0-based indexes back to text, e.g. [0,1,2,4] -> "1-3, 5".</summary>
    public static string Format(IEnumerable<int> pageIndexes)
    {
        var pages = pageIndexes.Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < pages.Count;)
        {
            var j = i;
            while (j + 1 < pages.Count && pages[j + 1] == pages[j] + 1) j++;
            parts.Add(i == j
                ? (pages[i] + 1).ToString(CultureInfo.InvariantCulture)
                : $"{pages[i] + 1}-{pages[j] + 1}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }

    private static int ParsePage(string text, int pageCount)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var page))
            throw new FormatException($"'{text}' is not a page number.");
        if (page < 1 || page > pageCount)
            throw new FormatException($"Page {page} does not exist (the document has {pageCount} pages).");
        return page;
    }
}
