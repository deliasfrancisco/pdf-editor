using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PdfEditor.App.Imaging;
using PdfEditor.App.Services;
using PdfEditor.Core.Documents;
using PdfEditor.Core.Rendering;

namespace PdfEditor.App.ViewModels;

public sealed partial class MainViewModel(
    IPdfRenderer renderer,
    IFileDialogService fileDialogs,
    ILogger<MainViewModel> logger) : ObservableObject, IDisposable
{
    private IRenderDocument? _document;

    [ObservableProperty]
    public partial BitmapSource? PageImage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    public partial string? FileName { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Open a PDF to get started.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    public partial bool IsBusy { get; set; }

    public string WindowTitle => FileName is null ? "PDF Editor" : $"{FileName} - PDF Editor";

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync()
    {
        var path = fileDialogs.PickPdfToOpen();
        if (path is not null)
            await OpenFileAsync(path);
    }

    private bool CanOpen() => !IsBusy;

    /// <summary>Opens a PDF and renders page 1 on a background thread (Phase 0 milestone).</summary>
    public async Task OpenFileAsync(string path)
    {
        IsBusy = true;
        Status = $"Opening {Path.GetFileName(path)}...";
        try
        {
            var (document, image) = await Task.Run(() =>
            {
                var doc = renderer.Open(path);
                try
                {
                    var page = doc.RenderPage(0, dpi: 96);
                    return (doc, page.ToBitmapSource());
                }
                catch
                {
                    doc.Dispose();
                    throw;
                }
            });

            _document?.Dispose();
            _document = document;
            PageImage = image;
            FileName = Path.GetFileName(path);
            Status = $"Page 1 of {document.PageCount}";
            logger.LogInformation("Opened {Path} ({Pages} pages)", path, document.PageCount);
        }
        catch (PdfOpenException ex)
        {
            Status = ex.Message;
            logger.LogWarning(ex, "Failed to open {Path}", path);
        }
        catch (Exception ex)
        {
            Status = $"Unexpected error: {ex.Message}";
            logger.LogError(ex, "Unexpected error opening {Path}", path);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Dispose()
    {
        _document?.Dispose();
        _document = null;
    }
}
