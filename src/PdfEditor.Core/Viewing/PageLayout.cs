using PdfEditor.Core.Rendering;

namespace PdfEditor.Core.Viewing;

/// <summary>
/// Vertical layout of all pages for continuous scrolling: pages stacked top to bottom,
/// separated by <see cref="Gap"/>, with <see cref="Padding"/> above the first and below the last.
/// All values are device-independent pixels.
/// </summary>
public sealed class PageLayout
{
    private readonly double[] _tops;
    private readonly double[] _heights;
    private readonly double[] _widths;

    public PageLayout(IReadOnlyList<PageSize> pageSizes, double zoom, double gap = 12, double padding = 16)
    {
        ArgumentNullException.ThrowIfNull(pageSizes);
        Zoom = zoom;
        Gap = gap;
        Padding = padding;

        var scale = zoom * Viewing.Zoom.PixelsPerPoint;
        _tops = new double[pageSizes.Count];
        _heights = new double[pageSizes.Count];
        _widths = new double[pageSizes.Count];

        var y = padding;
        for (var i = 0; i < pageSizes.Count; i++)
        {
            _tops[i] = y;
            _widths[i] = pageSizes[i].Width * scale;
            _heights[i] = pageSizes[i].Height * scale;
            y += _heights[i] + (i < pageSizes.Count - 1 ? gap : 0);
        }
        TotalHeight = y + padding;
        MaxWidth = _widths.Length == 0 ? 0 : _widths.Max();
    }

    public double Zoom { get; }

    public double Gap { get; }

    public double Padding { get; }

    public int PageCount => _tops.Length;

    public double TotalHeight { get; }

    public double MaxWidth { get; }

    /// <summary>DIPs per PDF point at this zoom.</summary>
    public double Scale => Zoom * Viewing.Zoom.PixelsPerPoint;

    public double TopOf(int pageIndex) => _tops[pageIndex];

    public double HeightOf(int pageIndex) => _heights[pageIndex];

    public double WidthOf(int pageIndex) => _widths[pageIndex];

    /// <summary>The page at a vertical offset (the next page when the offset falls in a gap).</summary>
    public int PageAt(double offset)
    {
        if (PageCount == 0) return -1;
        var lo = 0;
        var hi = PageCount - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_tops[mid] + _heights[mid] < offset) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>First and last page intersecting [offset, offset + height].</summary>
    public (int First, int Last) VisibleRange(double offset, double height)
    {
        if (PageCount == 0) return (0, -1);
        return (PageAt(offset), PageAt(offset + Math.Max(0, height)));
    }
}
