using Microsoft.UI.Xaml.Automation;
using System.Windows.Input;
using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class ChangesView : UserControl
{
    public ChangesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public ChangesViewModel? ViewModel => DataContext as ChangesViewModel;

    public static readonly DependencyProperty StopCommandProperty = DependencyProperty.Register(
        nameof(StopCommand), typeof(ICommand), typeof(ChangesView), new PropertyMetadata(null));

    /// <summary>Ends the comparison (the shell owns that).</summary>
    public ICommand? StopCommand
    {
        get => (ICommand?)GetValue(StopCommandProperty);
        set => SetValue(StopCommandProperty, value);
    }

    // Below this width the diagram (or the changed lines) take the whole width; the list of changes opens over them
    // from the List button, and closes when a change is picked.
    private const double CompactWidth = 720;
    private bool? _compact;

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < CompactWidth;
        if (compact == _compact) return;
        _compact = compact;

        ListColumn.Width = new GridLength(compact ? 0 : 320);
        Grid.SetColumn(ChangeList, compact ? 1 : 0);
        ChangeList.BorderThickness = new Thickness(0, 0, compact ? 0 : 1, 0);
        ListToggle.Visibility = Shown(compact);
        HeaderIcon.Visibility = StopLabel.Visibility = Shown(!compact);
        DiagramSummary.Visibility = DiagramLegend.Visibility = FileSummary.Visibility = HintHost.Visibility = Shown(!compact);
        Header.Padding = compact ? new Thickness(12, 8, 10, 8) : new Thickness(16, 10, 12, 10);
        Header.ColumnSpacing = compact ? 8 : 12;
        NoteText.MaxLines = compact ? 1 : 0;
        NoteText.TextWrapping = compact ? TextWrapping.NoWrap : TextWrapping.Wrap;
        DiagramToolbar.Padding = FileToolbar.Padding = compact ? new Thickness(10, 6, 8, 6) : new Thickness(16, 8, 12, 8);
        DiagramToolbar.ColumnSpacing = compact ? 8 : 16;
        DetailCard.Width = compact ? double.NaN : 340;
        DetailCard.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        DetailCard.Margin = new Thickness(compact ? 8 : 16);
        DetailCard.MaxHeight = compact ? 340 : 420;
        ShowList(false);
    }

    private bool _listShown;

    private void ShowList(bool shown)
    {
        _listShown = shown;
        ListGlyph.Glyph = shown ? "\uE711" : "\uE8FD";
        ListLabel.Text = shown ? "Hide list" : "List";
        AutomationProperties.SetName(ListToggle, shown ? "Close the list" : "List of changes");
        ChangeList.Visibility = Shown(_compact != true || shown);
    }

    private void OnListToggle(object sender, RoutedEventArgs e) => ShowList(!_listShown);

    private void OnRowClick(object sender, ItemClickEventArgs e)
    {
        if (_compact == true && e.ClickedItem is ChangeRow { IsEntry: true }) ShowList(false);
    }

    private void OnCloseDetail(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) vm.SelectedId = null;
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => Canvas.ZoomIn();

    private void OnZoomOut(object sender, RoutedEventArgs e) => Canvas.ZoomOut();

    private void OnFit(object sender, RoutedEventArgs e) => Canvas.FitToView();
}
