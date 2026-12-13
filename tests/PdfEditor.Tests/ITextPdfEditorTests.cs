using iText.Kernel.Pdf;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Text;
using PdfEditor.Pdf.IText;
using static PdfEditor.Tests.EditingTestHelpers;

namespace PdfEditor.Tests;

public class ITextPdfEditorTests
{
    private readonly ITextPdfEditor _editor = new();

    private byte[] Pages(params string[] texts) =>
        _editor.Merge(texts.Select(t => _editor.CreateFromText(t, new TextDocumentOptions(PageSizes.A4))).ToList());

    private static List<string> AnnotationTypes(byte[] pdf, int page = 0)
    {
        using var doc = new PdfDocument(new PdfReader(new MemoryStream(pdf)));
        return doc.GetPage(page + 1).GetAnnotations().Select(a => a.GetSubtype().GetValue()).ToList();
    }

    // ---------------------------------------------------------------- Create

    [Fact]
    public void Creates_blank_document_with_requested_pages_and_size()
    {
        var pdf = _editor.CreateBlank(3, PageSizes.Letter);

        using var view = View(pdf);
        Assert.Equal(3, view.PageCount);
        Assert.Equal(612, view.GetPageSize(2).Width, precision: 0);
        Assert.Equal(792, view.GetPageSize(2).Height, precision: 0);
    }

    [Fact]
    public void Creates_one_page_per_image_sized_by_image_dpi()
    {
        var red = Bmp(200, 100, 255, 0, 0, dpi: 144);   // 100 x 50 points
        var blue = Bmp(96, 192, 0, 0, 255, dpi: 96);    // 72 x 144 points

        var pdf = _editor.CreateFromImages([red, blue]);

        using var view = View(pdf);
        Assert.Equal(2, view.PageCount);
        Assert.Equal(100, view.GetPageSize(0).Width, precision: 0);
        Assert.Equal(50, view.GetPageSize(0).Height, precision: 0);
        Assert.Equal(144, view.GetPageSize(1).Height, precision: 0);
        var pixel = Render(pdf, 0).Pixel(50, 25);
        Assert.True(pixel.R > 200 && pixel.G < 50 && pixel.B < 50);
    }

    [Fact]
    public void Invalid_image_throws_PdfEditException()
    {
        Assert.Throws<PdfEditException>(() => _editor.CreateFromImages([[1, 2, 3, 4]]));
    }

    [Fact]
    public void Creates_text_document_with_unicode_and_flows_onto_new_pages()
    {
        var text = "Ação e coração: olá!\n" + string.Join("\n", Enumerable.Range(1, 120).Select(i => $"Line {i}"));

        var pdf = _editor.CreateFromText(text, new TextDocumentOptions(PageSizes.A4));

        var pages = PageTexts(pdf);
        Assert.True(pages.Count >= 2, "120 lines must not fit on one A4 page");
        Assert.Contains("Ação e coração: olá!", pages[0]);
        Assert.Contains("Line 120", pages[^1]);
    }

    [Fact]
    public void Empty_text_makes_one_blank_page()
    {
        Assert.Equal(1, _editor.GetPageCount(_editor.CreateFromText("", new TextDocumentOptions(PageSizes.A4))));
    }

    // ---------------------------------------------------------------- Pages

    [Fact]
    public void Rotates_selected_pages()
    {
        var pdf = _editor.RotatePages(Pages("A", "B"), [1], 90);

        using var view = View(pdf);
        Assert.Equal(595, view.GetPageSize(0).Width, precision: 0);
        Assert.Equal(842, view.GetPageSize(1).Width, precision: 0); // landscape now

        var back = _editor.RotatePages(pdf, [1], -90);
        using var view2 = View(back);
        Assert.Equal(595, view2.GetPageSize(1).Width, precision: 0);
    }

    [Fact]
    public void Deletes_pages()
    {
        var pdf = _editor.DeletePages(Pages("A", "B", "C", "D"), [0, 2]);

        Assert.Equal(["B", "D"], PageTexts(pdf));
    }

