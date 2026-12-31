using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using OfsStudio.ViewModels;
using Windows.System;

namespace OfsStudio;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        ViewModel = new MainViewModel();
        InitializeComponent();
        ViewModel.ConfirmDiscardAsync = ConfirmDiscardAsync;
        ViewModel.ShowGitHubDialogAsync = ShowGitHubDialogAsync;
        ViewModel.ShowProposeDialogAsync = ShowProposeDialogAsync;
        ViewModel.SwitchBranchPicker.Picked += () => BranchFlyout.Hide();
        ViewModel.ComparePicker.Picked += () => CompareFlyout.Hide();
        // On a phone, focusing the filter would bring up the keyboard over the list.
        BranchFlyout.Opened += (_, _) => { if (_compact != true) BranchList.FocusFilter(); };
        CompareFlyout.Opened += (_, _) => { if (_compact != true) CompareList.FocusFilter(); };
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsStatusError)) UpdateStatusColor();
            if (e.PropertyName == nameof(MainViewModel.HasWorkspace)) SetMenuOpen(false);
            if (e.PropertyName == nameof(MainViewModel.IsGitHub)) UpdateSaveButton();
        };
        SizeChanged += (_, e) => UpdateLayoutMode(e.NewSize.Width);
        SetUpBack();
        SetUpSearchShortcut();

        foreach (var sample in ViewModel.Samples)
        {
            var item = new MenuFlyoutItem { Text = sample.Title, Command = ViewModel.OpenSampleCommand, CommandParameter = sample.Id };
            ToolTipService.SetToolTip(item, sample.Description);
            SamplesMenu.Items.Add(item);
        }

        Loaded += (_, _) =>
        {
            ViewModel.ApplyStartupOptions();
#if __WASM__
            if (Services.BrowserHistory.TakeOpenLink() is [{ Length: > 0 } link, var factory]) _ = ViewModel.OpenLinkAsync(link, factory is { Length: > 0 } ? factory : null);
#endif
        };
    }

    public MainViewModel ViewModel { get; }

    /// <summary>
    /// In a browser, every place visited is an entry of the browser's history, so the browser's own Back and Forward
    /// buttons (and Alt+arrows, and the mouse's side buttons) move through them. On the desktop, Alt+Left/Right and
    /// the mouse's side buttons do the same.
    /// </summary>
    private void SetUpBack()
    {
#if __WASM__
        ViewModel.Browser = new Services.BrowserHistory();
        ViewModel.StartHistory();
        Services.BrowserHistory.Listen(id => DispatcherQueue.TryEnqueue(() => ViewModel.OnBrowserMoved(id)));
#else
        foreach (var (key, command) in new[] { (VirtualKey.Left, ViewModel.GoBackCommand), (VirtualKey.Right, ViewModel.GoForwardCommand) })
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Menu };
            accelerator.Invoked += (_, e) =>
            {
                e.Handled = true;
                command.Execute(null);
            };
            KeyboardAccelerators.Add(accelerator);
        }

        AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var buttons = e.GetCurrentPoint(this).Properties;
            if (!buttons.IsXButton1Pressed && !buttons.IsXButton2Pressed) return;
            e.Handled = true;
            (buttons.IsXButton1Pressed ? ViewModel.GoBackCommand : ViewModel.GoForwardCommand).Execute(null);
        }), true);
