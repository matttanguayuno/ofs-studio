using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class ProposeChangeView : UserControl
{
    public ProposeChangeView(ProposeChangeViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += (_, _) => (string.IsNullOrEmpty(viewModel.Token) ? (Control)TokenBox : TitleBox).Focus(FocusState.Programmatic);
    }

    public ProposeChangeViewModel ViewModel { get; }
}
