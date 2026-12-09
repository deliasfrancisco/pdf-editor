using PDFiumCore;

namespace PdfEditor.Pdf.Pdfium;

/// <summary>
/// PDFium is not thread-safe: it must be initialized once and every call
/// must be serialized. All PDFium access in the app goes through <see cref="Sync"/>.
/// </summary>
internal static class PdfiumLibrary
{
    private static readonly Lock InitLock = new();
    private static bool _initialized;

    public static Lock Sync { get; } = new();

    public static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            lock (Sync)
            {
                fpdfview.FPDF_InitLibrary();
            }
            _initialized = true;
        }
    }

    public static string DescribeLastError() => fpdfview.FPDF_GetLastError() switch
    {
        0 => "success",
        1 => "unknown error",
        2 => "file not found or could not be opened",
        3 => "file is not a PDF or is corrupted",
        4 => "password required or incorrect",
        5 => "unsupported security scheme",
        6 => "page not found or content error",
        var code => $"error code {code}",
    };
}
