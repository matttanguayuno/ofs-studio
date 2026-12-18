using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class InspectorView : UserControl
{
    public InspectorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
    }

    public StageInspectorViewModel? ViewModel => DataContext as StageInspectorViewModel;
}
