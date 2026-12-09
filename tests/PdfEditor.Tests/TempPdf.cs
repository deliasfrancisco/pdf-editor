namespace PdfEditor.Tests;

/// <summary>A temp file path that is deleted when disposed.</summary>
internal sealed class TempPdf : IDisposable
{
    public TempPdf(string? name = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "PdfEditor.Tests");
        Directory.CreateDirectory(folder);
        FilePath = Path.Combine(folder, name ?? $"{Guid.NewGuid():N}.pdf");
    }

    public string FilePath { get; }

    public void Dispose()
    {
        try { File.Delete(FilePath); } catch (IOException) { }
    }
}
