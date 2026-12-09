using System.Windows;
using PdfEditor.App.ViewModels;

namespace PdfEditor.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
