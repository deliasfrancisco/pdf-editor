using PdfEditor.Core.Rendering;
using PdfEditor.Pdf.Pdfium;

namespace PdfEditor.Tests;

internal static class EditingTestHelpers
{
    private static readonly PdfiumRenderer Renderer = new();

    public static IRenderDocument View(byte[] pdf) => Renderer.Open(pdf, "test.pdf");

    /// <summary>Text of every page, in order.</summary>
    public static List<string> PageTexts(byte[] pdf)
    {
        using var doc = View(pdf);
        return Enumerable.Range(0, doc.PageCount).Select(i => doc.GetPageText(i).Text.Trim()).ToList();
    }

    /// <summary>Renders at 72 dpi, so one pixel = one point of view space.</summary>
    public static RenderedPage Render(byte[] pdf, int page = 0)
    {
        using var doc = View(pdf);
        return doc.RenderPage(page, 72);
    }

    public static (byte R, byte G, byte B) Pixel(this RenderedPage page, double x, double y)
    {
        var px = Math.Clamp((int)x, 0, page.PixelWidth - 1);
        var py = Math.Clamp((int)y, 0, page.PixelHeight - 1);
        var i = py * page.Stride + px * 4;
        return (page.Pixels[i + 2], page.Pixels[i + 1], page.Pixels[i]);
    }

    public static bool IsWhite(this (byte R, byte G, byte B) c) => c.R > 245 && c.G > 245 && c.B > 245;

    /// <summary>True when any pixel in the square of side 2*radius around (x, y) is not white.</summary>
    public static bool HasInkNear(this RenderedPage page, double x, double y, int radius = 2)
    {
        for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
                if (!page.Pixel(x + dx, y + dy).IsWhite()) return true;
        return false;
    }

    /// <summary>A 24-bit BMP filled with one color (iText reads BMP, and it needs no imaging library).</summary>
    public static byte[] Bmp(int width, int height, byte r, byte g, byte b, int dpi = 96)
    {
        var rowSize = (width * 3 + 3) / 4 * 4;
        var dataSize = rowSize * height;
        var bytes = new byte[54 + dataSize];
        var ppm = (int)Math.Round(dpi / 0.0254);

        void Int(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
        void Short(int offset, short value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);

        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        Int(2, bytes.Length);
        Int(10, 54);
        Int(14, 40);
        Int(18, width);
        Int(22, height);
        Short(26, 1);
        Short(28, 24);
        Int(34, dataSize);
        Int(38, ppm);
        Int(42, ppm);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = 54 + y * rowSize + x * 3;
                bytes[i] = b;
                bytes[i + 1] = g;
                bytes[i + 2] = r;
            }
        return bytes;
    }
}
