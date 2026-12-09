using Microsoft.Win32;

namespace PdfEditor.App.Services;

public interface IFileDialogService
{
    string? PickPdfToOpen();
}

public sealed class FileDialogService : IFileDialogService
{
    public string? PickPdfToOpen()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open PDF",
            Filter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
