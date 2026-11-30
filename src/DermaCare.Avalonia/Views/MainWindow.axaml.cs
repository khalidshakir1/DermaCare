using Avalonia.Controls;
using DermaCare.Avalonia.ViewModels;

namespace DermaCare.Avalonia.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }
}
