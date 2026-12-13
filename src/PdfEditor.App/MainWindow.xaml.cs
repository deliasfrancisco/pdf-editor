using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PdfEditor.App.ViewModels;

namespace PdfEditor.App;

/// <summary>
/// View glue only: forwards viewport, mouse and DPI information to the view model
/// and applies the scroll positions it asks for.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _viewModel.ScrollRequested += OnScrollRequested;
        Loaded += (_, _) => _viewModel.SetMonitorScale(VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _viewModel.SetMonitorScale(newDpi.DpiScaleX);
    }

    private void OnScrollRequested(object? sender, double offset)
    {
        // Page sizes may just have changed (zoom, new document): lay out first so the extent is right.
        PageScroller.UpdateLayout();
        PageScroller.ScrollToVerticalOffset(offset);
        // Centre horizontally when pages are wider than the viewport.
        if (PageScroller.ExtentWidth > PageScroller.ViewportWidth)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
                () => PageScroller.ScrollToHorizontalOffset((PageScroller.ExtentWidth - PageScroller.ViewportWidth) / 2));
    }

    private void PageScroller_ScrollChanged(object sender, ScrollChangedEventArgs e) =>
        _viewModel.SetViewport(e.VerticalOffset, e.ViewportWidth, e.ViewportHeight);

    private void PageScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _viewModel.ZoomByWheel(e.Delta);
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------ Text selection

    private void Page_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PageViewModel page } element) return;
        PageScroller.Focus(); // so Ctrl+C reaches the window, not the search box
        element.CaptureMouse();
        var position = e.GetPosition(element);
        _viewModel.BeginSelection(page, position.X, position.Y);
        e.Handled = true;
    }

    private void Page_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { IsMouseCaptured: true } element) return;
        var position = e.GetPosition(element);
        _viewModel.ExtendSelection(position.X, position.Y);
    }

    private void Page_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element) element.ReleaseMouseCapture();
    }

    // ------------------------------------------------------------ Thumbnails

    private void Thumbnail_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageViewModel page }) _viewModel.ThumbnailShown(page);
    }

    private void Thumbnail_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageViewModel page }) _viewModel.ThumbnailHidden(page);
    }

    private void ThumbnailList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThumbnailList.SelectedItem is not PageViewModel page) return;
        ThumbnailList.ScrollIntoView(page);
        // Only a user pick navigates; selection changes coming from scrolling are already in sync.
        if (ThumbnailList.IsKeyboardFocusWithin && page != _viewModel.CurrentPage)
            _viewModel.GoToPage(page);
    }

    // ------------------------------------------------------------ Menu and search

    private void Find_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void RecentMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: RecentFileItem item })
            _viewModel.OpenRecentCommand.Execute(item.Path);
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
}
