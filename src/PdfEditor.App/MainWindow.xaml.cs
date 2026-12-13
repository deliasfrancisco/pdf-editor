using System.ComponentModel;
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
    private bool _closeConfirmed;

    // Thumbnail drag-and-drop (reorder pages).
    private Point _dragStart;
    private PageViewModel? _dragCandidate;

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

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closeConfirmed) return;
        e.Cancel = true;
        // Ask after the Closing event returns: calling Close from inside it is not allowed.
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (await _viewModel.ConfirmCloseAsync())
        {
            _closeConfirmed = true;
            Close();
        }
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

    // ------------------------------------------------------------ Mouse on pages (selection and edit tools)

    private void Page_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PageViewModel page } element) return;
        PageScroller.Focus(); // so Ctrl+C reaches the window, not the search box
        element.CaptureMouse();
        var position = e.GetPosition(element);
        _viewModel.PointerDown(page, position.X, position.Y);
        e.Handled = true;
    }

    private void Page_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { IsMouseCaptured: true } element) return;
        var position = e.GetPosition(element);
        _viewModel.PointerMove(position.X, position.Y);
    }

    private async void Page_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { IsMouseCaptured: true } element) return;
        var position = e.GetPosition(element);
        element.ReleaseMouseCapture();
        await _viewModel.PointerUpAsync(position.X, position.Y);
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

    private void Thumbnail_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // The context menu acts on the current page: make the right-clicked one current first.
        if (sender is FrameworkElement { DataContext: PageViewModel page } && page != _viewModel.CurrentPage)
            _viewModel.GoToPage(page);
    }

    private void Thumbnail_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(ThumbnailList);
        _dragCandidate = (sender as FrameworkElement)?.DataContext as PageViewModel;
    }

    private void Thumbnail_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is not { } page || sender is not DependencyObject source) return;
        var delta = e.GetPosition(ThumbnailList) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragCandidate = null;
        DragDrop.DoDragDrop(source, new DataObject(typeof(PageViewModel), page), DragDropEffects.Move);
    }

    private void ThumbnailList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(PageViewModel)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private async void ThumbnailList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(PageViewModel)) is not PageViewModel dragged) return;
        e.Handled = true;

        // Drop on the upper half of a thumbnail = before it, lower half = after it.
        var target = ItemUnder(e.GetPosition(ThumbnailList));
        int insertAt;
        if (target is { DataContext: PageViewModel over })
        {
            var after = e.GetPosition(target).Y > target.ActualHeight / 2;
            insertAt = over.Index + (after ? 1 : 0);
        }
        else
        {
            insertAt = _viewModel.PageCount; // below the last thumbnail
        }

        // Index after removing the dragged page from its old place.
        var to = insertAt > dragged.Index ? insertAt - 1 : insertAt;
        await _viewModel.MovePageAsync(dragged.Index, Math.Clamp(to, 0, _viewModel.PageCount - 1));
    }

    private ListBoxItem? ItemUnder(Point point)
    {
        var hit = ThumbnailList.InputHitTest(point) as DependencyObject;
        while (hit is not null and not ListBoxItem) hit = VisualTreeHelper.GetParent(hit);
        return hit as ListBoxItem;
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
