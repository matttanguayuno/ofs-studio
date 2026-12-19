using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class OverviewView : UserControl
{
    public OverviewView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
    }

    public OverviewViewModel? ViewModel => DataContext as OverviewViewModel;

    // Runners and repositories sit side by side, and stack on narrow screens.
    private void Arrange(double width)
    {
        var stacked = width < 760;
        if (MachinesRow.RowDefinitions.Count == 0)
        {
            MachinesRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            MachinesRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        Grid.SetRow(RepositoriesSection, stacked ? 1 : 0);
        Grid.SetColumn(RepositoriesSection, stacked ? 0 : 1);
        MachinesRow.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        MachinesRow.ColumnSpacing = stacked ? 0 : 32;

        // The blueprint card puts its button under the text when there is no room beside it.
        var narrow = width < 640;
        Grid.SetRow(BlueprintButton, narrow ? 1 : 0);
        Grid.SetColumn(BlueprintButton, narrow ? 0 : 1);
        BlueprintButton.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        BlueprintButton.Margin = narrow ? new Thickness(52, 0, 0, 0) : new Thickness(0);
        BlueprintCard.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : GridLength.Auto;
        BlueprintCard.ColumnSpacing = narrow ? 0 : 20;
        PageContent.Padding = narrow ? new Thickness(20, 24, 20, 40) : new Thickness(40, 32, 40, 56);
    }
}
