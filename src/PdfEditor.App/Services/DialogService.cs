using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PdfEditor.Core.Editing;
using PdfEditor.Core.Rendering;

namespace PdfEditor.App.Services;

public enum SaveChoice
{
    Save,
    Discard,
    Cancel,
}

public sealed record NewDocumentOptions(int PageCount, PageSize PageSize);

/// <summary>How to split: every N pages, or one file per typed range.</summary>
public sealed record SplitOptions(int? EveryPages, string? Ranges);

public interface IDialogService
{
    SaveChoice AskSaveChanges(string documentName);

    /// <summary>Asks for text. Returns null when cancelled.</summary>
    string? PromptText(string title, string prompt, string initial = "", bool multiline = false);

    NewDocumentOptions? AskNewDocument();

    SplitOptions? AskSplit(int pageCount);

    void ShowError(string message);
}

/// <summary>Small modal dialogs, built in code (they are simple forms).</summary>
public sealed class DialogService : IDialogService
{
    private static readonly (string Name, PageSize Size)[] Sizes =
    [
        ("A4 (210 x 297 mm)", PageSizes.A4),
        ("Letter (8.5 x 11 in)", PageSizes.Letter),
        ("Legal (8.5 x 14 in)", PageSizes.Legal),
        ("A5 (148 x 210 mm)", PageSizes.A5),
    ];

    public SaveChoice AskSaveChanges(string documentName) =>
        MessageBox.Show(Owner(), $"Save changes to {documentName}?", "PDF Editor",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Warning) switch
        {
            MessageBoxResult.Yes => SaveChoice.Save,
            MessageBoxResult.No => SaveChoice.Discard,
            _ => SaveChoice.Cancel,
        };

    public void ShowError(string message) =>
        MessageBox.Show(Owner(), message, "PDF Editor", MessageBoxButton.OK, MessageBoxImage.Warning);

    public string? PromptText(string title, string prompt, string initial = "", bool multiline = false)
    {
        var box = new TextBox
        {
            Text = initial,
            AcceptsReturn = multiline,
            AcceptsTab = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            Height = multiline ? 220 : double.NaN,
            Width = multiline ? 460 : 320,
        };
        var hint = multiline ? "\n(Enter adds a line. Ctrl+Enter or OK to finish.)" : string.Empty;
        var dialog = Build(title, [Label(prompt + hint), box], box);
        if (multiline)
        {
            dialog.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
                {
                    dialog.DialogResult = true;
                    e.Handled = true;
                }
            };
        }
        box.SelectAll();
        return dialog.ShowDialog() == true ? box.Text : null;
    }

    public NewDocumentOptions? AskNewDocument()
    {
        var pages = new TextBox { Text = "1", Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
        var size = new ComboBox { ItemsSource = Sizes.Select(s => s.Name).ToList(), SelectedIndex = 0, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        var landscape = new CheckBox { Content = "Landscape", Margin = new Thickness(0, 8, 0, 0) };

        while (true)
        {
            var dialog = Build("New blank PDF", [Label("Number of pages:"), pages, Label("Page size:"), size, landscape], pages);
            if (dialog.ShowDialog() != true) return null;
            if (!int.TryParse(pages.Text, NumberStyles.None, CultureInfo.CurrentCulture, out var count) || count is < 1 or > 1000)
            {
                ShowError("Enter a number of pages between 1 and 1000.");
                continue;
            }
            var chosen = Sizes[Math.Max(0, size.SelectedIndex)].Size;
            return new NewDocumentOptions(count, landscape.IsChecked == true ? PageSizes.Landscape(chosen) : chosen);
        }
    }

    public SplitOptions? AskSplit(int pageCount)
    {
        var every = new RadioButton { Content = "Every N pages:", IsChecked = true, GroupName = "split" };
        var n = new TextBox { Text = "1", Width = 80, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(20, 2, 0, 8) };
        var byRanges = new RadioButton { Content = "One file per range (for example 1-3, 4-6, 7-):", GroupName = "split" };
        var ranges = new TextBox { Text = pageCount > 1 ? $"1-{pageCount / 2}, {pageCount / 2 + 1}-" : "1", Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(20, 2, 0, 0) };
        n.GotFocus += (_, _) => every.IsChecked = true;
        ranges.GotFocus += (_, _) => byRanges.IsChecked = true;

        while (true)
        {
            var dialog = Build("Split PDF", [Label($"The document has {pageCount} page(s). Each part is saved as a new file."), every, n, byRanges, ranges], n);
            if (dialog.ShowDialog() != true) return null;
            if (every.IsChecked == true)
            {
                if (int.TryParse(n.Text, NumberStyles.None, CultureInfo.CurrentCulture, out var size) && size >= 1)
                    return new SplitOptions(size, null);
                ShowError("Enter how many pages each part should have (1 or more).");
                continue;
            }
            try
            {
                PageRanges.ParseGroups(ranges.Text, pageCount);
                return new SplitOptions(null, ranges.Text);
            }
            catch (FormatException ex)
            {
                ShowError(ex.Message);
            }
        }
    }

    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 6, 0, 4), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };

    private static Window Build(string title, IEnumerable<UIElement> content, UIElement focus)
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        foreach (var element in content)
        {
            // Reused controls (dialogs shown again after a validation error) must leave their old parent.
            if (element is FrameworkElement { Parent: Panel parent }) parent.Children.Remove(element);
            panel.Children.Add(element);
        }

        var ok = new Button { Content = "OK", IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Width = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = title,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = Owner(),
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => focus.Focus();
        return window;
    }

    private static Window? Owner() => Application.Current?.MainWindow is { IsLoaded: true } main ? main : null;
}