    [Fact]
    public void Cannot_delete_every_page()
    {
        Assert.Throws<PdfEditException>(() => _editor.DeletePages(Pages("A", "B"), [0, 1]));
    }

    [Fact]
    public void Reorders_pages()
    {
        var pdf = _editor.ReorderPages(Pages("A", "B", "C", "D"), [3, 0, 2, 1]);

        Assert.Equal(["D", "A", "C", "B"], PageTexts(pdf));
    }

    [Fact]
    public void Reorder_rejects_an_order_that_is_not_a_permutation()
    {
        Assert.Throws<ArgumentException>(() => _editor.ReorderPages(Pages("A", "B"), [0, 0]));
    }

    [Fact]
    public void Inserts_blank_pages_in_the_middle_and_at_the_end()
    {
        var source = Pages("A", "B");
        var middle = _editor.InsertBlankPages(source, 1, 2, PageSizes.A4);
        var end = _editor.InsertBlankPages(source, 2, 1, PageSizes.Letter);

        Assert.Equal(["A", "", "", "B"], PageTexts(middle));
        Assert.Equal(["A", "B", ""], PageTexts(end));
    }

    [Fact]
    public void Inserts_pages_from_another_pdf()
    {
        var pdf = _editor.InsertPages(Pages("A", "B"), 1, Pages("X", "Y"));

        Assert.Equal(["A", "X", "Y", "B"], PageTexts(pdf));
    }

    [Fact]
    public void Merges_and_extracts()
    {
        var merged = _editor.Merge([Pages("A"), Pages("B", "C")]);
        Assert.Equal(["A", "B", "C"], PageTexts(merged));

        var part = _editor.Extract(merged, [2, 0]);
        Assert.Equal(["C", "A"], PageTexts(part));
    }

    [Fact]
    public void Corrupt_input_throws_PdfEditException()
    {
        Assert.Throws<PdfEditException>(() => _editor.RotatePages("not a pdf"u8.ToArray(), [0], 90));
    }

    // ---------------------------------------------------------------- Markup

    [Fact]
    public void Adds_highlight_over_text_and_keeps_text_readable()
    {
        var pdf = Pages("Highlight me please");
        using var view = View(pdf);
        var text = view.GetPageText(0);
        var rects = new TextSelection(text, 0, text.Text.Trim().Length - 1).Rects;

        var marked = _editor.AddMarkup(pdf, new HighlightMarkup(0, RgbColor.Yellow, rects));

        Assert.Equal(["Highlight"], AnnotationTypes(marked));
        var r = rects[0];
        // Between letters (top of the line box) the highlight shows yellow.
        var pixel = Render(marked).Pixel(r.Left + 2, r.Top + 1);
        Assert.True(pixel.R > 200 && pixel.G > 150 && pixel.B < 100, $"expected yellow, got {pixel}");
    }

