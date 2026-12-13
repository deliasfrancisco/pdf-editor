using PdfEditor.Core.Rendering;
using PdfEditor.Core.Text;

namespace PdfEditor.Core.Editing;

/// <summary>An sRGB color, components 0..1.</summary>
public readonly record struct RgbColor(double R, double G, double B)
{
    public static RgbColor Black { get; } = new(0, 0, 0);
    public static RgbColor Yellow { get; } = new(1, 0.85, 0);
    public static RgbColor Red { get; } = new(0.86, 0.1, 0.1);
    public static RgbColor Green { get; } = new(0.1, 0.65, 0.2);
    public static RgbColor Blue { get; } = new(0.1, 0.35, 0.9);

    public static RgbColor FromBytes(byte r, byte g, byte b) => new(r / 255.0, g / 255.0, b / 255.0);
}

/// <summary>
/// A point on a page as the user sees it: PDF points, origin at the top-left of the displayed
/// (rotated, cropped) page, Y pointing down. The same space as <see cref="TextRect"/>.
/// </summary>
public readonly record struct ViewPoint(double X, double Y);

public enum ShapeKind
{
    Rectangle,
    Ellipse,
    Line,
}

/// <summary>What to add to a page. Coordinates are in view space (see <see cref="ViewPoint"/>).</summary>
public abstract record PageMarkup(int PageIndex, RgbColor Color);

/// <summary>Highlight over text lines (one rect per line).</summary>
public sealed record HighlightMarkup(int PageIndex, RgbColor Color, IReadOnlyList<TextRect> Rects) : PageMarkup(PageIndex, Color);

public sealed record UnderlineMarkup(int PageIndex, RgbColor Color, IReadOnlyList<TextRect> Rects) : PageMarkup(PageIndex, Color);

/// <summary>Sticky note: an icon at <see cref="At"/> holding <see cref="Text"/>.</summary>
public sealed record NoteMarkup(int PageIndex, RgbColor Color, ViewPoint At, string Text) : PageMarkup(PageIndex, Color);

/// <summary>Freehand drawing, one or more strokes.</summary>
public sealed record InkMarkup(int PageIndex, RgbColor Color, double Width, IReadOnlyList<IReadOnlyList<ViewPoint>> Strokes)
    : PageMarkup(PageIndex, Color);

/// <summary>Rectangle or ellipse inside the box from Start to End, or a line from Start to End.</summary>
public sealed record ShapeMarkup(int PageIndex, RgbColor Color, double Width, ShapeKind Kind, ViewPoint Start, ViewPoint End)
    : PageMarkup(PageIndex, Color);

/// <summary>New text drawn into the page content (not an annotation), wrapped inside <see cref="Box"/>.</summary>
public sealed record TextBoxContent(int PageIndex, RgbColor Color, TextRect Box, string Text, double FontSize)
    : PageMarkup(PageIndex, Color);

/// <summary>An image drawn into the page content, scaled to fit inside <see cref="Box"/> keeping its aspect ratio.</summary>
public sealed record ImageContent(int PageIndex, TextRect Box, byte[] ImageBytes) : PageMarkup(PageIndex, RgbColor.Black);

/// <summary>Standard page sizes in points.</summary>
public static class PageSizes
{
    public static PageSize A4 { get; } = new(595, 842);
    public static PageSize Letter { get; } = new(612, 792);
    public static PageSize Legal { get; } = new(612, 1008);
    public static PageSize A5 { get; } = new(420, 595);

    public static PageSize Landscape(PageSize size) => new(Math.Max(size.Width, size.Height), Math.Min(size.Width, size.Height));
}

/// <summary>Options for a PDF made from plain text.</summary>
public sealed record TextDocumentOptions(PageSize PageSize, double FontSize = 11, double Margin = 56);
