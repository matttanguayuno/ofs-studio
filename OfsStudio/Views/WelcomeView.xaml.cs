using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class WelcomeView : UserControl
{
    public WelcomeView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public MainViewModel? ViewModel => DataContext as MainViewModel;

    // The three start buttons sit in a row; on a phone-sized window they stack instead of running off the edge.
    private void OnSizeChanged(object sender, SizeChangedEventArgs e) =>
        StartButtons.Orientation = e.NewSize.Width < 760 ? Orientation.Vertical : Orientation.Horizontal;
}
