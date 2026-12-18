using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class OverviewView : UserControl
{
    public OverviewView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public OverviewViewModel? ViewModel => DataContext as OverviewViewModel;
}
