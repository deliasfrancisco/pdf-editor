namespace PdfEditor.Core.Rendering;

/// <summary>
/// A rendered page as raw 32-bit BGRA pixels (top-down rows).
/// Kept UI-agnostic so the WPF layer decides how to turn it into an image.
/// </summary>
public sealed record RenderedPage(int PageIndex, int PixelWidth, int PixelHeight, int Stride, byte[] Pixels);
