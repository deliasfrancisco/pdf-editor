namespace PdfEditor.Core.Text;

/// <summary>A rectangle in page points (1/72 inch), origin at the page's top-left corner, Y pointing down.</summary>
public readonly record struct TextRect(double Left, double Top, double Right, double Bottom)
{
    public static TextRect Empty { get; } = default;

    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public double CenterY => (Top + Bottom) / 2;

    public bool Contains(double x, double y) => !IsEmpty && x >= Left && x <= Right && y >= Top && y <= Bottom;

    public TextRect Union(TextRect other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return new TextRect(
            Math.Min(Left, other.Left), Math.Min(Top, other.Top),
            Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    }

    /// <summary>Distance from a point to this rectangle (0 inside), with vertical distance weighted
    /// so the nearest character on the same line wins over a closer one on another line.</summary>
    internal double WeightedDistance(double x, double y)
    {
        var dx = Math.Max(0, Math.Max(Left - x, x - Right));
        var dy = Math.Max(0, Math.Max(Top - y, y - Bottom));
        return dx + dy * 4;
    }
}
