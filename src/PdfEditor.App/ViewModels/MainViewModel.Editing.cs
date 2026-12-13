using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PdfEditor.App.Services;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Text;

namespace PdfEditor.App.ViewModels;

/// <summary>What a mouse drag on a page does.</summary>
public enum EditTool
{
    Select,
    Highlight,
    Underline,
    Note,
    Draw,
    Rectangle,
    Ellipse,
    Line,
    TextBox,
    Image,
}

public sealed record ColorOption(string Name, RgbColor Color)
{
    public SolidColorBrush Brush { get; } = MakeBrush(Color);

    private static SolidColorBrush MakeBrush(RgbColor c)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(
            (byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255)));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Phase 2 editing: every change goes through the editing engine on a background thread and is
/// recorded in the working document's history (undo/redo); the view then reloads from the new bytes.
/// </summary>
public sealed partial class MainViewModel
{
    private const double MinShapeSize = 3; // points; smaller drags count as clicks

    // Current drag with a drawing tool, in page points (view space).
    private PageViewModel? _gesturePage;
    private ViewPoint _gestureStart;
    private ViewPoint _gestureEnd;
    private List<ViewPoint>? _inkPoints;

    public IReadOnlyList<ColorOption> Colors { get; } =
    [
        new("Yellow", RgbColor.Yellow),
        new("Green", RgbColor.Green),
        new("Blue", RgbColor.Blue),
        new("Red", RgbColor.Red),
        new("Black", RgbColor.Black),
    ];

    public IReadOnlyList<double> StrokeWidths { get; } = [1, 2, 3, 5, 8];

