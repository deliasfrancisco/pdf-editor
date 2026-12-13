using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Text;

namespace PdfEditor.Pdf.IText;

/// <summary>
/// Maps view space (points, origin top-left of the page as displayed, Y down: what PDFium and the UI use)
/// to PDF user space (origin bottom-left of the unrotated page, Y up), honouring the crop box and /Rotate.
/// </summary>
internal readonly struct PageGeometry
{
    // ux = A*dx + C*dy + E ; uy = B*dx + D*dy + F
    private readonly double _a, _b, _c, _d, _e, _f;

    private PageGeometry(double a, double b, double c, double d, double e, double f, double viewWidth, double viewHeight)
    {
        (_a, _b, _c, _d, _e, _f) = (a, b, c, d, e, f);
        ViewWidth = viewWidth;
        ViewHeight = viewHeight;
    }

    /// <summary>Width of the page as displayed (after rotation).</summary>
    public double ViewWidth { get; }

    public double ViewHeight { get; }

    public static PageGeometry Of(PdfPage page)
    {
        var crop = page.GetCropBox();
        double l = crop.GetLeft(), b = crop.GetBottom(), r = crop.GetRight(), t = crop.GetTop();
        double w = r - l, h = t - b;
        return NormalizeRotation(page.GetRotation()) switch
        {
            90 => new PageGeometry(0, 1, 1, 0, l, b, h, w),
            180 => new PageGeometry(-1, 0, 0, 1, r, b, w, h),
            270 => new PageGeometry(0, -1, -1, 0, r, t, h, w),
            _ => new PageGeometry(1, 0, 0, -1, l, t, w, h),
        };
    }

    public static int NormalizeRotation(int degrees)
    {
        var r = ((degrees % 360) + 360) % 360;
        return (int)Math.Round(r / 90.0) % 4 * 90;
    }

    public (float X, float Y) ToUser(double x, double y) =>
        ((float)(_a * x + _c * y + _e), (float)(_b * x + _d * y + _f));

    public (float X, float Y) ToUser(ViewPoint p) => ToUser(p.X, p.Y);

    /// <summary>The user-space rectangle covering a view-space rectangle.</summary>
    public Rectangle ToUser(TextRect rect)
    {
        var (x1, y1) = ToUser(rect.Left, rect.Top);
        var (x2, y2) = ToUser(rect.Right, rect.Bottom);
        return new Rectangle(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    /// <summary>
    /// Matrix (a b c d e f) from upright view space (origin bottom-left of the displayed page, Y up)
    /// to user space. Content drawn after concatenating it appears upright on the displayed page.
    /// </summary>
    public double[] UprightMatrix()
    {
        var h = ViewHeight;
        return [_a, _b, -_c, -_d, _c * h + _e, _d * h + _f];
    }

    /// <summary>A view-space rectangle in upright view space.</summary>
    public Rectangle ToUpright(TextRect rect) =>
        new((float)rect.Left, (float)(ViewHeight - rect.Bottom), (float)rect.Width, (float)rect.Height);
}
