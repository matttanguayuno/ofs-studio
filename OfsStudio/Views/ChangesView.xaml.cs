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

    private void OnZoomIn(object sender, RoutedEventArgs e) => Canvas.ZoomIn();

    private void OnZoomOut(object sender, RoutedEventArgs e) => Canvas.ZoomOut();

    private void OnFit(object sender, RoutedEventArgs e) => Canvas.FitToView();
}
