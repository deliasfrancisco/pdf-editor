using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PdfEditor.Core.Rendering;

namespace PdfEditor.App.ViewModels;

public enum OverlayKind
{
    Match,
    CurrentMatch,
    Selection,
}

/// <summary>A highlight drawn over a page, in device-independent pixels relative to the page.</summary>
public sealed record OverlayRect(double X, double Y, double Width, double Height, OverlayKind Kind);

/// <summary>One page in the continuous view and in the thumbnail strip. Bitmaps are created lazily.</summary>
public sealed partial class PageViewModel(int index, PageSize size) : ObservableObject
{
    public const double ThumbnailWidth = 120;

    public int Index { get; } = index;

    public int Number => Index + 1;

    /// <summary>Page size in PDF points.</summary>
    public PageSize Size { get; } = size;

    public double ThumbnailHeight => Size.Width <= 0 ? ThumbnailWidth : ThumbnailWidth * Size.Height / Size.Width;

    /// <summary>Top of the page in the continuous view (DIPs).</summary>
    [ObservableProperty]
    public partial double Top { get; set; }

    [ObservableProperty]
    public partial double Width { get; set; }

    [ObservableProperty]
    public partial double Height { get; set; }

    [ObservableProperty]
    public partial BitmapSource? Image { get; set; }

    [ObservableProperty]
    public partial BitmapSource? Thumbnail { get; set; }

    public ObservableCollection<OverlayRect> Overlays { get; } = [];

    /// <summary>Live preview of the shape being drawn with an edit tool (DIPs relative to the page).</summary>
    [ObservableProperty]
    public partial Geometry? Preview { get; set; }

    [ObservableProperty]
    public partial Brush? PreviewStroke { get; set; }

    [ObservableProperty]
    public partial double PreviewThickness { get; set; } = 1;

    /// <summary>DPI the current <see cref="Image"/> was rendered at (0 = none). Also set after a failed render so it is not retried.</summary>
    internal double RenderedDpi { get; set; }

    internal bool HasThumbnail { get; set; }

    internal void ReleaseImage()
    {
        Image = null;
        RenderedDpi = 0;
    }

    internal void ReleaseThumbnail()
    {
        Thumbnail = null;
        HasThumbnail = false;
    }

    internal void SetOverlays(IEnumerable<OverlayRect> overlays)
    {
        Overlays.Clear();
        foreach (var overlay in overlays) Overlays.Add(overlay);
    }
}
