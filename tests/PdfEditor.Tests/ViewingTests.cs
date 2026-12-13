using PdfEditor.Core.Rendering;
using PdfEditor.Core.Viewing;

namespace PdfEditor.Tests;

public class ViewingTests
{
    private static readonly PageSize A4 = new(595, 842);

    [Theory]
    [InlineData(1.0, 1.1)]
    [InlineData(1.05, 1.1)]
    [InlineData(5.0, 5.0)]
    public void Step_up_goes_to_next_preset(double current, double expected) =>
        Assert.Equal(expected, Zoom.StepUp(current));

    [Theory]
    [InlineData(1.0, 0.9)]
    [InlineData(0.95, 0.9)]
    [InlineData(0.1, 0.1)]
    public void Step_down_goes_to_previous_preset(double current, double expected) =>
        Assert.Equal(expected, Zoom.StepDown(current));

    [Fact]
    public void Fit_width_and_fit_page_fill_the_viewport()
    {
        var pageWidthPx = A4.Width * Zoom.PixelsPerPoint;
        var pageHeightPx = A4.Height * Zoom.PixelsPerPoint;

        var width = Zoom.FitWidth(pageWidthPx + 40, A4.Width, margin: 20);
        var page = Zoom.FitPage(2000, pageHeightPx / 2 + 40, A4.Width, A4.Height, margin: 20);

        Assert.Equal(1.0, width, precision: 6);
        Assert.Equal(0.5, page, precision: 6);
    }

    [Fact]
    public void Render_dpi_is_capped_for_huge_bitmaps()
    {
        Assert.Equal(96, Zoom.RenderDpi(1.0, 1.0, A4.Width, A4.Height));

        var dpi = Zoom.RenderDpi(5.0, 2.0, A4.Width, A4.Height, maxPixels: 16_000_000);
        var pixels = A4.Width * A4.Height * Math.Pow(dpi / 72, 2);
        Assert.InRange(pixels, 15_900_000, 16_000_001);
    }

    [Fact]
    public void Layout_stacks_pages_with_gap_and_padding()
    {
        var layout = new PageLayout([A4, A4, new PageSize(842, 595)], zoom: 1.0, gap: 10, padding: 20);
        var h = A4.Height * Zoom.PixelsPerPoint;

        Assert.Equal(20, layout.TopOf(0));
        Assert.Equal(20 + h + 10, layout.TopOf(1), precision: 6);
        Assert.Equal(842 * Zoom.PixelsPerPoint, layout.MaxWidth, precision: 6);
        Assert.Equal(layout.TopOf(2) + layout.HeightOf(2) + 20, layout.TotalHeight, precision: 6);
    }

    [Fact]
    public void Page_at_offset_and_visible_range()
    {
        var layout = new PageLayout([A4, A4, A4, A4], zoom: 0.5, gap: 10, padding: 0);
        var h = layout.HeightOf(0);

        Assert.Equal(0, layout.PageAt(0));
        Assert.Equal(1, layout.PageAt(h + 5));          // in the gap -> next page
        Assert.Equal(3, layout.PageAt(1_000_000));
        Assert.Equal((1, 2), layout.VisibleRange(h + 20, h));
        Assert.Equal((0, -1), new PageLayout([], 1).VisibleRange(0, 100));
    }
}
