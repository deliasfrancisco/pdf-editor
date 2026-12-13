namespace PdfEditor.Core.Text;

/// <summary>
/// The text of one page, with one bounding box per UTF-16 char of <see cref="Text"/>.
/// Characters the engine generated (line breaks, inferred spaces) have an empty box.
/// </summary>
public sealed class PageText
{
    public PageText(int pageIndex, string text, IReadOnlyList<TextRect> boxes)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(boxes);
        if (text.Length != boxes.Count)
            throw new ArgumentException("There must be one box per character.", nameof(boxes));

        PageIndex = pageIndex;
        Text = text;
        Boxes = boxes;
    }

    public int PageIndex { get; }

    public string Text { get; }

    public IReadOnlyList<TextRect> Boxes { get; }

    public static PageText Empty(int pageIndex) => new(pageIndex, string.Empty, []);

    /// <summary>
    /// Index of the character under the point, or of the nearest one on the closest line.
    /// Returns -1 when the page has no positioned text.
    /// </summary>
    public int HitTest(double x, double y)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < Boxes.Count; i++)
        {
            var box = Boxes[i];
            if (box.IsEmpty) continue;
            if (box.Contains(x, y)) return i;

            var distance = box.WeightedDistance(x, y);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    public string GetText(int start, int length)
    {
        (start, length) = Clamp(start, length);
        return length == 0 ? string.Empty : Text.Substring(start, length);
    }

    /// <summary>Highlight rectangles for a character range: one rectangle per line segment.</summary>
    public IReadOnlyList<TextRect> GetRects(int start, int length)
    {
        (start, length) = Clamp(start, length);
        var rects = new List<TextRect>();
        var current = TextRect.Empty;

        for (var i = start; i < start + length; i++)
        {
            var box = Boxes[i];
            if (box.IsEmpty) continue;

            if (current.IsEmpty)
            {
                current = box;
            }
            else if (IsSameLine(current, box) && box.Left >= current.Left - box.Height)
            {
                current = current.Union(box);
            }
            else
            {
                rects.Add(current);
                current = box;
            }
        }

        if (!current.IsEmpty) rects.Add(current);
        return rects;
    }

    private static bool IsSameLine(TextRect a, TextRect b)
    {
        var overlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return overlap > Math.Min(a.Height, b.Height) / 2;
    }

    private (int Start, int Length) Clamp(int start, int length)
    {
        start = Math.Clamp(start, 0, Text.Length);
        length = Math.Clamp(length, 0, Text.Length - start);
        return (start, length);
    }
}
