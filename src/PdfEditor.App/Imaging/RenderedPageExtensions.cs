using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfEditor.Core.Rendering;

namespace PdfEditor.App.Imaging;

public static class RenderedPageExtensions
{
    /// <summary>Wraps PDFium's BGRA pixels in a frozen WPF bitmap (safe to pass across threads).</summary>
    public static BitmapSource ToBitmapSource(this RenderedPage page, double dpi = 96)
    {
        var bitmap = BitmapSource.Create(
            page.PixelWidth, page.PixelHeight, dpi, dpi,
            PixelFormats.Bgra32, null, page.Pixels, page.Stride);
        bitmap.Freeze();
        return bitmap;
    }
}
