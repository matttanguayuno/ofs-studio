using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class BlueprintView : UserControl
{
    public BlueprintView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public BlueprintViewModel? ViewModel => DataContext as BlueprintViewModel;

    private void OnZoomIn(object sender, RoutedEventArgs e) => Canvas.ZoomIn();

    private void OnZoomOut(object sender, RoutedEventArgs e) => Canvas.ZoomOut();

    private void OnFit(object sender, RoutedEventArgs e) => Canvas.FitToView();
}
