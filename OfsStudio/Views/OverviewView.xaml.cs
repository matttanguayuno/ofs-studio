using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class OverviewView : UserControl
{
    private OverviewViewModel? _hooked;

    public OverviewView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Hook();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        Map.OpenRequested += (_, path) => ViewModel?.OpenCommand.Execute(path);
    }

    public OverviewViewModel? ViewModel => DataContext as OverviewViewModel;

    private void Hook()
    {
        if (_hooked is not null) _hooked.PropertyChanged -= OnViewModelChanged;
        _hooked = ViewModel;
        if (_hooked is not null) _hooked.PropertyChanged += OnViewModelChanged;
        Bindings.Update();
        ShowMap();
        BuildAlso();
        BuildRepos();
        BuildBorrowed();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OverviewViewModel.Map)) ShowMap();
        else if (e.PropertyName == nameof(OverviewViewModel.Also)) BuildAlso();
        else if (e.PropertyName == nameof(OverviewViewModel.Repositories)) BuildRepos();
        else if (e.PropertyName == nameof(OverviewViewModel.Borrowed)) BuildBorrowed();
    }

    private void ShowMap()
    {
        if (ViewModel is { } vm) Map.Show(vm.Model, vm.Map, vm.Palette);
    }

    /// <summary>"Works on": a pill per repository, opening its web page when the code forge is known.</summary>
    private void BuildRepos()
    {
        RepoRow.Children.Clear();
        if (ViewModel is not { } vm || vm.Repositories.Count == 0)
        {
            RepoRow.Visibility = Visibility.Collapsed;
            return;
        }

        RepoRow.Visibility = Visibility.Visible;
        RepoRow.Children.Add(new TextBlock
        {
            Text = "Works on",
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariantBrush"],
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Style = (Style)Application.Current.Resources["BodyMedium"],
        });

        foreach (var repo in vm.Repositories)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new FontIcon { Glyph = Glyphs.Repo, FontSize = 14, Foreground = (Brush)Application.Current.Resources["PrimaryBrush"], VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = repo.Slug, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            if (repo.Deferred) row.Children.Add(new TextBlock { Text = "deferred", FontSize = 12, Foreground = (Brush)Application.Current.Resources["OnSurfaceVariantBrush"], VerticalAlignment = VerticalAlignment.Center });
            if (repo.Url is not null) row.Children.Add(new FontIcon { Glyph = Glyphs.External, FontSize = 11, Foreground = (Brush)Application.Current.Resources["OnSurfaceVariantBrush"], VerticalAlignment = VerticalAlignment.Center });

            var button = new Button
            {
                Style = (Style)Application.Current.Resources["MapNodeButtonStyle"],
                Content = row,
                CornerRadius = new CornerRadius(17),
                Padding = new Thickness(12, 6, 14, 7),
            };
            AutomationProperties.SetName(button, repo.Url is null ? repo.Slug : $"{repo.Slug}, opens on the web");
            ToolTipService.SetToolTip(button, repo.Url ?? "Declared in factory.yaml");
            var url = repo.Url;
            button.Click += async (_, _) =>
            {
                if (url is not null) await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
                else vm.OpenCommand.Execute("factory.yaml");
            };
            RepoRow.Children.Add(button);
        }
    }

    /// <summary>"Borrows from": a pill per shared source, with what is borrowed, or why it could not be read.</summary>
    private void BuildBorrowed()
    {
        BorrowRow.Children.Clear();
        if (ViewModel is not { } vm || vm.Borrowed.Count == 0)
        {
            BorrowRow.Visibility = Visibility.Collapsed;
            return;
        }

        BorrowRow.Visibility = Visibility.Visible;
        Brush Res(string key) => (Brush)Application.Current.Resources[key];
        BorrowRow.Children.Add(new TextBlock
        {
            Text = "Borrows from",
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("OnSurfaceVariantBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Style = (Style)Application.Current.Resources["BodyMedium"],
        });

        foreach (var link in vm.Borrowed)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (link.State == BorrowState.Loading)
            {
                row.Children.Add(new ProgressRing { Width = 14, Height = 14, IsActive = true, VerticalAlignment = VerticalAlignment.Center });
            }
            else
            {
                row.Children.Add(new FontIcon
                {
                    Glyph = link.State == BorrowState.Failed ? Glyphs.Warning : Glyphs.Import, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = link.State == BorrowState.Failed ? Res("WarningBrush") : Res("SharedBrush"),
                });
            }

            row.Children.Add(new TextBlock { Text = link.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = link.Detail, FontSize = 12, Foreground = Res("OnSurfaceVariantBrush"), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new FontIcon { Glyph = "\uE70D", FontSize = 10, Foreground = Res("OnSurfaceVariantBrush"), VerticalAlignment = VerticalAlignment.Center });

            var button = new Button
            {
                Style = (Style)Application.Current.Resources["MapNodeButtonStyle"],
                Content = row,
                CornerRadius = new CornerRadius(17),
                Padding = new Thickness(12, 6, 14, 7),
            };
            if (link.State == BorrowState.Loaded)
            {
                button.Background = Res("SharedTintBrush");
                button.BorderBrush = Res("SharedTintBrush");
            }

            AutomationProperties.SetName(button, $"Borrows from {link.Title}, {link.Detail}");
            ToolTipService.SetToolTip(button, link.Tooltip);
            button.Click += (_, _) => ShowBorrowMenu(button, vm, link);
            BorrowRow.Children.Add(button);

            if (link.State == BorrowState.Failed)
            {
                var retry = new Button
                {
                    Content = "Try again", Command = vm.ReloadSharedCommand, VerticalAlignment = VerticalAlignment.Center,
                    Style = (Style)Application.Current.Resources["LinkButtonStyle"],
                };
                BorrowRow.Children.Add(retry);
            }
        }
    }

    private static void ShowBorrowMenu(Button button, OverviewViewModel vm, BorrowLink link)
    {
        var flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var open = new MenuFlyoutItem { Text = $"Open {link.ImportPath}", Icon = new FontIcon { Glyph = Glyphs.Document } };
        open.Click += (_, _) => vm.OpenCommand.Execute(link.ImportPath);
        flyout.Items.Add(open);
        if (link.Url is { } url)
        {
            var web = new MenuFlyoutItem { Text = "See the source on GitHub", Icon = new FontIcon { Glyph = Glyphs.External } };
            web.Click += async (_, _) => await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
            flyout.Items.Add(web);
        }

        flyout.ShowAt(button);
    }

    /// <summary>"Also in this factory": the blueprint, then a pill per kind of part the map does not draw.</summary>
    private void BuildAlso()
    {
        AlsoRow.Children.Clear();
        if (ViewModel is not { } vm || vm.Also.Count == 0) return;
        AlsoRow.Children.Add(new TextBlock
        {
            Text = "Also in this factory",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
            Style = (Style)Application.Current.Resources["BodyMedium"],
        });

        foreach (var item in vm.Also)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var accent = item.IsBlueprint && vm.Model?.Blueprint is not null;
            var fg = accent ? (Brush)Application.Current.Resources["PrimaryBrush"] : (Brush)Application.Current.Resources["OnSurfaceVariantBrush"];
            row.Children.Add(new FontIcon { Glyph = item.Glyph, FontSize = 13, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = item.Label, FontSize = 13, Foreground = accent ? fg : (Brush)Application.Current.Resources["OnSurfaceBrush"], FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new FontIcon { Glyph = item.IsBlueprint ? "\uE72A" : "\uE70D", FontSize = 10, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });

            var button = new Button
            {
                Style = (Style)Application.Current.Resources["MapNodeButtonStyle"],
                Content = row,
                CornerRadius = new CornerRadius(17),
                Padding = new Thickness(14, 7, 14, 8),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            if (accent)
            {
                button.Background = (Brush)Application.Current.Resources["SelectionTintBrush"];
                button.BorderBrush = (Brush)Application.Current.Resources["SelectionTintBrush"];
            }

            AutomationProperties.SetName(button, item.Label);
            button.Click += (_, _) => OnAlsoClick(button, item);
            AlsoRow.Children.Add(button);
        }
    }

    private void OnAlsoClick(Button button, AlsoItem item)
    {
        if (ViewModel is not { } vm) return;
        if (item.IsBlueprint)
        {
            vm.OpenBlueprintCommand.Execute(null);
            return;
        }

        var flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var entry in item.Entries)
        {
            var menuItem = new MenuFlyoutItem { Text = entry.Detail is { } d ? $"{entry.Title}  ·  {d}" : entry.Title };
            var path = entry.Path;
            menuItem.Click += (_, _) => vm.OpenCommand.Execute(path);
            flyout.Items.Add(menuItem);
        }

        flyout.ShowAt(button);
    }

    // Narrow screens get tighter page margins.
    private void Arrange(double width)
    {
        var narrow = width < 640;
        PageContent.Padding = narrow ? new Thickness(16, 20, 16, 40) : new Thickness(40, 32, 40, 56);
    }
}
