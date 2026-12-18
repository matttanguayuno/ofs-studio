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
}
