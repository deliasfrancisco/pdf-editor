using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PdfEditor.App.Services;
using PdfEditor.App.ViewModels;
using PdfEditor.Core.Documents;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Recent;
using PdfEditor.Core.Rendering;
using PdfEditor.Pdf.IText;
using PdfEditor.Pdf.Pdfium;
using Serilog;

namespace PdfEditor.App;

public partial class App : Application
{
    private IHost? _host;

    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PdfEditor");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                Path.Combine(DataFolder, "logs", "pdfeditor-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14)
            .CreateLogger();

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _host = Host.CreateDefaultBuilder(e.Args)
            .UseContentRoot(AppContext.BaseDirectory)
            .UseSerilog()
            .ConfigureServices(services =>
            {
                // PDF engines
                services.AddSingleton<IPdfRenderer, PdfiumRenderer>();
                services.AddSingleton<IPdfDocumentFactory, ITextDocumentFactory>();
                services.AddSingleton<IPdfEditor, ITextPdfEditor>();

                // UI services
                services.AddSingleton<IFileDialogService, FileDialogService>();
                services.AddSingleton<IClipboardService, ClipboardService>();
                services.AddSingleton<IDialogService, DialogService>();
                services.AddSingleton<IRecentFilesStore>(new JsonRecentFilesStore(Path.Combine(DataFolder, "recent.json")));
                services.AddSingleton(sp => new RecentFiles(sp.GetRequiredService<IRecentFilesStore>()));

                // View models and windows
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();

        await _host.StartAsync();
        Log.Information("PDF Editor started");

        var window = _host.Services.GetRequiredService<MainWindow>();
        window.Show();

        // "PdfEditor.exe file.pdf" opens that file (used later by the .pdf file association).
        var fileArg = e.Args.FirstOrDefault(a => a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (fileArg is not null)
            await _host.Services.GetRequiredService<MainViewModel>().OpenFileAsync(fileArg);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            _host.Services.GetRequiredService<MainViewModel>().Dispose();
            await _host.StopAsync(TimeSpan.FromSeconds(2));
            _host.Dispose();
        }
        Log.Information("PDF Editor exited");
        await Log.CloseAndFlushAsync();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _host?.Services.GetService<ILogger<App>>()?.LogError(e.Exception, "Unhandled UI exception");
        MessageBox.Show(e.Exception.Message, "PDF Editor", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
