using OfsStudio.ViewModels;

namespace OfsStudio;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        ViewModel = new MainViewModel();
        InitializeComponent();
        ViewModel.ConfirmDiscardAsync = ConfirmDiscardAsync;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsStatusError)) UpdateStatusColor();
        };

        foreach (var sample in ViewModel.Samples)
        {
            var item = new MenuFlyoutItem { Text = sample.Title, Command = ViewModel.OpenSampleCommand, CommandParameter = sample.Id };
            ToolTipService.SetToolTip(item, sample.Description);
            SamplesFlyout.Items.Add(item);
        }

        Loaded += (_, _) => ViewModel.ApplyStartupOptions();
    }

    public MainViewModel ViewModel { get; }

    private void UpdateStatusColor()
    {
        StatusText.Foreground = Services.WorkerPalette.Resource(ViewModel.IsStatusError ? "ErrorBrush" : "OnSurfaceVariantBrush");
    }

    private async Task<bool> ConfirmDiscardAsync(string message)
    {
        var dialog = new ContentDialog
        {
            Title = "Discard unsaved changes?",
            Content = message,
            PrimaryButtonText = "Discard",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
