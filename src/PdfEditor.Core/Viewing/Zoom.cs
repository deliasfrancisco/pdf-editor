namespace PdfEditor.Core.Viewing;

public enum ZoomMode
{
    Custom,
    FitWidth,
    FitPage,
}

/// <summary>Zoom factors, where 1.0 = 100% (a PDF point shown at 96/72 device-independent pixels).</summary>
public static class Zoom
{
    public const double Min = 0.1;
    public const double Max = 5.0;

    /// <summary>Device-independent pixels per PDF point at 100%.</summary>
    public const double PixelsPerPoint = 96.0 / 72.0;

    public static IReadOnlyList<double> Steps { get; } =
        [0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0];

    public static double Clamp(double zoom) => Math.Clamp(zoom, Min, Max);

    /// <summary>The next preset step above the current zoom.</summary>
    public static double StepUp(double zoom)
    {
        foreach (var step in Steps)
            if (step > zoom + 0.001) return step;
        return Max;
    }

    /// <summary>The next preset step below the current zoom.</summary>
    public static double StepDown(double zoom)
    {
        for (var i = Steps.Count - 1; i >= 0; i--)
            if (Steps[i] < zoom - 0.001) return Steps[i];
        return Min;
    }

    /// <summary>Zoom that makes a page of <paramref name="pageWidth"/> points fill the viewport width.</summary>
    public static double FitWidth(double viewportWidth, double pageWidth, double margin)
    {
        if (viewportWidth <= 0 || pageWidth <= 0) return 1.0;
        return Clamp((viewportWidth - 2 * margin) / (pageWidth * PixelsPerPoint));
    }

    /// <summary>Zoom that makes a whole page fit inside the viewport.</summary>
    public static double FitPage(double viewportWidth, double viewportHeight, double pageWidth, double pageHeight, double margin)
    {
        if (viewportHeight <= 0 || pageHeight <= 0) return FitWidth(viewportWidth, pageWidth, margin);
        var byHeight = (viewportHeight - 2 * margin) / (pageHeight * PixelsPerPoint);
        return Clamp(Math.Min(FitWidth(viewportWidth, pageWidth, margin), byHeight));
    }

    /// <summary>
    /// Render DPI for a page shown at <paramref name="zoom"/> on a monitor with the given scale,
    /// lowered when the bitmap would exceed <paramref name="maxPixels"/> (the view then stretches it).
    /// </summary>
    public static double RenderDpi(double zoom, double monitorScale, double pageWidth, double pageHeight, double maxPixels = 16_000_000)
    {
        var dpi = 96.0 * zoom * monitorScale;
        var pixels = pageWidth * pageHeight * (dpi / 72.0) * (dpi / 72.0);
        if (pixels > maxPixels && pixels > 0)
            dpi *= Math.Sqrt(maxPixels / pixels);
        return Math.Max(1, dpi);
    }
}
