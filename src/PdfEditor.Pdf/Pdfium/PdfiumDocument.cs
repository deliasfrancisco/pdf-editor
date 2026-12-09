using System.Runtime.InteropServices;
using PdfEditor.Core.Documents;
using PdfEditor.Core.Rendering;
using PDFiumCore;

namespace PdfEditor.Pdf.Pdfium;

/// <summary>
/// A PDF opened with PDFium. The file is loaded into unmanaged memory
/// (FPDF_LoadMemDocument) so Unicode paths work and the file is not kept locked.
/// </summary>
internal sealed class PdfiumDocument : IRenderDocument
{
    // fpdfview.h render flags
    private const int FpdfAnnot = 0x01;
    private const int FpdfLcdText = 0x02;

    // fpdfview.h bitmap format
    private const int FpdfBitmapBgra = 4;

    private readonly FpdfDocumentT _document;
    private IntPtr _buffer;
    private bool _disposed;

    private PdfiumDocument(string path, FpdfDocumentT document, IntPtr buffer, int pageCount)
    {
        Path = path;
        _document = document;
        _buffer = buffer;
        PageCount = pageCount;
    }

    public string Path { get; }

    public int PageCount { get; }

    public static PdfiumDocument Open(string path, string? password)
    {
        if (!File.Exists(path))
            throw new PdfOpenException($"File not found: {path}");

        var bytes = File.ReadAllBytes(path);
        var buffer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, buffer, bytes.Length);

        lock (PdfiumLibrary.Sync)
        {
            var document = fpdfview.FPDF_LoadMemDocument(buffer, bytes.Length, password);
            if (document is null || document.__Instance == IntPtr.Zero)
            {
                var reason = PdfiumLibrary.DescribeLastError();
                Marshal.FreeHGlobal(buffer);
                throw new PdfOpenException($"Could not open '{System.IO.Path.GetFileName(path)}': {reason}.");
            }

            var pageCount = fpdfview.FPDF_GetPageCount(document);
            return new PdfiumDocument(path, document, buffer, pageCount);
        }
    }

    public PageSize GetPageSize(int pageIndex)
    {
        ThrowIfInvalid(pageIndex);
        lock (PdfiumLibrary.Sync)
        {
            var page = fpdfview.FPDF_LoadPage(_document, pageIndex);
            try
            {
                return new PageSize(fpdfview.FPDF_GetPageWidthF(page), fpdfview.FPDF_GetPageHeightF(page));
            }
            finally
            {
                fpdfview.FPDF_ClosePage(page);
            }
        }
    }

    public RenderedPage RenderPage(int pageIndex, double dpi = 96)
    {
        ThrowIfInvalid(pageIndex);
        if (dpi <= 0) throw new ArgumentOutOfRangeException(nameof(dpi));

        lock (PdfiumLibrary.Sync)
        {
            var page = fpdfview.FPDF_LoadPage(_document, pageIndex);
            if (page is null || page.__Instance == IntPtr.Zero)
                throw new InvalidOperationException($"Could not load page {pageIndex + 1}: {PdfiumLibrary.DescribeLastError()}.");

            try
            {
                var scale = dpi / 72.0;
                var width = Math.Max(1, (int)Math.Round(fpdfview.FPDF_GetPageWidthF(page) * scale));
                var height = Math.Max(1, (int)Math.Round(fpdfview.FPDF_GetPageHeightF(page) * scale));

                var bitmap = fpdfview.FPDFBitmapCreateEx(width, height, FpdfBitmapBgra, IntPtr.Zero, 0);
                if (bitmap is null || bitmap.__Instance == IntPtr.Zero)
                    throw new OutOfMemoryException($"Could not allocate a {width}x{height} page bitmap.");

                try
                {
                    // White paper background, then draw the page with its annotations.
                    fpdfview.FPDFBitmapFillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                    fpdfview.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, FpdfAnnot | FpdfLcdText);

                    var stride = fpdfview.FPDFBitmapGetStride(bitmap);
                    var pixels = new byte[stride * height];
                    Marshal.Copy(fpdfview.FPDFBitmapGetBuffer(bitmap), pixels, 0, pixels.Length);
                    return new RenderedPage(pageIndex, width, height, stride, pixels);
                }
                finally
                {
                    fpdfview.FPDFBitmapDestroy(bitmap);
                }
            }
            finally
            {
                fpdfview.FPDF_ClosePage(page);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (PdfiumLibrary.Sync)
        {
            fpdfview.FPDF_CloseDocument(_document);
        }
        Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
    }

    private void ThrowIfInvalid(int pageIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pageIndex, PageCount);
    }
}
