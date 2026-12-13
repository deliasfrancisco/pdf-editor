using iText.Forms;
using iText.IO.Font;
using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Xobject;
using iText.Kernel.Utils;
using iText.Layout;
using iText.Layout.Element;
using iText.Layout.Properties;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Text;
using CorePageSize = PdfEditor.Core.Rendering.PageSize;
using ITextPageSize = iText.Kernel.Geom.PageSize;

namespace PdfEditor.Pdf.IText;

/// <summary>Editing engine backed by iText Core 9 (AGPL: fine while the app stays personal).</summary>
public sealed class ITextPdfEditor : IPdfEditor
{
    // PDF limit for page sides (200 inches).
    private const float MaxPageSide = 14400;

    // Annotation flags (PDF 32000 12.5.3).
    private const int FlagPrint = 4;
    private const int FlagNoZoom = 8;
    private const int FlagNoRotate = 16;

    private const float NoteIconSize = 20;

    // ---------------------------------------------------------------- Create

    public byte[] CreateBlank(int pageCount, CorePageSize size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageCount, 1);
        return Write(pdf =>
        {
            for (var i = 0; i < pageCount; i++) pdf.AddNewPage(ToITextSize(size));
        });
    }

    public byte[] CreateFromImages(IReadOnlyList<byte[]> images)
    {
        ArgumentNullException.ThrowIfNull(images);
        if (images.Count == 0) throw new ArgumentException("At least one image is required.", nameof(images));

        return Write(pdf =>
        {
            for (var i = 0; i < images.Count; i++)
            {
                var image = LoadImage(images[i], $"image {i + 1}");
                var dpiX = image.GetDpiX() > 0 ? image.GetDpiX() : 96;
                var dpiY = image.GetDpiY() > 0 ? image.GetDpiY() : dpiX;
                var width = image.GetWidth() * 72f / dpiX;
                var height = image.GetHeight() * 72f / dpiY;
                var shrink = Math.Min(1f, MaxPageSide / Math.Max(width, height));
                width *= shrink;
                height *= shrink;

                var page = pdf.AddNewPage(new ITextPageSize(width, height));
                new PdfCanvas(page).AddImageFittedIntoRectangle(image, new Rectangle(0, 0, width, height), false);
            }
        });
    }

    public byte[] CreateFromText(string text, TextDocumentOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);

        return Write(pdf =>
        {
            using var document = new Document(pdf, ToITextSize(options.PageSize));
            var margin = (float)options.Margin;
            document.SetMargins(margin, margin, margin, margin);
            document.SetFont(Fonts.Create());
            document.SetFontSize((float)options.FontSize);

            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
            foreach (var line in lines)
            {
                if (line == "\f")
                {
                    document.Add(new AreaBreak(AreaBreakType.NEXT_PAGE));
                    continue;
                }
                // A no-break space keeps empty lines as vertical space.
                document.Add(new Paragraph(line.Length == 0 ? " " : line)
                    .SetMargin(0)
                    .SetMultipliedLeading(1.25f));
            }
        });
    }

    // ---------------------------------------------------------------- Pages

    public int GetPageCount(byte[] pdf)
    {
        using var document = OpenRead(pdf);
        return document.GetNumberOfPages();
    }

    public byte[] RotatePages(byte[] pdf, IReadOnlyCollection<int> pages, int degrees)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (degrees % 90 != 0) throw new ArgumentException("Rotation must be a multiple of 90 degrees.", nameof(degrees));

        return Stamp(pdf, document =>
        {
            foreach (var index in pages.Distinct())
            {
                var page = document.GetPage(CheckPage(document, index));
                page.SetRotation(PageGeometry.NormalizeRotation(page.GetRotation() + degrees));
            }
        });
    }

    public byte[] DeletePages(byte[] pdf, IReadOnlyCollection<int> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        return Stamp(pdf, document =>
        {
            var numbers = pages.Distinct().Select(i => CheckPage(document, i)).OrderDescending().ToList();
            if (numbers.Count >= document.GetNumberOfPages())
                throw new PdfEditException("A PDF needs at least one page: you cannot delete all of them.");
            foreach (var number in numbers) document.RemovePage(number);
        });
    }

    public byte[] ReorderPages(byte[] pdf, IReadOnlyList<int> newOrder)
    {
        ArgumentNullException.ThrowIfNull(newOrder);
        return Stamp(pdf, document =>
        {
            var count = document.GetNumberOfPages();
            if (newOrder.Count != count || newOrder.Order().Where((value, i) => value != i).Any())
                throw new ArgumentException("The new order must list every page exactly once.", nameof(newOrder));

            // current[i] = original index of the page now at position i.
            var current = Enumerable.Range(0, count).ToList();
            for (var target = 0; target < count; target++)
            {
                var from = current.IndexOf(newOrder[target]);
                if (from == target) continue;
                document.MovePage(from + 1, target + 1);
                current.RemoveAt(from);
                current.Insert(target, newOrder[target]);
            }
        });
    }

    public byte[] InsertBlankPages(byte[] pdf, int index, int count, CorePageSize size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return Stamp(pdf, document =>
        {
            CheckInsertIndex(document, index);
            for (var i = 0; i < count; i++)
            {
                if (index + i >= document.GetNumberOfPages()) document.AddNewPage(ToITextSize(size));
                else document.AddNewPage(index + i + 1, ToITextSize(size));
            }
        });
    }

    public byte[] InsertPages(byte[] pdf, int index, byte[] other)
    {
        ArgumentNullException.ThrowIfNull(other);
        using var source = OpenRead(other, "the inserted file");
        return Stamp(pdf, document =>
        {
            CheckInsertIndex(document, index);
            var n = source.GetNumberOfPages();
            if (index >= document.GetNumberOfPages())
                source.CopyPagesTo(1, n, document, new PdfPageFormCopier());
            else
                source.CopyPagesTo(1, n, document, index + 1, new PdfPageFormCopier());
        });
    }

    // ---------------------------------------------------------------- Merge and split

    public byte[] Merge(IReadOnlyList<byte[]> pdfs)
    {
        ArgumentNullException.ThrowIfNull(pdfs);
        if (pdfs.Count == 0) throw new ArgumentException("At least one PDF is required.", nameof(pdfs));

        var sources = new List<PdfDocument>();
        try
        {
            for (var i = 0; i < pdfs.Count; i++) sources.Add(OpenRead(pdfs[i], $"file {i + 1}"));
            return Write(pdf =>
            {
                var merger = new PdfMerger(pdf).SetCloseSourceDocuments(false);
                foreach (var source in sources)
                    merger.Merge(source, Enumerable.Range(1, source.GetNumberOfPages()).ToList(), new PdfPageFormCopier());
            });
        }
        finally
        {
            foreach (var source in sources) source.Close();
        }
    }

    public byte[] Extract(byte[] pdf, IReadOnlyList<int> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (pages.Count == 0) throw new ArgumentException("At least one page is required.", nameof(pages));

        using var source = OpenRead(pdf);
        var numbers = pages.Select(i => CheckPage(source, i)).ToList();
        return Write(target => source.CopyPagesTo(numbers, target, new PdfPageFormCopier()));
    }

    // ---------------------------------------------------------------- Markup

    public byte[] AddMarkup(byte[] pdf, PageMarkup markup)
    {
        ArgumentNullException.ThrowIfNull(markup);
        return Stamp(pdf, document =>
        {
            var page = document.GetPage(CheckPage(document, markup.PageIndex));
            var geometry = PageGeometry.Of(page);
            switch (markup)
            {
                case HighlightMarkup m: AddTextMarkup(document, page, geometry, m.Rects, m.Color, underline: false); break;
                case UnderlineMarkup m: AddTextMarkup(document, page, geometry, m.Rects, m.Color, underline: true); break;
                case NoteMarkup m: AddNote(page, geometry, m); break;
                case InkMarkup m: AddInk(document, page, geometry, m); break;
                case ShapeMarkup m: AddShape(document, page, geometry, m); break;
                case TextBoxContent m: AddTextBox(document, page, geometry, m); break;
                case ImageContent m: AddImage(page, geometry, m); break;
                default: throw new NotSupportedException($"Unknown markup {markup.GetType().Name}.");
            }
        });
    }

    private static void AddTextMarkup(PdfDocument document, PdfPage page, PageGeometry g, IReadOnlyList<TextRect> rects, RgbColor color, bool underline)
    {
        var lines = rects.Where(r => !r.IsEmpty).ToList();
        if (lines.Count == 0) throw new ArgumentException("Nothing to mark: select some text first.");

        // QuadPoints per line: top-left, top-right, bottom-left, bottom-right (as Acrobat writes them).
        var quads = new List<float>();
        foreach (var r in lines)
        {
            foreach (var (x, y) in new[] { (r.Left, r.Top), (r.Right, r.Top), (r.Left, r.Bottom), (r.Right, r.Bottom) })
            {
                var (ux, uy) = g.ToUser(x, y);
                quads.Add(ux);
                quads.Add(uy);
            }
        }

        var bounds = lines.Aggregate((a, b) => a.Union(b));
        var rect = g.ToUser(bounds);
        var annotation = underline
            ? PdfTextMarkupAnnotation.CreateUnderline(rect, quads.ToArray())
            : PdfTextMarkupAnnotation.CreateHighLight(rect, quads.ToArray());
        Decorate(annotation, color);

        var appearance = NewAppearance(rect, out var canvas, document);
        if (underline)
        {
            canvas.SetStrokeColor(ToColor(color));
            foreach (var r in lines)
            {
                var thickness = Math.Max(0.75, r.Height / 14);
                canvas.SetLineWidth((float)thickness);
                var y = r.Bottom - thickness / 2;
                var (x1, y1) = g.ToUser(r.Left, y);
                var (x2, y2) = g.ToUser(r.Right, y);
                canvas.MoveTo(x1, y1).LineTo(x2, y2).Stroke();
            }
        }
        else
        {
            canvas.SetExtGState(new PdfExtGState().SetBlendMode(PdfName.Multiply));
            canvas.SetFillColor(ToColor(color));
            for (var i = 0; i < quads.Count; i += 8)
            {
                // TL, TR, BR, BL
                canvas.MoveTo(quads[i], quads[i + 1])
                    .LineTo(quads[i + 2], quads[i + 3])
                    .LineTo(quads[i + 6], quads[i + 7])
                    .LineTo(quads[i + 4], quads[i + 5])
                    .ClosePath();
            }
            canvas.Fill();
        }
        canvas.Release();

        annotation.SetNormalAppearance(appearance.GetPdfObject());
        page.AddAnnotation(annotation);
    }

    private static void AddNote(PdfPage page, PageGeometry g, NoteMarkup m)
    {
        // The icon's top-left corner sits at the clicked point, kept inside the page.
        var x = Math.Clamp(m.At.X, 0, Math.Max(0, g.ViewWidth - NoteIconSize));
        var y = Math.Clamp(m.At.Y, 0, Math.Max(0, g.ViewHeight - NoteIconSize));
        var (ux, uy) = g.ToUser(x, y);
        // With NoRotate the icon is drawn upright from the rect's top-left corner in user space.
        var rect = new Rectangle(ux, uy - NoteIconSize, NoteIconSize, NoteIconSize);

        var annotation = new PdfTextAnnotation(rect)
            .SetIconName(new PdfName("Comment"))
            .SetOpen(false);
        Decorate(annotation, m.Color, FlagPrint | FlagNoZoom | FlagNoRotate);
        annotation.SetContents(m.Text);
        page.AddAnnotation(annotation);
    }

    private static void AddInk(PdfDocument document, PdfPage page, PageGeometry g, InkMarkup m)
    {
        var strokes = m.Strokes.Where(s => s.Count > 0).Select(s => s.Select(g.ToUser).ToList()).ToList();
        if (strokes.Count == 0) throw new ArgumentException("The drawing is empty.");

        var width = (float)Math.Max(0.5, m.Width);
        var all = strokes.SelectMany(s => s).ToList();
        var rect = Inflate(Bounds(all), width);

        var inkList = new PdfArray();
        foreach (var stroke in strokes)
        {
            var path = new PdfArray();
            foreach (var (x, y) in stroke)
            {
                path.Add(new PdfNumber(x));
                path.Add(new PdfNumber(y));
            }
            inkList.Add(path);
        }

        var annotation = new PdfInkAnnotation(rect, inkList);
        Decorate(annotation, m.Color);
        SetBorderWidth(annotation, width);

        var appearance = NewAppearance(rect, out var canvas, document);
        canvas.SetStrokeColor(ToColor(m.Color)).SetLineWidth(width).SetLineCapStyle(1).SetLineJoinStyle(1);
        foreach (var stroke in strokes)
        {
            canvas.MoveTo(stroke[0].X, stroke[0].Y);
            // A single point (a tap) becomes a dot thanks to the round cap.
            if (stroke.Count == 1) canvas.LineTo(stroke[0].X, stroke[0].Y);
            foreach (var (x, y) in stroke.Skip(1)) canvas.LineTo(x, y);
            canvas.Stroke();
        }
        canvas.Release();

        annotation.SetNormalAppearance(appearance.GetPdfObject());
        page.AddAnnotation(annotation);
    }

    private static void AddShape(PdfDocument document, PdfPage page, PageGeometry g, ShapeMarkup m)
    {
        var width = (float)Math.Max(0.5, m.Width);
        var start = g.ToUser(m.Start);
        var end = g.ToUser(m.End);

        PdfAnnotation annotation;
        Rectangle rect;
        if (m.Kind == ShapeKind.Line)
        {
            rect = Inflate(Bounds([start, end]), width);
            annotation = new PdfLineAnnotation(rect, [start.X, start.Y, end.X, end.Y]);
        }
        else
        {
            rect = Bounds([start, end]);
            if (rect.GetWidth() < width || rect.GetHeight() < width)
                throw new ArgumentException("The shape is too small.");
            annotation = m.Kind == ShapeKind.Ellipse ? new PdfCircleAnnotation(rect) : new PdfSquareAnnotation(rect);
        }
        Decorate(annotation, m.Color);
        SetBorderWidth(annotation, width);

        var appearance = NewAppearance(rect, out var canvas, document);
        canvas.SetStrokeColor(ToColor(m.Color)).SetLineWidth(width).SetLineCapStyle(1).SetLineJoinStyle(1);
        var inner = Inflate(rect, -width / 2); // the border is drawn inside the rect
        switch (m.Kind)
        {
            case ShapeKind.Line:
                canvas.MoveTo(start.X, start.Y).LineTo(end.X, end.Y);
                break;
            case ShapeKind.Ellipse:
                canvas.Ellipse(inner.GetLeft(), inner.GetBottom(), inner.GetRight(), inner.GetTop());
                break;
            default:
                canvas.Rectangle(inner);
                break;
        }
        canvas.Stroke();
        canvas.Release();

        annotation.SetNormalAppearance(appearance.GetPdfObject());
        page.AddAnnotation(annotation);
    }

    private static void AddTextBox(PdfDocument document, PdfPage page, PageGeometry g, TextBoxContent m)
    {
        if (string.IsNullOrWhiteSpace(m.Text)) throw new ArgumentException("The text box is empty.");
        if (m.Box.Width < 1) throw new ArgumentException("The text box is too narrow.");

        var canvas = new PdfCanvas(page, true);
        canvas.SaveState();
        var u = g.UprightMatrix();
        canvas.ConcatMatrix(u[0], u[1], u[2], u[3], u[4], u[5]);

        // The box sets the width and where the text starts; it may grow down to the page bottom.
        var box = g.ToUpright(m.Box);
        var area = new Rectangle(box.GetLeft(), 0, box.GetWidth(), box.GetTop());
        using (var layout = new Canvas(canvas, area))
        {
            layout.Add(new Paragraph(m.Text.Replace("\r\n", "\n"))
                .SetFont(Fonts.Create())
                .SetFontSize((float)m.FontSize)
                .SetFontColor(ToColor(m.Color))
                .SetMargin(0)
                .SetMultipliedLeading(1.2f));
        }
        canvas.RestoreState();
        canvas.Release();
    }

    private static void AddImage(PdfPage page, PageGeometry g, ImageContent m)
    {
        var image = LoadImage(m.ImageBytes, "the image");
        var box = g.ToUpright(m.Box);
        if (box.GetWidth() < 1 || box.GetHeight() < 1) throw new ArgumentException("The image area is too small.");

        // Fit inside the box, keeping the aspect ratio, anchored at the box's top-left.
        var scale = Math.Min(box.GetWidth() / image.GetWidth(), box.GetHeight() / image.GetHeight());
        var width = image.GetWidth() * scale;
        var height = image.GetHeight() * scale;
        var target = new Rectangle(box.GetLeft(), box.GetTop() - height, width, height);

        var canvas = new PdfCanvas(page, true);
        canvas.SaveState();
        var u = g.UprightMatrix();
        canvas.ConcatMatrix(u[0], u[1], u[2], u[3], u[4], u[5]);
        canvas.AddImageFittedIntoRectangle(image, target, false);
        canvas.RestoreState();
        canvas.Release();
    }

    // ---------------------------------------------------------------- Helpers

    private static void Decorate(PdfAnnotation annotation, RgbColor color, int flags = FlagPrint)
    {
        annotation.SetColor([(float)color.R, (float)color.G, (float)color.B]);
        annotation.SetFlags(flags);
        annotation.Put(PdfName.M, new PdfDate().GetPdfObject());
        if (annotation is PdfMarkupAnnotation markup)
        {
            markup.SetTitle(new PdfString(Environment.UserName, PdfEncodings.UNICODE_BIG));
            markup.SetCreationDate(new PdfDate().GetPdfObject());
        }
    }

    private static void SetBorderWidth(PdfAnnotation annotation, float width)
    {
        var border = new PdfDictionary();
        border.Put(PdfName.W, new PdfNumber(width));
        border.Put(PdfName.S, PdfName.S);
        annotation.Put(PdfName.BS, border);
    }

    /// <summary>An appearance stream whose BBox is the annotation rect in user space, so we draw in user coordinates.</summary>
    private static PdfFormXObject NewAppearance(Rectangle rect, out PdfCanvas canvas, PdfDocument document)
    {
        var form = new PdfFormXObject(rect);
        canvas = new PdfCanvas(form, document);
        return form;
    }

    private static Rectangle Bounds(IReadOnlyList<(float X, float Y)> points)
    {
        var minX = points.Min(p => p.X);
        var minY = points.Min(p => p.Y);
        return new Rectangle(minX, minY, points.Max(p => p.X) - minX, points.Max(p => p.Y) - minY);
    }

    private static Rectangle Inflate(Rectangle r, float by) =>
        new(r.GetLeft() - by, r.GetBottom() - by, Math.Max(0, r.GetWidth() + 2 * by), Math.Max(0, r.GetHeight() + 2 * by));

    private static DeviceRgb ToColor(RgbColor c) => new((float)c.R, (float)c.G, (float)c.B);

    private static ITextPageSize ToITextSize(CorePageSize size)
    {
        if (size.Width < 1 || size.Height < 1 || size.Width > MaxPageSide || size.Height > MaxPageSide)
            throw new ArgumentOutOfRangeException(nameof(size), "Page sides must be between 1 and 14400 points.");
        return new ITextPageSize((float)size.Width, (float)size.Height);
    }

    private static ImageData LoadImage(byte[] bytes, string what)
    {
        try
        {
            return ImageDataFactory.Create(bytes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new PdfEditException($"Could not read {what}: it is not a supported image (JPEG, PNG, BMP, GIF, TIFF).", ex);
        }
    }

    private static int CheckPage(PdfDocument document, int index)
    {
        if (index < 0 || index >= document.GetNumberOfPages())
            throw new ArgumentOutOfRangeException(nameof(index), $"Page {index + 1} does not exist.");
        return index + 1;
    }

    private static void CheckInsertIndex(PdfDocument document, int index)
    {
        if (index < 0 || index > document.GetNumberOfPages())
            throw new ArgumentOutOfRangeException(nameof(index), $"Cannot insert at position {index + 1}.");
    }

    private static PdfDocument OpenRead(byte[] pdf, string what = "the document")
    {
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            return new PdfDocument(new PdfReader(new MemoryStream(pdf, writable: false)));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or ArgumentException))
        {
            throw new PdfEditException($"Could not read {what}: {ex.Message}", ex);
        }
    }

    /// <summary>Opens <paramref name="pdf"/> for changes and returns the rewritten file.</summary>
    private static byte[] Stamp(byte[] pdf, Action<PdfDocument> edit)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var output = new MemoryStream();
        PdfDocument document;
        try
        {
            document = new PdfDocument(new PdfReader(new MemoryStream(pdf, writable: false)), new PdfWriter(output));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or ArgumentException))
        {
            throw new PdfEditException(ex is iText.Kernel.Exceptions.BadPasswordException
                ? "This PDF is protected against changes (it needs the owner password)."
                : $"Could not edit the document: {ex.Message}", ex);
        }
        return Finish(document, output, edit);
    }

    private static byte[] Write(Action<PdfDocument> build)
    {
        var output = new MemoryStream();
        return Finish(new PdfDocument(new PdfWriter(output)), output, build);
    }

    private static byte[] Finish(PdfDocument document, MemoryStream output, Action<PdfDocument> edit)
    {
        try
        {
            edit(document);
            document.Close();
            return output.ToArray();
        }
        catch (Exception ex) when (ex is iText.Commons.Exceptions.ITextException)
        {
            throw new PdfEditException($"The edit failed: {ex.Message}", ex);
        }
        finally
        {
            if (!document.IsClosed())
            {
                try { document.Close(); } catch (Exception) { /* already failing */ }
            }
        }
    }

    /// <summary>Text font: Arial from Windows (embedded subset, full Unicode), or Helvetica when missing.</summary>
    private static class Fonts
    {
        private static readonly Lazy<byte[]?> Program = new(() =>
        {
            var path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        });

        public static PdfFont Create() => Program.Value is { } bytes
            ? PdfFontFactory.CreateFont(bytes, PdfEncodings.IDENTITY_H, PdfFontFactory.EmbeddingStrategy.PREFER_EMBEDDED)
            : PdfFontFactory.CreateFont(iText.IO.Font.Constants.StandardFonts.HELVETICA);
    }
}
