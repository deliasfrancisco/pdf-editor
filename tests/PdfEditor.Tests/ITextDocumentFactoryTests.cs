using PdfEditor.Core.Documents;
using PdfEditor.Pdf.IText;

namespace PdfEditor.Tests;

public class ITextDocumentFactoryTests
{
    private readonly ITextDocumentFactory _factory = new();

    [Fact]
    public void Creates_pdf_and_reads_info_back()
    {
        using var temp = new TempPdf();
        _factory.CreateTextPdf(temp.FilePath, ["A", "B"]);

        var info = _factory.ReadInfo(temp.FilePath);

        Assert.Equal(2, info.PageCount);
        Assert.StartsWith("PDF-", info.PdfVersion);
    }

    [Fact]
    public void Corrupt_file_throws_PdfOpenException()
    {
        using var temp = new TempPdf();
        File.WriteAllText(temp.FilePath, "not a pdf");

        Assert.Throws<PdfOpenException>(() => _factory.ReadInfo(temp.FilePath));
    }
}
