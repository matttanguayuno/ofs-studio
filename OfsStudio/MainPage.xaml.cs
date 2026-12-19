using Microsoft.UI.Xaml.Input;
using OfsStudio.ViewModels;
using Windows.System;
using Windows.UI.Core;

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
            if (e.PropertyName == nameof(MainViewModel.CanGoBack)) UpdateBrowserBack();
        };
        SetUpBack();

        foreach (var sample in ViewModel.Samples)
        {
            var item = new MenuFlyoutItem { Text = sample.Title, Command = ViewModel.OpenSampleCommand, CommandParameter = sample.Id };
            ToolTipService.SetToolTip(item, sample.Description);
            SamplesFlyout.Items.Add(item);
        }

        Loaded += (_, _) => ViewModel.ApplyStartupOptions();
    }

    public MainViewModel ViewModel { get; }

    /// <summary>
    /// In a browser, the browser's own Back button (and Alt+Left, and the mouse's back button) go back inside the app.
    /// On the desktop, Alt+Left and the mouse's back button do the same.
    /// </summary>
    private void SetUpBack()
    {
        if (OperatingSystem.IsBrowser())
        {
            SystemNavigationManager.GetForCurrentView().BackRequested += (_, e) =>
            {
                if (!ViewModel.CanGoBack) return;
                e.Handled = true;
                ViewModel.GoBackCommand.Execute(null);
            };
            return;
        }

        var altLeft = new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu };
        altLeft.Invoked += (_, e) =>
        {
            e.Handled = true;
            ViewModel.GoBackCommand.Execute(null);
        };
        KeyboardAccelerators.Add(altLeft);
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
            e.Handled = true;
            ViewModel.GoBackCommand.Execute(null);
        }), true);
    }

    private void UpdateBrowserBack()
    {
        if (!OperatingSystem.IsBrowser()) return;
        SystemNavigationManager.GetForCurrentView().AppViewBackButtonVisibility =
            ViewModel.CanGoBack ? AppViewBackButtonVisibility.Visible : AppViewBackButtonVisibility.Collapsed;
    }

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
