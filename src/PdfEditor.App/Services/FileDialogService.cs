using System.IO;
using Microsoft.Win32;

namespace PdfEditor.App.Services;

public interface IFileDialogService
{
    string? PickPdfToOpen();

    IReadOnlyList<string> PickPdfsToOpen(string title);

    string? PickPdfToSave(string suggestedName, string title = "Save PDF");

    IReadOnlyList<string> PickImages(bool multiple);

    string? PickTextFile();

    string? PickFolder(string title);
}

public sealed class FileDialogService : IFileDialogService
{
    private const string PdfFilter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*";
    private const string ImageFilter = "Images (*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff)|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|All files (*.*)|*.*";

    public string? PickPdfToOpen()
    {
        var dialog = new OpenFileDialog { Title = "Open PDF", Filter = PdfFilter, CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string> PickPdfsToOpen(string title)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = PdfFilter, CheckFileExists = true, Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public string? PickPdfToSave(string suggestedName, string title = "Save PDF")
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = PdfFilter,
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileName(suggestedName),
        };
        var folder = Path.GetDirectoryName(suggestedName);
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) dialog.InitialDirectory = folder;
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public IReadOnlyList<string> PickImages(bool multiple)
    {
        var dialog = new OpenFileDialog
        {
            Title = multiple ? "Choose images (one page each)" : "Choose an image",
            Filter = ImageFilter,
            CheckFileExists = true,
            Multiselect = multiple,
        };
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public string? PickTextFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a text file",
            Filter = "Text files (*.txt;*.md;*.csv;*.log)|*.txt;*.md;*.csv;*.log|All files (*.*)|*.*",
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
