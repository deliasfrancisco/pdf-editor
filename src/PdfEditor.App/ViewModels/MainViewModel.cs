using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PdfEditor.App.Imaging;
using PdfEditor.App.Services;
using PdfEditor.Core.Documents;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Recent;
using PdfEditor.Core.Rendering;
using PdfEditor.Core.Text;
using PdfEditor.Core.Viewing;

namespace PdfEditor.App.ViewModels;

public sealed record RecentFileItem(string Path)
{
    public string FileName => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
}

/// <summary>
/// Viewer (Phase 1) and editor (Phase 2, see MainViewModel.Editing.cs): continuous scrolling with lazy rendering, zoom, thumbnails,
/// text search, text selection and recent files.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const double PageGap = 12;
    private const double PagePadding = 16;
    private const double FitMargin = 24;
    private const double SelectionDragThreshold = 3;

    private readonly IPdfRenderer _renderer;
    private readonly IPdfEditor _editor;
    private readonly IFileDialogService _fileDialogs;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly RecentFiles _recent;
    private readonly ILogger<MainViewModel> _logger;

    private WorkingDocument? _working;
    private int _viewVersion;
    private int? _pendingPageIndex;
    private IRenderDocument? _document;
    private int _generation;
    private PageLayout? _layout;
    private ConcurrentDictionary<int, PageText> _texts = new(); // per document
    private readonly HashSet<PageViewModel> _rendered = [];
    private readonly HashSet<PageViewModel> _visibleThumbnails = [];
    private bool _pumping;

    private double _viewportOffset;
    private double _viewportWidth;
    private double _viewportHeight;

    private IReadOnlyList<TextMatch> _matches = [];
    private ILookup<int, int> _matchesByPage = EmptyLookup();
    private int _currentMatch = -1;
    private string? _searchedQuery;
    private CancellationTokenSource? _searchCts;

    private PageViewModel? _selectionPage;
    private (double X, double Y) _selectionStart;
    private TextSelection? _selection;

    public MainViewModel(
        IPdfRenderer renderer,
        IPdfEditor editor,
        IFileDialogService fileDialogs,
        IDialogService dialogs,
        IClipboardService clipboard,
        RecentFiles recent,
        ILogger<MainViewModel> logger)
    {
        _renderer = renderer;
        _editor = editor;
        _fileDialogs = fileDialogs;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _recent = recent;
        _logger = logger;
        SelectedColor = Colors[0];
        RefreshRecentFiles();
    }

    /// <summary>Raised when the view should scroll the page area to a vertical offset (DIPs).</summary>
    public event EventHandler<double>? ScrollRequested;

    public ObservableCollection<RecentFileItem> RecentFiles { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PageViewModel> Pages { get; private set; } = [];

    [ObservableProperty]
    public partial string WindowTitle { get; private set; } = "PDF Editor";

    [ObservableProperty]
    public partial string Status { get; set; } = "Open a PDF to get started.";

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    public partial double ZoomFactor { get; private set; } = 1.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFitWidth), nameof(IsFitPage))]
    public partial ZoomMode ZoomMode { get; private set; } = ZoomMode.FitWidth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPageNumber))]
    public partial PageViewModel? CurrentPage { get; private set; }

    [ObservableProperty]
    public partial string PageNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowThumbnails { get; set; } = true;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool MatchCase { get; set; }

    [ObservableProperty]
    public partial string SearchStatus { get; set; } = string.Empty;

    /// <summary>Monitor scale (1.0 = 96 dpi), so pages render sharp on high-DPI screens.</summary>
    public double MonitorScale { get; private set; } = 1.0;

    public bool HasDocument => _document is not null && _working is not null;

    public int PageCount => Pages.Count;

    public int CurrentPageNumber => CurrentPage?.Number ?? 0;

    public string ZoomText => $"{ZoomFactor * 100:0}%";

    public bool IsFitWidth => ZoomMode == ZoomMode.FitWidth;

    public bool IsFitPage => ZoomMode == ZoomMode.FitPage;

    public bool HasRecentFiles => RecentFiles.Count > 0;

    // ---------------------------------------------------------------- Open / recent

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync()
    {
        var path = _fileDialogs.PickPdfToOpen();
        if (path is not null)
            await OpenFileAsync(path);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenRecentAsync(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (!File.Exists(path))
        {
            _recent.Remove(path);
            RefreshRecentFiles();
            Status = $"File not found, removed from recent files: {path}";
            return;
        }
        await OpenFileAsync(path);
    }

    [RelayCommand]
    private void ClearRecentFiles()
    {
        _recent.Clear();
        RefreshRecentFiles();
    }

    private bool CanOpen() => !IsBusy;

    /// <summary>Opens a PDF. Pages are laid out right away and rendered lazily as they scroll into view.</summary>
    public async Task OpenFileAsync(string path)
    {
        if (IsBusy || !await ConfirmCloseAsync()) return;

        IsBusy = true;
        Status = $"Opening {Path.GetFileName(path)}...";
        try
        {
            var working = await Task.Run(() => WorkingDocument.Load(path));
            if (await ShowDocumentAsync(working, reset: true))
            {
                _recent.Add(working.FilePath!);
                RefreshRecentFiles();
                Status = $"{PageCount} page(s)";
                _logger.LogInformation("Opened {Path} ({Pages} pages)", path, PageCount);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Could not open '{Path.GetFileName(path)}': {ex.Message}";
            _logger.LogWarning(ex, "Failed to read {Path}", path);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Makes <paramref name="working"/> the current document, or reloads the view after an edit
    /// (same document). The bytes are rendered from memory, so the view always matches the edits.
    /// Returns false when the PDF could not be shown (the previous document stays).
    /// </summary>
    private async Task<bool> ShowDocumentAsync(WorkingDocument working, bool reset)
    {
        var version = ++_viewVersion;
        var bytes = working.Bytes;
        try
        {
            var (document, sizes) = await Task.Run(() =>
            {
                var doc = _renderer.Open(bytes, working.FilePath ?? working.DisplayName);
                try
                {
                    var pageSizes = Enumerable.Range(0, doc.PageCount).Select(doc.GetPageSize).ToList();
                    return (doc, pageSizes);
                }
                catch
                {
                    doc.Dispose();
                    throw;
                }
            });

            // A newer edit, undo or open finished first: it wins.
            if (version != _viewVersion)
            {
                document.Dispose();
                return false;
            }

            // Where to land after the reload: the page an edit asked for, else the same spot.
            var keepPage = Math.Clamp(_pendingPageIndex ?? CurrentPage?.Index ?? 0, 0, Math.Max(0, sizes.Count - 1));
            var keepFraction = 0.0;
            if (!reset && _layout is { PageCount: > 0 } old && CurrentPage is { } current && _pendingPageIndex is null)
                keepFraction = Math.Clamp((_viewportOffset - old.TopOf(current.Index)) / old.HeightOf(current.Index), 0, 1);
            _pendingPageIndex = null;

            if (!ReferenceEquals(working, _working))
            {
                DetachWorking();
                _working = working;
                _working.ContentChanged += OnWorkingContentChanged;
                _working.StateChanged += OnWorkingStateChanged;
            }

            CloseView();
            _document = document;
            _generation++;
            Pages = sizes.Select((size, i) => new PageViewModel(i, size)).ToList();
            OnPropertyChanged(nameof(HasDocument));
            OnPropertyChanged(nameof(PageCount));
            OnWorkingStateChanged(this, EventArgs.Empty);

            var page = reset || Pages.Count == 0 ? (Pages.Count > 0 ? Pages[0] : null) : Pages[keepPage];
            SetCurrentPage(page);
            _viewportOffset = 0;
            ApplyZoom(ZoomMode == ZoomMode.Custom ? ZoomFactor : ComputeFitZoom(ZoomMode), anchor: false);
            if (page is not null && _layout is not null && !reset)
                _viewportOffset = Math.Max(0, _layout.TopOf(page.Index) + keepFraction * _layout.HeightOf(page.Index) - (keepFraction == 0 ? PageGap / 2 : 0));
            ScrollRequested?.Invoke(this, _viewportOffset);
            UpdateRendering();
            return true;
        }
        catch (PdfOpenException ex)
        {
            Status = ex.Message;
            _logger.LogWarning(ex, "Failed to show {Name}", working.DisplayName);
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status = $"Unexpected error: {ex.Message}";
            _logger.LogError(ex, "Unexpected error showing {Name}", working.DisplayName);
            return false;
        }
    }

    private void RefreshRecentFiles()
    {
        RecentFiles.Clear();
        foreach (var path in _recent.Items) RecentFiles.Add(new RecentFileItem(path));
        OnPropertyChanged(nameof(HasRecentFiles));
    }

    /// <summary>Drops the rendered view (search, selection, bitmaps, PDFium document). The working document stays.</summary>
    private void CloseView()
    {
        _searchCts?.Cancel();
        ClearSearchResults();
        ClearSelection();
        CancelGesture();
        _rendered.Clear();
        _visibleThumbnails.Clear();
        _texts = new();
        _layout = null;
        _document?.Dispose();
        _document = null;
    }

    private void DetachWorking()
    {
        if (_working is null) return;
        _working.ContentChanged -= OnWorkingContentChanged;
        _working.StateChanged -= OnWorkingStateChanged;
        _working = null;
    }

    // ---------------------------------------------------------------- Viewport (called by the view)

    public void SetViewport(double offset, double width, double height)
    {
        var sizeChanged = Math.Abs(width - _viewportWidth) > 0.5 || Math.Abs(height - _viewportHeight) > 0.5;
        _viewportOffset = offset;
        _viewportWidth = width;
        _viewportHeight = height;

        if (sizeChanged && _layout is not null && ZoomMode != ZoomMode.Custom)
            ApplyZoom(ComputeFitZoom(ZoomMode), anchor: true);

        UpdateCurrentPage();
        UpdateRendering();
    }

    public void SetMonitorScale(double scale)
    {
        if (scale <= 0 || Math.Abs(scale - MonitorScale) < 0.01) return;
        MonitorScale = scale;
        foreach (var page in _visibleThumbnails) page.ReleaseThumbnail();
        UpdateRendering();
    }

    public void ThumbnailShown(PageViewModel page)
    {
        if (_visibleThumbnails.Add(page)) PumpRenders();
    }

    public void ThumbnailHidden(PageViewModel page)
    {
        if (_visibleThumbnails.Remove(page)) page.ReleaseThumbnail();
    }

    // ---------------------------------------------------------------- Navigation

    public void GoToPage(PageViewModel page)
    {
        if (_layout is null || page.Index >= _layout.PageCount) return;
        SetCurrentPage(page);
        ScrollRequested?.Invoke(this, Math.Max(0, _layout.TopOf(page.Index) - PageGap / 2));
    }

    [RelayCommand]
    private void NextPage()
    {
        if (CurrentPage is { } page && page.Index + 1 < Pages.Count) GoToPage(Pages[page.Index + 1]);
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (CurrentPage is { } page && page.Index > 0) GoToPage(Pages[page.Index - 1]);
    }

    [RelayCommand]
    private void GoToPageNumber()
    {
        if (int.TryParse(PageNumberText, out var number) && number >= 1 && number <= Pages.Count)
            GoToPage(Pages[number - 1]);
        else
            PageNumberText = CurrentPageNumber.ToString(CultureInfo.CurrentCulture);
    }

    private void UpdateCurrentPage()
    {
        if (_layout is null || _layout.PageCount == 0) return;

        // The current page is the one taking the most room in the viewport.
        var (first, last) = _layout.VisibleRange(_viewportOffset, _viewportHeight);
        var best = first;
        var bestVisible = -1.0;
        for (var i = first; i <= last; i++)
        {
            var top = _layout.TopOf(i);
            var visible = Math.Min(top + _layout.HeightOf(i), _viewportOffset + _viewportHeight) - Math.Max(top, _viewportOffset);
            if (visible > bestVisible + 1)
            {
                bestVisible = visible;
                best = i;
            }
        }
        if (Pages[best] != CurrentPage) SetCurrentPage(Pages[best]);
    }

    private void SetCurrentPage(PageViewModel? page)
    {
        CurrentPage = page;
        PageNumberText = page?.Number.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
    }

    // ---------------------------------------------------------------- Zoom

    [RelayCommand]
    private void ZoomIn() => SetCustomZoom(Zoom.StepUp(ZoomFactor));

    [RelayCommand]
    private void ZoomOut() => SetCustomZoom(Zoom.StepDown(ZoomFactor));

    [RelayCommand]
    private void ActualSize() => SetCustomZoom(1.0);

    [RelayCommand]
    private void SetZoomPercent(string? percent)
    {
        if (double.TryParse(percent, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            SetCustomZoom(value / 100);
    }

    [RelayCommand]
    private void FitWidth() => SetZoomMode(ZoomMode.FitWidth);

    [RelayCommand]
    private void FitPage() => SetZoomMode(ZoomMode.FitPage);

    /// <summary>Ctrl + mouse wheel.</summary>
    public void ZoomByWheel(int delta)
    {
        if (delta > 0) ZoomIn();
        else if (delta < 0) ZoomOut();
    }

    private void SetCustomZoom(double zoom)
    {
        ZoomMode = ZoomMode.Custom;
        ApplyZoom(zoom, anchor: true);
    }

    private void SetZoomMode(ZoomMode mode)
    {
        ZoomMode = mode;
        ApplyZoom(ComputeFitZoom(mode), anchor: true);
        if (mode == ZoomMode.FitPage && CurrentPage is { } page) GoToPage(page);
    }

    private double ComputeFitZoom(ZoomMode mode)
    {
        if (Pages.Count == 0 || _viewportWidth <= 0) return ZoomFactor;
        var page = CurrentPage ?? Pages[0];
        return mode switch
        {
            ZoomMode.FitWidth => Zoom.FitWidth(_viewportWidth, Pages.Max(p => p.Size.Width), FitMargin),
            ZoomMode.FitPage => Zoom.FitPage(_viewportWidth, _viewportHeight, page.Size.Width, page.Size.Height, FitMargin),
            _ => ZoomFactor,
        };
    }

    /// <summary>Relayouts all pages at a new zoom, keeping the same spot of the document at the top of the viewport.</summary>
    private void ApplyZoom(double zoom, bool anchor)
    {
        zoom = Zoom.Clamp(zoom);
        var old = _layout;
        var anchorPage = -1;
        var anchorFraction = 0.0;
        if (anchor && old is not null && old.PageCount > 0)
        {
            anchorPage = old.PageAt(_viewportOffset);
            anchorFraction = Math.Clamp((_viewportOffset - old.TopOf(anchorPage)) / old.HeightOf(anchorPage), 0, 1);
        }

        ZoomFactor = zoom;
        _layout = new PageLayout(Pages.Select(p => p.Size).ToList(), zoom, PageGap, PagePadding);
        foreach (var page in Pages)
        {
            page.Top = _layout.TopOf(page.Index);
            page.Width = _layout.WidthOf(page.Index);
            page.Height = _layout.HeightOf(page.Index);
        }
        RefreshAllOverlays();

        if (anchorPage >= 0)
        {
            _viewportOffset = _layout.TopOf(anchorPage) + anchorFraction * _layout.HeightOf(anchorPage);
            ScrollRequested?.Invoke(this, _viewportOffset);
        }
        UpdateRendering();
    }

    // ---------------------------------------------------------------- Lazy rendering

    /// <summary>Pages near the viewport keep a bitmap; the others release theirs.</summary>
    private (int First, int Last) WantedRange()
    {
        if (_layout is null || _layout.PageCount == 0) return (0, -1);
        var height = Math.Max(_viewportHeight, 1);
        return _layout.VisibleRange(_viewportOffset - height / 2, height * 2);
    }

    private void UpdateRendering()
    {
        var (first, last) = WantedRange();
        foreach (var page in _rendered.Where(p => p.Index < first || p.Index > last).ToList())
        {
            page.ReleaseImage();
            _rendered.Remove(page);
        }
        PumpRenders();
    }

    private double DesiredDpi(PageViewModel page) =>
        Zoom.RenderDpi(ZoomFactor, MonitorScale, page.Size.Width, page.Size.Height);

    private double ThumbnailDpi(PageViewModel page) =>
        page.Size.Width <= 0 ? 10 : PageViewModel.ThumbnailWidth * MonitorScale / (page.Size.Width / 72.0);

    private (PageViewModel Page, double Dpi, bool Thumbnail)? NextRenderJob()
    {
        if (_document is null) return null;

        // Visible pages first, nearest to the current page first.
        var (first, last) = WantedRange();
        var current = CurrentPage?.Index ?? first;
        PageViewModel? best = null;
        for (var i = first; i <= last; i++)
        {
            var page = Pages[i];
            if (Math.Abs(page.RenderedDpi - DesiredDpi(page)) < 0.5) continue;
            if (best is null || Math.Abs(i - current) < Math.Abs(best.Index - current)) best = page;
        }
        if (best is not null) return (best, DesiredDpi(best), false);

        var thumb = _visibleThumbnails.Where(p => !p.HasThumbnail).MinBy(p => p.Index);
        return thumb is null ? null : (thumb, ThumbnailDpi(thumb), true);
    }

    /// <summary>
    /// Renders one page at a time in the background (PDFium is single-threaded anyway).
    /// Each step re-picks the most useful job, so fast scrolling never builds a stale queue.
    /// </summary>
    private async void PumpRenders()
    {
        if (_pumping) return;
        _pumping = true;
        try
        {
            while (NextRenderJob() is { } job && _document is { } document)
            {
                var generation = _generation;
                var (page, dpi, thumbnail) = job;

                // Mark first so a failed page is not retried in a loop.
                if (thumbnail) page.HasThumbnail = true;
                else page.RenderedDpi = dpi;

                BitmapSource? bitmap = null;
                try
                {
                    bitmap = await Task.Run(() => document.RenderPage(page.Index, dpi).ToBitmapSource());
                }
                catch (Exception ex)
                {
                    if (generation == _generation)
                        _logger.LogWarning(ex, "Could not render page {Page}", page.Number);
                }

                if (generation != _generation || bitmap is null) continue;

                if (thumbnail)
                {
                    if (_visibleThumbnails.Contains(page)) page.Thumbnail = bitmap;
                    else page.HasThumbnail = false;
                    continue;
                }

                if (Math.Abs(page.RenderedDpi - dpi) >= 0.5) continue; // zoom changed meanwhile

                // It may have scrolled away while rendering.
                var (first, last) = WantedRange();
                if (page.Index < first || page.Index > last)
                {
                    page.ReleaseImage();
                    continue;
                }
                page.Image = bitmap;
                _rendered.Add(page);
            }
        }
        finally
        {
            _pumping = false;
        }
    }

    // ---------------------------------------------------------------- Search

    partial void OnSearchTextChanged(string value)
    {
        if (string.IsNullOrEmpty(value)) ClearSearch();
    }

    partial void OnMatchCaseChanged(bool value) => _searchedQuery = null;

    [RelayCommand]
    private Task FindNextAsync() => FindAsync(forward: true);

    [RelayCommand]
    private Task FindPreviousAsync() => FindAsync(forward: false);

    [RelayCommand]
    private void ClearSearch()
    {
        _searchCts?.Cancel();
        ClearSearchResults();
        RefreshAllOverlays();
    }

    private async Task FindAsync(bool forward)
    {
        if (_document is null || string.IsNullOrEmpty(SearchText)) return;

        if (SearchText != _searchedQuery)
        {
            if (!await RunSearchAsync(SearchText) || _matches.Count == 0) return;

            // Start from the current page.
            var from = CurrentPage?.Index ?? 0;
            GoToMatch(forward
                ? FirstIndex(_matches, m => m.PageIndex >= from, 0)
                : LastIndex(_matches, m => m.PageIndex <= from, _matches.Count - 1));
            return;
        }

        if (_matches.Count == 0) return;
        GoToMatch(forward
            ? (_currentMatch + 1) % _matches.Count
            : (_currentMatch - 1 + _matches.Count) % _matches.Count);
    }

    private async Task<bool> RunSearchAsync(string query)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        var cts = _searchCts = new CancellationTokenSource();
        var document = _document!;
        var texts = _texts;
        var matchCase = MatchCase;
        var pageCount = document.PageCount;
        IProgress<int> progress = new Progress<int>(done =>
        {
            if (!cts.IsCancellationRequested) SearchStatus = $"Searching... {done}/{pageCount}";
        });

        ClearSearchResults();
        RefreshAllOverlays();
        try
        {
            var matches = await Task.Run(() =>
            {
                var found = new List<TextMatch>();
                for (var i = 0; i < pageCount; i++)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    found.AddRange(TextSearch.Find(texts.GetOrAdd(i, document.GetPageText), query, matchCase));
                    if (i % 20 == 19) progress.Report(i + 1);
                }
                return found;
            }, cts.Token);

            if (cts.IsCancellationRequested) return false;
            _matches = matches;
            _matchesByPage = Enumerable.Range(0, matches.Count).ToLookup(i => matches[i].PageIndex);
            _searchedQuery = query;
            SearchStatus = matches.Count == 0 ? "No matches" : $"{matches.Count} matches";
            RefreshAllOverlays();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is ObjectDisposedException || cts.IsCancellationRequested)
        {
            return false; // the document was closed mid-search
        }
    }

    private void GoToMatch(int index)
    {
        var previous = _currentMatch >= 0 && _currentMatch < _matches.Count ? _matches[_currentMatch].PageIndex : -1;
        _currentMatch = index;
        var match = _matches[index];
        SearchStatus = $"{index + 1} of {_matches.Count}";

        if (previous >= 0 && previous != match.PageIndex) RefreshOverlays(Pages[previous]);
        RefreshOverlays(Pages[match.PageIndex]);

        if (_layout is null) return;
        var rect = match.Rects.Count > 0 ? match.Rects[0] : TextRect.Empty;
        var top = _layout.TopOf(match.PageIndex) + rect.Top * _layout.Scale;
        var bottom = top + rect.Height * _layout.Scale;
        if (top < _viewportOffset || bottom > _viewportOffset + _viewportHeight)
            ScrollRequested?.Invoke(this, Math.Max(0, top - _viewportHeight / 3));
    }

    private void ClearSearchResults()
    {
        _matches = [];
        _matchesByPage = EmptyLookup();
        _currentMatch = -1;
        _searchedQuery = null;
        SearchStatus = string.Empty;
    }

    private static ILookup<int, int> EmptyLookup() => Array.Empty<int>().ToLookup(i => i);

    private static int FirstIndex(IReadOnlyList<TextMatch> list, Func<TextMatch, bool> predicate, int fallback)
    {
        for (var i = 0; i < list.Count; i++) if (predicate(list[i])) return i;
        return fallback;
    }

    private static int LastIndex(IReadOnlyList<TextMatch> list, Func<TextMatch, bool> predicate, int fallback)
    {
        for (var i = list.Count - 1; i >= 0; i--) if (predicate(list[i])) return i;
        return fallback;
    }

    // ---------------------------------------------------------------- Selection and copy

    /// <summary>Mouse down on a page. Coordinates are DIPs relative to the page.</summary>
    public void BeginSelection(PageViewModel page, double x, double y)
    {
        ClearSelection();
        _selectionPage = page;
        _selectionStart = (x, y);
    }

    /// <summary>Mouse drag on the page where the selection began.</summary>
    public void ExtendSelection(double x, double y)
    {
        if (_selectionPage is not { } page || _layout is null || _document is null) return;

        if (_selection is null)
        {
            var (sx, sy) = _selectionStart;
            if (Math.Abs(x - sx) < SelectionDragThreshold && Math.Abs(y - sy) < SelectionDragThreshold) return;

            _selection = TextSelection.Begin(GetPageTextOrEmpty(page.Index), sx / _layout.Scale, sy / _layout.Scale);
            if (_selection is null) return;
        }
        else
        {
            var extended = _selection.ExtendTo(x / _layout.Scale, y / _layout.Scale);
            if (ReferenceEquals(extended, _selection)) return;
            _selection = extended;
        }

        RefreshOverlays(page);
        CopyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy()
    {
        if (_selection is null) return;
        var text = _selection.Text;
        Status = _clipboard.SetText(text)
            ? $"Copied {text.Length} character(s)"
            : "The clipboard is in use by another app. Try again.";
    }

    private bool CanCopy() => _selection is not null;

    private void ClearSelection()
    {
        var page = _selectionPage;
        _selection = null;
        _selectionPage = null;
        if (page is not null) RefreshOverlays(page);
        CopyCommand.NotifyCanExecuteChanged();
        HighlightSelectionCommand.NotifyCanExecuteChanged();
        UnderlineSelectionCommand.NotifyCanExecuteChanged();
    }

    // ---------------------------------------------------------------- Text and overlays

    private PageText GetPageTextOrEmpty(int pageIndex)
    {
        try
        {
            return _document is { } document ? _texts.GetOrAdd(pageIndex, document.GetPageText) : PageText.Empty(pageIndex);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Could not read text of page {Page}", pageIndex + 1);
            return PageText.Empty(pageIndex);
        }
    }

    private void RefreshAllOverlays()
    {
        foreach (var page in Pages)
            if (page.Overlays.Count > 0 || _matchesByPage.Contains(page.Index) || page == _selectionPage)
                RefreshOverlays(page);
    }

    private void RefreshOverlays(PageViewModel page)
    {
        var scale = _layout?.Scale ?? Zoom.PixelsPerPoint;
        var overlays = new List<OverlayRect>();

        foreach (var matchIndex in _matchesByPage[page.Index])
        {
            var kind = matchIndex == _currentMatch ? OverlayKind.CurrentMatch : OverlayKind.Match;
            overlays.AddRange(_matches[matchIndex].Rects.Select(r => ToOverlay(r, scale, kind)));
        }

        if (_selection is not null && page == _selectionPage)
            overlays.AddRange(_selection.Rects.Select(r => ToOverlay(r, scale, OverlayKind.Selection)));

        page.SetOverlays(overlays);
    }

    private static OverlayRect ToOverlay(TextRect rect, double scale, OverlayKind kind) =>
        new(rect.Left * scale, rect.Top * scale, rect.Width * scale, rect.Height * scale, kind);

    public void Dispose()
    {
        CloseView();
        DetachWorking();
        _searchCts?.Dispose();
        _searchCts = null;
    }
}