#endif
    }

    /// <summary>
    /// Ctrl+K, from anywhere in an open factory (the editor included), puts the cursor in the left menu's
    /// <b>Search files</b> box and selects its text, so typing replaces it; in a drawer, it opens the drawer first.
    /// </summary>
    private void SetUpSearchShortcut()
    {
        var accelerator = new KeyboardAccelerator { Key = VirtualKey.K, Modifiers = VirtualKeyModifiers.Control };
        // Handled keeps the "k" out of the editor, and in a browser stops the browser's own Ctrl+K.
        accelerator.Invoked += (_, e) => e.Handled = FocusSearch();
        KeyboardAccelerators.Add(accelerator);

        // A page-wide shortcut otherwise shows a "Ctrl+K" (or "Alt+Left") tooltip wherever the pointer rests.
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    /// <summary>Puts the cursor in <b>Search files</b>; does nothing (and returns false) when no factory is shown.</summary>
    private bool FocusSearch()
    {
        if (!ViewModel.HasWorkspace) return false;
        if (_compact == true && !_menuOpen)
        {
            SetMenuOpen(true);
            Menu.UpdateLayout();
        }

        if (SearchBox.Focus(FocusState.Keyboard)) SearchBox.SelectAll();
        // The drawer may not be laid out yet the first time it opens: try again once it is.
        else DispatcherQueue.TryEnqueue(() => { if (SearchBox.Focus(FocusState.Keyboard)) SearchBox.SelectAll(); });
        return true;
    }

    // Below this width (a phone, or a narrow window) the left menu becomes a drawer behind the menu button, and the
    // top bar keeps only the logo, the factory's name and icons.
    private const double CompactWidth = 720;
    private bool? _compact;
    private bool _menuOpen;

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateLayoutMode(double width)
    {
        var compact = width < CompactWidth;
        if (compact) Menu.Width = Math.Clamp(width - 56, 240, 300);
        if (compact == _compact) return;
        _compact = compact;

        MenuButton.Visibility = Shown(compact);
        BrandText.Visibility = Shown(!compact);
        FactorySeparator.Visibility = Shown(!compact);
        GitHubHost.Visibility = Shown(!compact);
        Badges.Visibility = Shown(!compact);
        LearnLabel.Visibility = PartsLabel.Visibility = OpenLabel.Visibility = OpenChevron.Visibility = SaveLabel.Visibility = ProposeLabel.Visibility = Shown(!compact);
        SpecText.Visibility = Shown(!compact);
        TopBar.Padding = compact ? new Thickness(10, 0, 8, 0) : new Thickness(14, 0, 14, 0);
        HomeButton.Margin = compact ? new Thickness(-4, 0, 8, 0) : new Thickness(-7, 0, 14, 0);
        HomeButton.Padding = compact ? new Thickness(4) : new Thickness(6, 4, 10, 4);
        TopActions.Margin = compact ? new Thickness(8, 0, 0, 0) : new Thickness(14, 0, 0, 0);
        TopActions.Spacing = compact ? 2 : 6;
        FactoryNameColumn.Width = compact ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;

        MenuColumn.Width = new GridLength(compact ? 0 : 264);
        Grid.SetColumnSpan(Menu, compact ? 2 : 1);
        Menu.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        if (!compact) Menu.Width = double.NaN;
        SetMenuOpen(false);
    }

    private void SetMenuOpen(bool open)
    {
        var drawer = _compact == true;
        _menuOpen = open && drawer;
        Menu.Visibility = Shown(!drawer || _menuOpen);
        MenuScrim.Visibility = Shown(_menuOpen);
    }

    private void OnMenuButtonClick(object sender, RoutedEventArgs e) => SetMenuOpen(!_menuOpen);

    private void OnScrimTapped(object sender, TappedRoutedEventArgs e) => SetMenuOpen(false);

    // Picking a page, a file or a line found in a file closes the drawer; opening or closing a section keeps it.
    private void OnMenuItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ExplorerItem { Opens: false } || !_menuOpen) return;
        SetMenuOpen(false);

        // The item's tooltip can open just after the drawer closes under the finger or pointer, and would then stay
        // over the page: close it now and once its delay has passed.
        CloseToolTips();
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(1200);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => CloseToolTips();
        timer.Start();
    }

    private void CloseToolTips()
    {
        if (XamlRoot is null) return;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot))
        {
            if (popup.Child is ToolTip tip) tip.IsOpen = false;
        }
    }

    private void OnOpenMenuOpening(object sender, object e)
    {
        var github = _compact == true && ViewModel.IsGitHub;
        GitHubMenuSeparator.Visibility = SwitchBranchMenuItem.Visibility = CompareMenuItem.Visibility = Shown(github);
        if (github) SwitchBranchMenuItem.Text = $"Switch branch ({ViewModel.GitHubRefLabel})…";
    }

    private void OnSwitchBranchMenuClick(object sender, RoutedEventArgs e) => ShowUnderOpen(BranchFlyout);

    private void OnCompareMenuClick(object sender, RoutedEventArgs e) => ShowUnderOpen(CompareFlyout);

    // The menu closes first; the branch list then opens below the Open button.
    private void ShowUnderOpen(Flyout flyout) => DispatcherQueue.TryEnqueue(() =>
        flyout.ShowAt(OpenButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight }));

    private void UpdateStatusColor()
    {
        StatusText.Foreground = Services.WorkerPalette.Resource(ViewModel.IsStatusError ? "ErrorBrush" : "OnSurfaceVariantBrush");
    }

    /// <summary>
    /// The "Open from GitHub" dialog. Open runs <paramref name="next"/> and keeps the dialog up (with its progress or
    /// error) until a factory is open.
    /// </summary>
    private async Task ShowGitHubDialogAsync(GitHubOpenViewModel model, Func<GitHubOpenViewModel, Task<bool>> next)
    {
        var dialog = new ContentDialog
        {
            Title = "Open from GitHub",
            Content = new Views.GitHubOpenView(model),
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        async void Open()
        {
            if (model.IsBusy) return;
            dialog.IsPrimaryButtonEnabled = false;
            var done = await next(model);
            dialog.IsPrimaryButtonEnabled = true;
            if (done) dialog.Hide();
            else if (model.IsPickingFactory) dialog.PrimaryButtonText = "Open this factory";
        }

        dialog.PrimaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            Open();
        };
        dialog.Opened += (_, _) =>
        {
            if (!model.OpenAtOnce) return;
            model.OpenAtOnce = false;
            Open();
        };
        await dialog.ShowAsync();
    }

    /// <summary>For a factory from GitHub, Propose change is the main button and Save (a copy to a folder) steps back.</summary>
    private void UpdateSaveButton()
    {
        var github = ViewModel.IsGitHub;
        if (Application.Current.Resources.TryGetValue(github ? "OutlineButtonStyle" : "AccentButtonStyle", out var style) && style is Style s) SaveButton.Style = s;
        ToolTipService.SetToolTip(SaveButton, github ? "Save a copy to a folder (Ctrl+S)" : "Save (Ctrl+S)");
    }

    /// <summary>
    /// The "Propose change" dialog. Its button runs <paramref name="submit"/> and keeps the dialog up (with its
    /// progress or error) until the pull request is open, then shows where it is.
    /// </summary>
    private async Task ShowProposeDialogAsync(ProposeChangeViewModel model, Func<ProposeChangeViewModel, Task<bool>> submit)
    {
        var dialog = new ContentDialog
        {
            Title = "Propose your change",
            Content = new Views.ProposeChangeView(model),
            PrimaryButtonText = PrimaryText(),
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        string PrimaryText() => model.AddToPull ? $"Add to pull request #{model.FromPull}" : "Open pull request";
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProposeChangeViewModel.AddToPull) && !model.IsDone) dialog.PrimaryButtonText = PrimaryText();
        };
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            e.Cancel = true;
            if (model.IsBusy || model.IsDone) return;
            dialog.IsPrimaryButtonEnabled = false;
            var done = await submit(model);
            dialog.IsPrimaryButtonEnabled = true;
            if (!done) return;
            dialog.PrimaryButtonText = "";
            dialog.CloseButtonText = "Done";
            dialog.DefaultButton = ContentDialogButton.Close;
        };
        await dialog.ShowAsync();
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