    public IReadOnlyList<double> FontSizes { get; } = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 40, 48];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageCursor))]
    public partial EditTool Tool { get; set; } = EditTool.Select;

    [ObservableProperty]
    public partial ColorOption SelectedColor { get; set; }

    [ObservableProperty]
    public partial double StrokeWidth { get; set; } = 2;

    [ObservableProperty]
    public partial double FontSize { get; set; } = 12;

    public Cursor PageCursor => IsTextTool ? Cursors.IBeam : Cursors.Cross;

    public bool IsDirty => _working?.IsDirty == true;

    public string UndoHeader => _working?.History.UndoDescription is { } d ? $"_Undo {d}" : "_Undo";

    public string RedoHeader => _working?.History.RedoDescription is { } d ? $"_Redo {d}" : "_Redo";

    private bool IsTextTool => Tool is EditTool.Select or EditTool.Highlight or EditTool.Underline;

    partial void OnToolChanged(EditTool value)
    {
        CancelGesture();
        if (value is not (EditTool.Select or EditTool.Highlight or EditTool.Underline)) ClearSelection();
        Status = value switch
        {
            EditTool.Select => "Select text: drag over it.",
            EditTool.Highlight => "Highlight: drag over text.",
            EditTool.Underline => "Underline: drag over text.",
            EditTool.Note => "Note: click where the note goes.",
            EditTool.Draw => "Draw: drag to draw freehand.",
            EditTool.Rectangle or EditTool.Ellipse => "Drag to draw the shape.",
            EditTool.Line => "Drag from start to end.",
            EditTool.TextBox => "Text box: drag the box width (or click), then type.",
            EditTool.Image => "Image: drag the area (or click), then choose the image.",
            _ => Status,
        };
    }

    partial void OnIsBusyChanged(bool value) => RefreshCommands();

    private void OnWorkingContentChanged(object? sender, EventArgs e)
    {
        if (sender is WorkingDocument working && ReferenceEquals(working, _working))
            _ = ShowDocumentAsync(working, reset: false);
    }

    private void OnWorkingStateChanged(object? sender, EventArgs e)
    {
        WindowTitle = _working is null ? "PDF Editor" : $"{(_working.IsDirty ? "*" : "")}{_working.DisplayName} - PDF Editor";
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(UndoHeader));
        OnPropertyChanged(nameof(RedoHeader));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        IRelayCommand[] commands =
        [
            OpenCommand, OpenRecentCommand, NewBlankCommand, NewFromImagesCommand, NewFromTextCommand, NewFromTextFileCommand,
            CombineFilesCommand, SaveCommand, SaveAsCommand, SplitCommand, ExtractPagesCommand,
            UndoCommand, RedoCommand, HighlightSelectionCommand, UnderlineSelectionCommand,
            RotateRightCommand, RotateLeftCommand, RotateAllRightCommand, RotateAllLeftCommand,
            DeletePageCommand, DeletePagesCommand, InsertBlankPageCommand, InsertFromFileCommand,
            MovePageUpCommand, MovePageDownCommand,
        ];
        foreach (var command in commands) command.NotifyCanExecuteChanged();
    }

    private bool CanEdit() => HasDocument && !IsBusy;

    // ---------------------------------------------------------------- Running edits

    /// <summary>
    /// Runs an edit on the current bytes in the background and records it (undoable).
    /// <paramref name="goToPage"/> is where the view lands after reloading.
    /// </summary>
    private async Task<bool> RunEditAsync(string description, Func<byte[], byte[]> edit, int? goToPage = null)
    {
        if (_working is not { } working || IsBusy) return false;

        IsBusy = true;
        Status = $"{description}...";
        try
        {
            var before = working.Bytes;
            var after = await Task.Run(() => edit(before));
            if (!ReferenceEquals(working, _working) || !ReferenceEquals(before, working.Bytes)) return false;

            _pendingPageIndex = goToPage;
            working.Apply(description, after); // raises ContentChanged: the view reloads
            Status = description;
            _logger.LogInformation("Edit: {Description}", description);
            return true;
        }
        catch (ArgumentException ex)
        {
            Status = ex.Message; // a user mistake, such as a shape too small to draw
            return false;
        }
        catch (Exception ex) when (ex is PdfEditException or InvalidOperationException or IOException)
        {
            Status = ex.Message;
            _logger.LogWarning(ex, "Edit failed: {Description}", description);
            _dialogs.ShowError(ex.Message);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Shows a newly created PDF as a new, unsaved document.</summary>
    private async Task OpenCreatedAsync(string name, Func<byte[]> create)
    {
        if (IsBusy || !await ConfirmCloseAsync()) return;

        IsBusy = true;
        Status = $"Creating {name}...";
        try
        {
            var bytes = await Task.Run(create);
            if (await ShowDocumentAsync(new WorkingDocument(bytes, null, name), reset: true))
                Status = $"Created {name} ({PageCount} page(s)). Save it with Ctrl+S.";
        }
        catch (Exception ex) when (ex is PdfEditException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            _logger.LogWarning(ex, "Could not create {Name}", name);
            _dialogs.ShowError(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---------------------------------------------------------------- File: new, combine

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task NewBlankAsync()
    {
        if (_dialogs.AskNewDocument() is not { } options) return;
        await OpenCreatedAsync("Untitled.pdf", () => _editor.CreateBlank(options.PageCount, options.PageSize));
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task NewFromImagesAsync()
    {
        var files = _fileDialogs.PickImages(multiple: true);
        if (files.Count == 0) return;
        var name = files.Count == 1 ? Path.ChangeExtension(Path.GetFileName(files[0]), ".pdf") : "Images.pdf";
        await OpenCreatedAsync(name, () => _editor.CreateFromImages(files.Select(File.ReadAllBytes).ToList()));
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task NewFromTextAsync()
    {
        var text = _dialogs.PromptText("New PDF from text", "Type or paste the text:", multiline: true);
        if (text is null) return;
        await OpenCreatedAsync("Text.pdf", () => _editor.CreateFromText(text, new TextDocumentOptions(PageSizes.A4)));
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task NewFromTextFileAsync()
    {
        if (_fileDialogs.PickTextFile() is not { } file) return;
        await OpenCreatedAsync(Path.ChangeExtension(Path.GetFileName(file), ".pdf"),
            () => _editor.CreateFromText(File.ReadAllText(file), new TextDocumentOptions(PageSizes.A4)));
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task CombineFilesAsync()
    {
        var files = _fileDialogs.PickPdfsToOpen("Choose the PDFs to combine (in order: hold Ctrl to pick several)");
        if (files.Count == 0) return;
        if (files.Count == 1)
        {
            _dialogs.ShowError("Choose at least two PDFs to combine. To add pages to the open document, use Page > Insert Pages from File.");
            return;
        }
        // The dialog does not keep click order; sort by name so the order is predictable.
        var ordered = files.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        await OpenCreatedAsync("Combined.pdf", () => _editor.Merge(ordered.Select(File.ReadAllBytes).ToList()));
    }

    // ---------------------------------------------------------------- File: save, split, extract

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task SaveAsync() => SaveCurrentAsync(forceAsk: false);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task SaveAsAsync() => SaveCurrentAsync(forceAsk: true);

    private async Task<bool> SaveCurrentAsync(bool forceAsk)
    {
        if (_working is not { } working) return false;

        var path = working.FilePath;
        if (forceAsk || path is null)
        {
            path = _fileDialogs.PickPdfToSave(working.FilePath ?? working.DisplayName);
            if (path is null) return false;
        }

        IsBusy = true;
        try
        {
            await Task.Run(() => working.SaveAs(path));
            _recent.Add(working.FilePath!);
            RefreshRecentFiles();
            Status = $"Saved {working.DisplayName}";
            _logger.LogInformation("Saved {Path}", working.FilePath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = $"Could not save: {ex.Message}";
            _logger.LogWarning(ex, "Save failed for {Path}", path);
            _dialogs.ShowError($"Could not save {Path.GetFileName(path)}:\n{ex.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Asks to save unsaved changes. Returns false when the user cancels (keep the document open).</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (_working is not { IsDirty: true } working) return true;
        return _dialogs.AskSaveChanges(working.DisplayName) switch
        {
            SaveChoice.Save => await SaveCurrentAsync(forceAsk: false),
            SaveChoice.Discard => true,
            _ => false,
        };
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SplitAsync()
    {
        if (_working is not { } working || _dialogs.AskSplit(PageCount) is not { } options) return;

        var groups = options.EveryPages is { } size
            ? PageRanges.Chunks(PageCount, size)
            : PageRanges.ParseGroups(options.Ranges!, PageCount);
        if (_fileDialogs.PickFolder("Choose the folder for the split files") is not { } folder) return;

        var bytes = working.Bytes;
        var baseName = Path.GetFileNameWithoutExtension(working.DisplayName);
        IsBusy = true;
        Status = "Splitting...";
        try
        {
            var written = await Task.Run(() =>
            {
                var paths = new List<string>();
                foreach (var group in groups)
                {
                    var part = _editor.Extract(bytes, group);
                    var path = UniquePath(Path.Combine(folder, $"{baseName} (pages {PageRanges.Format(group)}).pdf"));
                    File.WriteAllBytes(path, part);
                    paths.Add(path);
                }
                return paths;
            });
            Status = $"Saved {written.Count} file(s) to {folder}";
            _logger.LogInformation("Split {Name} into {Count} files in {Folder}", working.DisplayName, written.Count, folder);
        }
        catch (Exception ex) when (ex is PdfEditException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            _logger.LogWarning(ex, "Split failed");
            _dialogs.ShowError(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task ExtractPagesAsync()
    {
        if (_working is not { } working) return;
        if (AskPages("Extract pages", "Pages to copy into a new PDF (for example 1-3, 5):", CurrentPageNumber.ToString()) is not { } pages) return;
        var baseName = Path.GetFileNameWithoutExtension(working.DisplayName);
        var suggested = Path.Combine(Path.GetDirectoryName(working.FilePath) ?? string.Empty, $"{baseName} (pages {PageRanges.Format(pages)}).pdf");
        if (_fileDialogs.PickPdfToSave(suggested, "Save extracted pages") is not { } path) return;

        var bytes = working.Bytes;
        IsBusy = true;
        try
        {
            await Task.Run(() => File.WriteAllBytes(path, _editor.Extract(bytes, pages)));
            Status = $"Saved {pages.Count} page(s) to {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is PdfEditException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
            _dialogs.ShowError(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(folder, $"{name} ({i}).pdf");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    /// <summary>Asks for a page range; shows the error and asks again when it does not parse.</summary>
    private IReadOnlyList<int>? AskPages(string title, string prompt, string initial)
    {
        while (true)
        {
            var text = _dialogs.PromptText(title, prompt, initial);
            if (text is null) return null;
            try
            {
                return PageRanges.Parse(text, PageCount);
            }
            catch (FormatException ex)
            {
                _dialogs.ShowError(ex.Message);
                initial = text;
            }
        }
    }

    // ---------------------------------------------------------------- Edit: undo, redo

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_working?.History is not { CanUndo: true } history) return;
        var description = history.UndoDescription;
        history.Undo();
        Status = $"Undone: {description}";
    }

    private bool CanUndo() => CanEdit() && _working!.History.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (_working?.History is not { CanRedo: true } history) return;
        var description = history.RedoDescription;
        history.Redo();
        Status = $"Redone: {description}";
    }

    private bool CanRedo() => CanEdit() && _working!.History.CanRedo;

    [RelayCommand(CanExecute = nameof(CanMarkSelection))]
    private Task HighlightSelectionAsync() => MarkSelectionAsync(underline: false);

    [RelayCommand(CanExecute = nameof(CanMarkSelection))]
    private Task UnderlineSelectionAsync() => MarkSelectionAsync(underline: true);

    private bool CanMarkSelection() => CanEdit() && _selection is not null;

    private async Task MarkSelectionAsync(bool underline)
    {
        if (_selection is not { } selection || _selectionPage is not { } page) return;
        var rects = selection.Rects;
        var color = SelectedColor.Color;
        ClearSelection();
        PageMarkup markup = underline
            ? new UnderlineMarkup(page.Index, color, rects)
            : new HighlightMarkup(page.Index, color, rects);
        await RunEditAsync(underline ? "Underline text" : "Highlight text", pdf => _editor.AddMarkup(pdf, markup), page.Index);
    }

    // ---------------------------------------------------------------- Pages

    private int CurrentIndex => CurrentPage?.Index ?? 0;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RotateRightAsync() => RotateAsync([CurrentIndex], 90, "Rotate page");

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RotateLeftAsync() => RotateAsync([CurrentIndex], -90, "Rotate page");

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RotateAllRightAsync() => RotateAsync(Enumerable.Range(0, PageCount).ToList(), 90, "Rotate all pages");

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task RotateAllLeftAsync() => RotateAsync(Enumerable.Range(0, PageCount).ToList(), -90, "Rotate all pages");

    private Task RotateAsync(IReadOnlyList<int> pages, int degrees, string description) =>
        RunEditAsync(description, pdf => _editor.RotatePages(pdf, pages, degrees), CurrentIndex);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task DeletePageAsync()
    {
        var index = CurrentIndex;
        return RunEditAsync($"Delete page {index + 1}", pdf => _editor.DeletePages(pdf, [index]), Math.Max(0, Math.Min(index, PageCount - 2)));
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task DeletePagesAsync()
    {
        if (AskPages("Delete pages", "Pages to delete (for example 2, 4-6):", CurrentPageNumber.ToString()) is not { } pages) return;
        await RunEditAsync($"Delete pages {PageRanges.Format(pages)}", pdf => _editor.DeletePages(pdf, pages), Math.Max(0, pages[0] - 1));
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task InsertBlankPageAsync()
    {
        var at = CurrentIndex + 1;
        var size = CurrentPage?.Size ?? PageSizes.A4;
        return RunEditAsync("Insert blank page", pdf => _editor.InsertBlankPages(pdf, at, 1, size), at);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task InsertFromFileAsync()
    {
        if (_fileDialogs.PickPdfToOpen() is not { } file) return;
        var at = CurrentIndex + 1;
        byte[] other;
        try
        {
            other = await Task.Run(() => File.ReadAllBytes(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError(ex.Message);
            return;
        }
        await RunEditAsync($"Insert pages from {Path.GetFileName(file)}", pdf => _editor.InsertPages(pdf, at, other), at);
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private Task MovePageUpAsync() => MovePageAsync(CurrentIndex, CurrentIndex - 1);

    private bool CanMoveUp() => CanEdit() && CurrentIndex > 0;

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private Task MovePageDownAsync() => MovePageAsync(CurrentIndex, CurrentIndex + 1);

    private bool CanMoveDown() => CanEdit() && CurrentIndex < PageCount - 1;

    /// <summary>Moves the page at <paramref name="from"/> so it ends up at index <paramref name="to"/>.</summary>
    public Task MovePageAsync(int from, int to)
    {
        var count = PageCount;
        if (!CanEdit() || from == to || from < 0 || from >= count || to < 0 || to >= count) return Task.CompletedTask;

        var order = Enumerable.Range(0, count).ToList();
        order.RemoveAt(from);
        order.Insert(to, from);
        return RunEditAsync($"Move page {from + 1}", pdf => _editor.ReorderPages(pdf, order), to);
    }

    partial void OnCurrentPageChanged(PageViewModel? value)
    {
        MovePageUpCommand.NotifyCanExecuteChanged();
        MovePageDownCommand.NotifyCanExecuteChanged();
    }

    // ---------------------------------------------------------------- Mouse on pages (called by the view)

    /// <summary>Mouse down on a page. Coordinates are DIPs relative to the page.</summary>
    public void PointerDown(PageViewModel page, double x, double y)
    {
        if (!CanEdit() && !(HasDocument && Tool == EditTool.Select)) return;
        if (IsTextTool)
        {
            BeginSelection(page, x, y);
            return;
        }

        CancelGesture();
        _gesturePage = page;
        _gestureStart = _gestureEnd = ToPoints(page, x, y);
        _inkPoints = Tool == EditTool.Draw ? [_gestureStart] : null;
        UpdatePreview();
    }

    public void PointerMove(double x, double y)
    {
        if (IsTextTool)
        {
            ExtendSelection(x, y);
            HighlightSelectionCommand.NotifyCanExecuteChanged();
            UnderlineSelectionCommand.NotifyCanExecuteChanged();
            return;
        }
        if (_gesturePage is not { } page) return;

        var point = ToPoints(page, x, y);
        _gestureEnd = point;
        if (_inkPoints is { } ink)
        {
            var last = ink[^1];
            if (Math.Abs(point.X - last.X) + Math.Abs(point.Y - last.Y) < 0.75) return;
            ink.Add(point);
        }
        UpdatePreview();
    }

    public async Task PointerUpAsync(double x, double y)
    {
        if (IsTextTool)
        {
            if (Tool != EditTool.Select && _selection is not null) await MarkSelectionAsync(Tool == EditTool.Underline);
            return;
        }
        if (_gesturePage is not { } page) return;

        _gestureEnd = ToPoints(page, x, y);
        var (start, end, ink) = (_gestureStart, _gestureEnd, _inkPoints);
        var color = SelectedColor.Color;
        var width = StrokeWidth;
        var isClick = Math.Abs(end.X - start.X) < MinShapeSize && Math.Abs(end.Y - start.Y) < MinShapeSize;
        CancelGesture();

        switch (Tool)
        {
            case EditTool.Draw when ink is { Count: > 0 }:
                await RunEditAsync("Draw", pdf => _editor.AddMarkup(pdf, new InkMarkup(page.Index, color, width, [ink])), page.Index);
                break;

            case EditTool.Rectangle or EditTool.Ellipse or EditTool.Line when !isClick:
                var kind = Tool switch { EditTool.Ellipse => ShapeKind.Ellipse, EditTool.Line => ShapeKind.Line, _ => ShapeKind.Rectangle };
                await RunEditAsync($"Add {kind.ToString().ToLowerInvariant()}",
                    pdf => _editor.AddMarkup(pdf, new ShapeMarkup(page.Index, color, width, kind, start, end)), page.Index);
                break;

            case EditTool.Note:
                var note = _dialogs.PromptText("Note", "Note text:", multiline: true);
                if (!string.IsNullOrWhiteSpace(note))
                    await RunEditAsync("Add note", pdf => _editor.AddMarkup(pdf, new NoteMarkup(page.Index, color, start, note)), page.Index);
                break;

            case EditTool.TextBox:
                var box = isClick ? DefaultBox(page, start, 220, 40) : Normalize(start, end);
                var text = _dialogs.PromptText("Text box", "Text to add to the page:", multiline: true);
                var fontSize = FontSize;
                if (!string.IsNullOrWhiteSpace(text))
                    await RunEditAsync("Add text box", pdf => _editor.AddMarkup(pdf, new TextBoxContent(page.Index, color, box, text, fontSize)), page.Index);
                break;

            case EditTool.Image:
                var area = isClick ? DefaultBox(page, start, 200, 200) : Normalize(start, end);
                if (_fileDialogs.PickImages(multiple: false) is not [var file]) break;
                byte[] image;
                try
                {
                    image = await Task.Run(() => File.ReadAllBytes(file));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _dialogs.ShowError(ex.Message);
                    break;
                }
                await RunEditAsync("Add image", pdf => _editor.AddMarkup(pdf, new ImageContent(page.Index, area, image)), page.Index);
                break;
        }
    }

    [RelayCommand]
    private void CancelTool()
    {
        if (_gesturePage is not null) CancelGesture();
        else if (_selection is not null) ClearSelection();
        else Tool = EditTool.Select;
    }

    private void CancelGesture()
    {
        if (_gesturePage is { } page) page.Preview = null;
        _gesturePage = null;
        _inkPoints = null;
    }

    private ViewPoint ToPoints(PageViewModel page, double x, double y)
    {
        var scale = _layout?.Scale ?? Core.Viewing.Zoom.PixelsPerPoint;
        return new ViewPoint(Math.Clamp(x / scale, 0, page.Size.Width), Math.Clamp(y / scale, 0, page.Size.Height));
    }

    private static TextRect Normalize(ViewPoint a, ViewPoint b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    /// <summary>A box of up to width x height points at a clicked point, kept inside the page.</summary>
    private static TextRect DefaultBox(PageViewModel page, ViewPoint at, double width, double height)
    {
        var w = Math.Min(width, Math.Max(20, page.Size.Width - at.X - 10));
        var h = Math.Min(height, Math.Max(20, page.Size.Height - at.Y - 10));
        var left = Math.Min(at.X, page.Size.Width - w);
        var top = Math.Min(at.Y, page.Size.Height - h);
        return new TextRect(left, top, left + w, top + h);
    }

    private void UpdatePreview()
    {
        if (_gesturePage is not { } page) return;
        var scale = _layout?.Scale ?? Core.Viewing.Zoom.PixelsPerPoint;
        Point P(ViewPoint v) => new(v.X * scale, v.Y * scale);

        var start = P(_gestureStart);
        var end = P(_gestureEnd);
        Geometry? geometry = Tool switch
        {
            EditTool.Draw when _inkPoints is { } ink => Polyline(ink.Select(P).ToList()),
            EditTool.Rectangle or EditTool.TextBox or EditTool.Image => new RectangleGeometry(new Rect(start, end)),
            EditTool.Ellipse => new EllipseGeometry(new Rect(start, end)),
            EditTool.Line => new LineGeometry(start, end),
            _ => null,
        };
        geometry?.Freeze();
        page.PreviewStroke = Tool is EditTool.TextBox or EditTool.Image ? Brushes.DodgerBlue : SelectedColor.Brush;
        page.PreviewThickness = Tool is EditTool.TextBox or EditTool.Image ? 1 : Math.Max(1, StrokeWidth * scale);
        page.Preview = geometry;
    }

    private static StreamGeometry Polyline(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(points[0], isFilled: false, isClosed: false);
        context.PolyLineTo(points.Skip(1).DefaultIfEmpty(points[0]).ToList(), isStroked: true, isSmoothJoin: true);
        return geometry;
    }
}
