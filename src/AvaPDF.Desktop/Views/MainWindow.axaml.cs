using Avalonia.Controls;

namespace AvaPDF.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void OnAboutClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        await new AboutWindow().ShowDialog(this);

    private void OnUpdateClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as ViewModels.MainWindowViewModel)?.OpenUpdate();

    private void OnIgnoreUpdateClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as ViewModels.MainWindowViewModel)?.IgnoreUpdate();

    private void OnSaveProxyClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as ViewModels.MainWindowViewModel)?.SaveProxySettings();

    private void OnSettingsClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as ViewModels.MainWindowViewModel)?.ShowSettings();

    private void OnHelpClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        (DataContext as ViewModels.MainWindowViewModel)?.ShowHelp();

    private async void OnApplyUpdateClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainWindowViewModel viewModel)
        {
            await viewModel.ApplyUpdateAsync();
        }
    }
}
