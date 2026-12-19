using System.ComponentModel;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Ofs.Core.Parts;
using OfsStudio.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace OfsStudio.Views;

/// <summary>
/// The parts library. Packs come first, as big cards that open as a factory; then every part, by kind, each opening
/// its file on GitHub; then the file that borrows the parts instead of copying them.
/// </summary>
public sealed partial class PartsView : UserControl
{
    private const double Gap = 16;

    private readonly List<(Grid Grid, List<FrameworkElement> Cards, double MinWidth)> _grids = [];
    private MainViewModel? _hooked;
    private PartsLibrary? _shown;

    public PartsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Hook();
        Scroller.SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility == Visibility.Visible) Scroller.ChangeView(null, 0, null, true);
        });
    }

    public MainViewModel? ViewModel => DataContext as MainViewModel;

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private static Style StyleOf(string key) => (Style)Application.Current.Resources[key];

    private void Hook()
    {
        if (_hooked is not null) _hooked.PropertyChanged -= OnViewModelChanged;
        _hooked = ViewModel;
        if (_hooked is not null) _hooked.PropertyChanged += OnViewModelChanged;
        Bindings.Update();
        Build();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Parts)) Build();
    }

    // ---- kinds ---------------------------------------------------------------------------------------------------

    private sealed record KindLook(string Glyph, string Accent, string Tint, string Title, string Hint);

    private static KindLook Look(PartKind kind) => kind switch
    {
        PartKind.Flow => new(Glyphs.Blueprint, "PrimaryBrush", "SelectionTintBrush", "Flows", "The steps the work goes through, from request to pull request."),
        PartKind.Worker => new(Glyphs.Worker, "WorkerBrush1", "WorkerTintBrush1", "Workers", "The AI agents that do the work. Each has its own instructions and tools."),
        PartKind.Runner => new(Glyphs.Runner, "OnSurfaceVariantBrush", "SurfaceVariantBrush", "Machines", "Where the workers run: the computer and what is installed on it."),
        PartKind.Scorer => new(Glyphs.Scorer, "GateBrush", "GateTintBrush", "Graders", "Score finished work, so you can see whether the factory is getting better."),
        PartKind.Skill => new(Glyphs.Skill, "SuccessBrush", "SuccessTintBrush", "Skills", "Step-by-step instructions any worker can follow."),
        _ => new(Glyphs.Automation, "EntryBrush", "EntryTintBrush", "Automations", "What starts the work: a schedule, a labeled issue, a message."),
    };

    private static Border Tile(string glyph, Brush accent, Brush tint, double size) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 3.6),
        Background = tint,
        VerticalAlignment = VerticalAlignment.Top,
        Child = new FontIcon { Glyph = glyph, FontSize = size * 0.45, Foreground = accent },
    };

    // ---- building ------------------------------------------------------------------------------------------------

    private void Build()
    {
        var library = ViewModel?.Parts;
        if (library == _shown && Content.Children.Count > 0) return;
        _shown = library;
        Content.Children.Clear();
        _grids.Clear();
        if (library is null) return;

        Section("PACKS", "Parts meant to be used together. Open one to see it as a factory.", 44);
        AddGrid(library.Packs.Select(PackCard), 300);

        Section("EVERY PART", "Click a part to see its file on GitHub.", 52);
        var workerIndex = 0;
        foreach (var group in library.Parts.GroupBy(p => p.Kind))
        {
            var look = Look(group.Key);
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 26, 0, 0) };
            heading.Children.Add(new FontIcon { Glyph = look.Glyph, FontSize = 16, Foreground = Res(look.Accent), VerticalAlignment = VerticalAlignment.Center });
            heading.Children.Add(new TextBlock { Text = look.Title, Style = StyleOf("HeadingTextStyle"), VerticalAlignment = VerticalAlignment.Center });
            heading.Children.Add(new TextBlock { Text = group.Count().ToString(), Foreground = Res("OutlineBrush"), Style = StyleOf("TitleMedium"), VerticalAlignment = VerticalAlignment.Center });
            Content.Children.Add(heading);
            Content.Children.Add(new TextBlock { Text = look.Hint, Style = StyleOf("HeadingHintTextStyle"), Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap });
            AddGrid(group.Select(p => PartCard(library, p, p.Kind == PartKind.Worker ? workerIndex++ : 0)), 280);
        }

        BuildBorrow(library);
        Arrange(Scroller.ActualWidth);
    }

    private void Section(string title, string hint, double top)
    {
        Content.Children.Add(new TextBlock { Text = title, Style = StyleOf("SectionTitleTextStyle"), Margin = new Thickness(0, top, 0, 0) });
        Content.Children.Add(new TextBlock { Text = hint, Foreground = Res("OnSurfaceVariantBrush"), Style = StyleOf("BodyMedium"), Margin = new Thickness(0, 6, 0, 14), TextWrapping = TextWrapping.Wrap });
    }

    private FrameworkElement PackCard(PartPack pack)
    {
        var look = Look(pack.CanOpen ? PartKind.Flow : PartKind.Automation);
        var body = new StackPanel { Spacing = 12 };

        var title = new Grid { ColumnSpacing = 14 };
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        title.Children.Add(Tile(look.Glyph, Res(look.Accent), Res(look.Tint), 44));
        var name = new TextBlock { Text = pack.Title, Style = StyleOf("TitleLarge"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(name, 1);
        title.Children.Add(name);
        body.Children.Add(title);

        if (pack.Description.Length > 0)
            body.Children.Add(new TextBlock { Text = pack.Description, Foreground = Res("OnSurfaceVariantBrush"), Style = StyleOf("BodyMedium"), TextWrapping = TextWrapping.Wrap });

        // What is inside: a chip per kind.
        var chips = new OfsStudio.Controls.WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
        foreach (var g in pack.Parts.GroupBy(p => p.Kind).OrderBy(g => g.Key))
        {
            var k = Look(g.Key);
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            chip.Children.Add(new FontIcon { Glyph = k.Glyph, FontSize = 12, Foreground = Res(k.Accent), VerticalAlignment = VerticalAlignment.Center });
            chip.Children.Add(new TextBlock { Text = PartsLibrary.Count(g.Key, g.Count()), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            chips.Children.Add(new Border { Child = chip, Padding = new Thickness(9, 4, 10, 5), CornerRadius = new CornerRadius(12), Background = Res("SurfaceVariantBrush") });
        }

        body.Children.Add(chips);

        var grid = new Grid { RowSpacing = 18 };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(body);

        FrameworkElement action;
        if (pack.CanOpen)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            label.Children.Add(new TextBlock { Text = "Open as a factory" });
            label.Children.Add(new FontIcon { Glyph = "\uE72A", FontSize = 12 });
            var open = new Button { Content = label, Style = StyleOf("AccentButtonStyle"), Command = ViewModel?.OpenPackCommand, CommandParameter = pack.Name };
            AutomationProperties.SetName(open, $"Open the {pack.Title} pack as a factory");
            ToolTipService.SetToolTip(open, "Opens a factory with every part of this pack copied in");
            action = open;
        }
        else
        {
            action = new TextBlock
            {
                Text = "No flow of its own: add it to a factory that has one.",
                Foreground = Res("OnSurfaceVariantBrush"), Style = StyleOf("BodySmall"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            };
        }

        var bottom = action;
        Grid.SetRow(bottom, 1);
        grid.Children.Add(bottom);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(20, 18, 20, 18),
            Background = Res("SurfaceBrush"),
            BorderBrush = Res("OutlineVariantBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
        };
    }

    private FrameworkElement PartCard(PartsLibrary library, LibraryPart part, int workerIndex)
    {
        var look = Look(part.Kind);
        var accent = part.Kind == PartKind.Worker ? $"WorkerBrush{workerIndex % 8}" : look.Accent;
        var tint = part.Kind == PartKind.Worker ? $"WorkerTintBrush{workerIndex % 8}" : look.Tint;

        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 14, 16, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(Tile(look.Glyph, Res(accent), Res(tint), 36));

        var text = new StackPanel { Spacing = 4 };
        var head = new Grid { ColumnSpacing = 6 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = part.Name, Style = StyleOf("TitleSmall"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var external = new FontIcon { Glyph = Glyphs.External, FontSize = 11, Foreground = Res("OutlineBrush"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(external, 1);
        head.Children.Add(external);
        text.Children.Add(head);
        if (part.Description.Length > 0)
        {
            text.Children.Add(new TextBlock
            {
                Text = part.Description, Foreground = Res("OnSurfaceVariantBrush"), Style = StyleOf("BodySmall"),
                TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.WordEllipsis,
            });
        }

        if (part.Facts.Count > 0)
            text.Children.Add(new TextBlock { Text = string.Join(" · ", part.Facts), FontSize = 12, Foreground = Res(accent == "OnSurfaceVariantBrush" ? "OutlineBrush" : accent), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var url = library.PartUrl(part);
        var button = new Button { Content = grid, Style = StyleOf("CardButtonStyle"), CornerRadius = new CornerRadius(12) };
        AutomationProperties.SetName(button, $"{Look(part.Kind).Title}: {part.Name}. {part.Description} Opens on GitHub.");
        ToolTipService.SetToolTip(button, "Open on GitHub");
        button.Click += async (_, _) => await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        return button;
    }

    /// <summary>For developers: the import file that borrows the parts, with a Copy button.</summary>
    private void BuildBorrow(PartsLibrary library)
    {
        var pack = library.Packs.FirstOrDefault(p => p.CanOpen) ?? library.Packs.FirstOrDefault();
        if (pack is null) return;
        var path = $"imports/{PartsLibrary.SuggestedAlias}.yaml";
        Section("BORROW INSTEAD OF COPYING",
            $"A factory can borrow these parts so it gets their updates. Add this file to it as {path}:", 52);

        var importText = library.ImportFile([pack.Name]);
        var box = new Grid { ColumnSpacing = 12 };
        box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        box.Children.Add(new TextBlock { Text = importText.TrimEnd('\n'), Style = StyleOf("CodeTextStyle"), IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });

        var copyLabel = new TextBlock { Text = "Copy" };
        var copyContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        copyContent.Children.Add(new FontIcon { Glyph = "\uE8C8", FontSize = 13 });
        copyContent.Children.Add(copyLabel);
        var copy = new Button { Content = copyContent, Style = StyleOf("OutlineButtonStyle"), VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(copy, $"Copy {path}");
        copy.Click += async (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(importText);
            Clipboard.SetContent(data);
            copyLabel.Text = "Copied";
            await Task.Delay(2000);
            copyLabel.Text = "Copy";
        };
        Grid.SetColumn(copy, 1);
        box.Children.Add(copy);

        Content.Children.Add(new Border
        {
            Child = box,
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(16, 14, 14, 14),
            Background = Res("CodeBackgroundBrush"),
            BorderBrush = Res("OutlineVariantBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
        });
        Content.Children.Add(new TextBlock
        {
            Text = "Warp Factories can't borrow parts from another repository yet, so a factory on Warp needs its own copy of the parts.",
            Foreground = Res("OnSurfaceVariantBrush"), Style = StyleOf("BodySmall"), TextWrapping = TextWrapping.Wrap, MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0),
        });
    }

    // ---- layout --------------------------------------------------------------------------------------------------

    /// <summary>Cards in a grid of equal columns, so the cards of a row are as tall as each other.</summary>
    private void AddGrid(IEnumerable<FrameworkElement> cards, double minWidth)
    {
        var grid = new Grid { ColumnSpacing = Gap, RowSpacing = Gap };
        var list = cards.ToList();
        foreach (var c in list) grid.Children.Add(c);
        _grids.Add((grid, list, minWidth));
        Content.Children.Add(grid);
    }

    private void Arrange(double width)
    {
        if (width <= 0) return;
        var narrow = width < 640;
        Page.Padding = narrow ? new Thickness(18, 28, 18, 56) : new Thickness(36, 40, 36, 72);
        HomeLabel.Visibility = width < 420 ? Visibility.Collapsed : Visibility.Visible;
        var inner = Math.Min(width, Page.MaxWidth) - Page.Padding.Left - Page.Padding.Right;
        foreach (var (grid, cards, minWidth) in _grids)
        {
            var columns = Math.Max(1, (int)((inner + Gap) / (minWidth + Gap)));
            if (grid.ColumnDefinitions.Count != columns || grid.RowDefinitions.Count != (cards.Count + columns - 1) / columns)
            {
                grid.ColumnDefinitions.Clear();
                grid.RowDefinitions.Clear();
                for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (var i = 0; i < (cards.Count + columns - 1) / columns; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            for (var i = 0; i < cards.Count; i++)
            {
                Grid.SetColumn(cards[i], i % columns);
                Grid.SetRow(cards[i], i / columns);
            }
        }
    }
}
