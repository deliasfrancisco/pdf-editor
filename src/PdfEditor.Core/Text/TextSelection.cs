namespace PdfEditor.Core.Text;

/// <summary>A selection on one page, between an anchor char and an active char (both inclusive).</summary>
public sealed record TextSelection(PageText Page, int Anchor, int Active)
{
    public int Start => Math.Min(Anchor, Active);

    public int Length => Math.Abs(Active - Anchor) + 1;

    public string Text => Page.GetText(Start, Length);

    public IReadOnlyList<TextRect> Rects => Page.GetRects(Start, Length);

    /// <summary>Starts a selection at a point. Returns null when the page has no text.</summary>
    public static TextSelection? Begin(PageText page, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(page);
        var index = page.HitTest(x, y);
        return index < 0 ? null : new TextSelection(page, index, index);
    }

    public TextSelection ExtendTo(double x, double y)
    {
        var index = Page.HitTest(x, y);
        return index < 0 || index == Active ? this : this with { Active = index };
    }
}
