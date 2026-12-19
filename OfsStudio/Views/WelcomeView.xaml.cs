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
    // The four samples sit in one row when they fit, else two by two, so none is left alone on a row.
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        StartButtons.Orientation = e.NewSize.Width < 760 ? Orientation.Vertical : Orientation.Horizontal;
        StartLinks.Orientation = e.NewSize.Width < 760 ? Orientation.Vertical : Orientation.Horizontal;
        SampleGrid.MaximumRowsOrColumns = e.NewSize.Width >= 1100 ? 4 : 2;
    }
}
