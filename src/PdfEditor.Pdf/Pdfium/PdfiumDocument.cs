using System.Runtime.InteropServices;
using System.Text;
using PdfEditor.Core.Documents;
using PdfEditor.Core.Rendering;
using PdfEditor.Core.Text;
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
            // Re-checked under the lock: another thread may have disposed the document meanwhile.
            ObjectDisposedException.ThrowIf(_disposed, this);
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
            // Re-checked under the lock: another thread may have disposed the document meanwhile.
            ObjectDisposedException.ThrowIf(_disposed, this);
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

    public PageText GetPageText(int pageIndex)
    {
        ThrowIfInvalid(pageIndex);

        lock (PdfiumLibrary.Sync)
        {
            // Re-checked under the lock: another thread may have disposed the document meanwhile.
            ObjectDisposedException.ThrowIf(_disposed, this);
            var page = fpdfview.FPDF_LoadPage(_document, pageIndex);
            if (page is null || page.__Instance == IntPtr.Zero)
                throw new InvalidOperationException($"Could not load page {pageIndex + 1}: {PdfiumLibrary.DescribeLastError()}.");

            try
            {
                var textPage = fpdf_text.FPDFTextLoadPage(page);
                if (textPage is null || textPage.__Instance == IntPtr.Zero)
                    return PageText.Empty(pageIndex);

                try
                {
                    return ExtractText(pageIndex, page, textPage);
                }
                finally
                {
                    fpdf_text.FPDFTextClosePage(textPage);
                }
            }
            finally
            {
                fpdfview.FPDF_ClosePage(page);
            }
        }
    }

    private static PageText ExtractText(int pageIndex, FpdfPageT page, FpdfTextpageT textPage)
    {
        var count = fpdf_text.FPDFTextCountChars(textPage);
        if (count <= 0) return PageText.Empty(pageIndex);

        // FPDF_PageToDevice handles rotation and non-zero page origins. It returns ints,
        // so map onto a device 10x the page size in points to keep 0.1 pt precision.
        const int Precision = 10;
        var deviceWidth = (int)Math.Ceiling(fpdfview.FPDF_GetPageWidthF(page) * Precision);
        var deviceHeight = (int)Math.Ceiling(fpdfview.FPDF_GetPageHeightF(page) * Precision);

        var text = new StringBuilder(count);
        var boxes = new List<TextRect>(count);
        using var rect = new FS_RECTF_();

        for (var i = 0; i < count; i++)
        {
            var codePoint = fpdf_text.FPDFTextGetUnicode(textPage, i);
            var box = TextRect.Empty;
            if (codePoint is not ('\r' or '\n' or 0xFFFE) && fpdf_text.FPDFTextGetLooseCharBox(textPage, i, rect) != 0)
            {
                int x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                fpdfview.FPDF_PageToDevice(page, 0, 0, deviceWidth, deviceHeight, 0, rect.Left, rect.Top, ref x1, ref y1);
                fpdfview.FPDF_PageToDevice(page, 0, 0, deviceWidth, deviceHeight, 0, rect.Right, rect.Bottom, ref x2, ref y2);
                box = new TextRect(
                    Math.Min(x1, x2) / (double)Precision, Math.Min(y1, y2) / (double)Precision,
                    Math.Max(x1, x2) / (double)Precision, Math.Max(y1, y2) / (double)Precision);
            }

            // PDFium returns UTF-16 code units, but be safe with full code points too.
            if (codePoint is 0 or > 0x10FFFF)
            {
                text.Append('�');
                boxes.Add(box);
            }
            else if (codePoint <= 0xFFFF)
            {
                text.Append((char)codePoint);
                boxes.Add(box);
            }
            else
            {
                text.Append(char.ConvertFromUtf32((int)codePoint));
                boxes.Add(box);
                boxes.Add(box);
            }
        }

        return new PageText(pageIndex, text.ToString(), boxes);
    }

    public void Dispose()
    {
        lock (PdfiumLibrary.Sync)
        {
            if (_disposed) return;
            _disposed = true;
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
