using System.ComponentModel;
using System.IO;
using System.Windows;
using LetterheadStudio.Services;
using LetterheadStudio.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace LetterheadStudio;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;
    private bool _webViewReady;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => ViewModel.CleanUpPreviews();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(TemplateStore.AppDataRoot, "WebView2"));
            await Preview.EnsureCoreWebView2Async(environment);
            _webViewReady = true;
            ShowPreview();
        }
        catch (Exception ex)
        {
            PreviewPlaceholder.Text = "The preview needs the Microsoft Edge WebView2 Runtime.\n" + ex.Message;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PreviewPath))
            ShowPreview();
    }

    private void ShowPreview()
    {
        if (!_webViewReady)
            return;

        var path = ViewModel.PreviewPath;
        PreviewPlaceholder.Visibility = path == null ? Visibility.Visible : Visibility.Collapsed;
        Preview.Visibility = path == null ? Visibility.Hidden : Visibility.Visible;
        if (path != null)
            Preview.CoreWebView2.Navigate(new Uri(path).AbsoluteUri + "#view=FitH");
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (!_webViewReady || ViewModel.PreviewPath == null)
        {
            MessageBox.Show("There is no preview to print yet.", "Print", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Opens the Windows print dialog for the PDF shown in the preview.
        Preview.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.System);
    }
}
