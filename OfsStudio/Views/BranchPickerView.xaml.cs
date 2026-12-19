using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class BranchPickerView : UserControl
{
    public BranchPickerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public BranchPicker? ViewModel => DataContext as BranchPicker;

    public void FocusFilter() => FilterBox.Focus(FocusState.Programmatic);
}
