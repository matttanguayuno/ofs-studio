using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class BlueprintView : UserControl
{
    public BlueprintView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_watched is not null) _watched.PropertyChanged -= OnViewModelChanged;
            _watched = ViewModel;
            if (_watched is not null) _watched.PropertyChanged += OnViewModelChanged;
            Bindings.Update();
            UpdateSheet();
        };
    }

    public BlueprintViewModel? ViewModel => DataContext as BlueprintViewModel;

    private BlueprintViewModel? _watched;

    // Below this width the diagram takes the whole width, and the inspector opens as a sheet over its bottom part
    // when a stage is picked.
    private const double CompactWidth = 720;
    private bool? _compact;

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < CompactWidth;
        if (compact) InspectorHost.Height = Math.Max(260, Math.Round(e.NewSize.Height * 0.55));
        if (compact == _compact) return;
        _compact = compact;

        ScopeSummary.Visibility = Legend.Visibility = HintHost.Visibility = Shown(!compact);
        Toolbar.Padding = compact ? new Thickness(10, 6, 8, 6) : new Thickness(16, 8, 12, 8);
        Toolbar.ColumnSpacing = compact ? 8 : 16;
        Grid.SetColumn(InspectorHost, compact ? 0 : 1);
        InspectorHost.Width = compact ? double.NaN : 360;
        InspectorHost.VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        if (!compact) InspectorHost.Height = double.NaN;
        SheetHeader.Visibility = Shown(compact);
        if (Inspector.Content is Grid panel) panel.BorderThickness = new Thickness(compact ? 0 : 1, 0, 0, 0);
        UpdateSheet();
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BlueprintViewModel.SelectedId)) UpdateSheet();
    }

    private void UpdateSheet() =>
        InspectorHost.Visibility = Shown(_compact != true || ViewModel?.SelectedId is not null);

    private void OnCloseSheet(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) vm.SelectedId = null;
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => Canvas.ZoomIn();

    private void OnZoomOut(object sender, RoutedEventArgs e) => Canvas.ZoomOut();

    private void OnFit(object sender, RoutedEventArgs e) => Canvas.FitToView();
}
