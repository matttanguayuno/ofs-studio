using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class GitHubOpenView : UserControl
{
    public GitHubOpenView(GitHubOpenViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Loaded += (_, _) => LinkBox.Focus(FocusState.Programmatic);
    }

    public GitHubOpenViewModel ViewModel { get; }
}