    [Fact]
    public void Adds_underline_note_ink_and_shapes()
    {
        var pdf = Pages("Some text here");
        var view = new TextRect(100, 100, 200, 120);

        pdf = _editor.AddMarkup(pdf, new UnderlineMarkup(0, RgbColor.Red, [view]));
        pdf = _editor.AddMarkup(pdf, new NoteMarkup(0, RgbColor.Yellow, new ViewPoint(300, 300), "A comment"));
        pdf = _editor.AddMarkup(pdf, new InkMarkup(0, RgbColor.Blue, 2, [[new(50, 400), new(80, 420), new(120, 400)]]));
        pdf = _editor.AddMarkup(pdf, new ShapeMarkup(0, RgbColor.Red, 2, ShapeKind.Rectangle, new(100, 500), new(200, 560)));
        pdf = _editor.AddMarkup(pdf, new ShapeMarkup(0, RgbColor.Green, 2, ShapeKind.Ellipse, new(300, 500), new(400, 560)));
        pdf = _editor.AddMarkup(pdf, new ShapeMarkup(0, RgbColor.Black, 2, ShapeKind.Line, new(100, 700), new(400, 700)));

        Assert.Equal(["Underline", "Text", "Ink", "Square", "Circle", "Line"], AnnotationTypes(pdf));

        var page = Render(pdf);
        Assert.True(page.HasInkNear(150, 119), "underline");
        Assert.True(page.HasInkNear(310, 310, 6), "note icon");
        Assert.True(page.HasInkNear(80, 420), "ink");
        Assert.True(page.HasInkNear(101, 530), "rectangle left edge");
        Assert.False(page.HasInkNear(150, 530), "rectangle is not filled");
        Assert.True(page.HasInkNear(301, 530), "ellipse left edge");
        Assert.True(page.HasInkNear(250, 700), "line");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Markup_lands_where_the_user_drew_it_on_rotated_pages(int rotation)
    {
        var pdf = _editor.RotatePages(_editor.CreateBlank(1, PageSizes.A4), [0], rotation);

        pdf = _editor.AddMarkup(pdf, new ShapeMarkup(0, RgbColor.Red, 2, ShapeKind.Rectangle, new(50, 60), new(150, 120)));

        var page = Render(pdf);
        Assert.True(page.HasInkNear(51, 90), "left edge");
        Assert.True(page.HasInkNear(149, 90), "right edge");
        Assert.True(page.HasInkNear(100, 61), "top edge");
        Assert.False(page.HasInkNear(100, 90, 10), "inside stays empty");
        Assert.False(page.HasInkNear(300, 300, 10), "nothing elsewhere");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(270)]
    public void Text_box_is_upright_and_starts_at_the_box_on_rotated_pages(int rotation)
    {
        var pdf = _editor.RotatePages(_editor.CreateBlank(1, PageSizes.A4), [0], rotation);

        pdf = _editor.AddMarkup(pdf, new TextBoxContent(0, RgbColor.Black, new TextRect(100, 200, 400, 260), "Hello box ação", 14));

        using var view = View(pdf);
        var text = view.GetPageText(0);
        Assert.Contains("Hello box ação", text.Text);
        var first = text.GetRects(0, 1)[0];
        var last = text.GetRects(4, 1)[0]; // the "o" of Hello
        Assert.InRange(first.Left, 99, 112);
        Assert.InRange(first.Top, 199, 215);
        Assert.True(last.Left > first.Left, "text reads left to right, upright");
        Assert.InRange(last.CenterY, first.CenterY - 2, first.CenterY + 2);
    }

    [Fact]
    public void Long_text_box_wraps_inside_the_box_width()
    {
        var words = string.Join(" ", Enumerable.Repeat("word", 60));
        var pdf = _editor.AddMarkup(_editor.CreateBlank(1, PageSizes.A4),
            new TextBoxContent(0, RgbColor.Black, new TextRect(100, 100, 250, 140), words, 12));

        using var view = View(pdf);
        var text = view.GetPageText(0);
        var boxes = Enumerable.Range(0, text.Text.Length).Select(i => text.GetRects(i, 1)).Where(r => r.Count > 0).Select(r => r[0]).Where(r => !r.IsEmpty).ToList();
        Assert.All(boxes, b => Assert.InRange(b.Right, 100, 252));
        Assert.True(boxes.Max(b => b.Bottom) > 140, "text grows below the drawn box instead of being cut");
    }

    [Fact]
    public void Adds_image_fitted_inside_the_box_keeping_aspect_ratio()
    {
        var image = Bmp(200, 100, 0, 160, 0); // 2:1
        var pdf = _editor.AddMarkup(_editor.CreateBlank(1, PageSizes.A4), new ImageContent(0, new TextRect(100, 100, 300, 300), image));

        var page = Render(pdf);
        var inside = page.Pixel(200, 150);   // the image fills 200x100 at the top of the box
        var below = page.Pixel(200, 250);
        Assert.True(inside.G > 120 && inside.R < 50, $"expected green, got {inside}");
        Assert.True(below.IsWhite(), "aspect ratio kept: nothing below the image");
    }

    [Fact]
    public void Highlight_without_text_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => _editor.AddMarkup(_editor.CreateBlank(1, PageSizes.A4), new HighlightMarkup(0, RgbColor.Yellow, [])));
    }
}
