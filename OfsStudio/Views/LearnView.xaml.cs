using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using OfsStudio.ViewModels;

namespace OfsStudio.Views;

/// <summary>
/// "How AI factories work". The picture at the top is animated: a piece of work travels down the line, each
/// station lights up as it gets there, and the reviewer sends it back to the builder once before it is done.
/// </summary>
public sealed partial class LearnView : UserControl
{
    // Station centers on the 980-wide canvas, and the order the work visits them (5 → 4: the fix-it loop).
    private static readonly double[] Centers = [70, 210, 350, 490, 630, 770, 910];
    private static readonly int[] Route = [0, 1, 2, 3, 4, 5, 4, 5, 6];

    private const double Dwell = 0.95;
    private const double Travel = 0.5;
    private const double Rest = 1.8;
    private const double GlowOpacity = 0.28;

    private Storyboard? _story;
    private bool _paused;

    public LearnView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bindings.Update();
        Loaded += (_, _) => UpdatePlayback();
        Unloaded += (_, _) => Stop();
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility == Visibility.Visible) Scroller.ChangeView(null, 0, null, true);
            UpdatePlayback();
        });
    }

    public MainViewModel? ViewModel => DataContext as MainViewModel;

    private Ellipse[] Glows => [Glow0, Glow1, Glow2, Glow3, Glow4, Glow5, Glow6];

    private void UpdatePlayback()
    {
        if (Visibility == Visibility.Visible && IsLoaded && !_paused && !_compact && AnimationsEnabled()) Play();
        else Stop();
    }

    private void Play()
    {
        _story ??= BuildStory();
        _story.Begin();
    }

    private void Stop()
    {
        _story?.Stop();
        Token.Opacity = 0;
        foreach (var g in Glows) g.Opacity = 0;
    }

    private void OnPlayPause(object sender, RoutedEventArgs e)
    {
        _paused = !_paused;
        PlayPauseIcon.Glyph = _paused ? "\uE768" : "\uE769";
        var label = _paused ? "Play the animation" : "Pause the animation";
        AutomationProperties.SetName(PlayPause, label);
        ToolTipService.SetToolTip(PlayPause, label);
        UpdatePlayback();
    }

    private static bool AnimationsEnabled()
    {
        try
        {
            return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        }
        catch
        {
            return true;
        }
    }

    private Storyboard BuildStory()
    {
        const double step = Dwell + Travel;
        var arriveLast = (Route.Length - 1) * step;
        var total = arriveLast + Dwell + Rest;
        var story = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, Duration = new Duration(TimeSpan.FromSeconds(total)) };

        // The piece of work: sits at the bottom-right of a station's circle, then slides to the next one.
        var move = new DoubleAnimationUsingKeyFrames();
        for (var i = 0; i < Route.Length; i++)
        {
            var x = TokenX(Route[i]);
            var arrive = i * step;
            move.KeyFrames.Add(i == 0
                ? new DiscreteDoubleKeyFrame { KeyTime = At(0), Value = x }
                : new EasingDoubleKeyFrame { KeyTime = At(arrive), Value = x, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
            move.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = At(arrive + Dwell), Value = x });
        }

        Storyboard.SetTarget(move, TokenMove);
        Storyboard.SetTargetProperty(move, "X");
        story.Children.Add(move);

        story.Children.Add(Fade(Token, [(0, 0), (0.3, 1), (total - 0.5, 1), (total, 0)]));

        // Each station glows while the work is there; "Done" stays lit until the loop starts over.
        for (var station = 0; station < Centers.Length; station++)
        {
            var frames = new List<(double, double)> { (0, 0) };
            for (var i = 0; i < Route.Length; i++)
            {
                if (Route[i] != station) continue;
                var arrive = i * step;
                var leave = i == Route.Length - 1 ? total - 0.5 : arrive + Dwell + 0.25;
                frames.Add((Math.Max(arrive - 0.1, frames[^1].Item1 + 0.01), 0));
                frames.Add((arrive + 0.2, GlowOpacity));
                frames.Add((leave - 0.25, GlowOpacity));
                frames.Add((leave, 0));
            }

            story.Children.Add(Fade(Glows[station], frames));
        }

        return story;
    }

    private static double TokenX(int station) => Centers[station] + 6;

    private static DoubleAnimationUsingKeyFrames Fade(DependencyObject target, IEnumerable<(double Time, double Value)> frames)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        foreach (var (time, value) in frames) anim.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = At(time), Value = value });
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, "Opacity");
        return anim;
    }

    // Below NarrowWidth the pictures go above their text instead of beside it. Below CompactWidth the line at
    // the top would shrink past reading size, so it is shown top to bottom instead, without the animation.
    private const double NarrowWidth = 860;
    private const double CompactWidth = 620;
    private bool? _narrow;
    private bool _compact;

    private void OnScrollerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < CompactWidth;
        if (compact != _compact)
        {
            _compact = compact;
            HeroWide.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            HeroCompact.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            UpdatePlayback();
        }

        var narrow = e.NewSize.Width < NarrowWidth;
        if (narrow == _narrow) return;
        _narrow = narrow;

        Sections.Padding = narrow ? new Thickness(20, 28, 20, 56) : new Thickness(36, 40, 36, 72);
        var partRow = (Style)Resources["PartRowStyle"];
        foreach (var child in Sections.Children)
        {
            if (child is Grid { Style: var style } row && style == partRow) Stack(row, narrow, 40, 18);
        }

        Stack(FilesCard, narrow, 40, 24);
    }

    /// <summary>Puts a two-column grid's second element under its first, or back beside it.</summary>
    private static void Stack(Grid grid, bool narrow, double columnGap, double rowGap)
    {
        if (grid.Tag is not GridLength[] wide)
        {
            grid.Tag = wide = [grid.ColumnDefinitions[0].Width, grid.ColumnDefinitions[1].Width];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        grid.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : wide[0];
        grid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : wide[1];
        grid.ColumnSpacing = narrow ? 0 : columnGap;
        grid.RowSpacing = narrow ? rowGap : 0;

        var second = (FrameworkElement)grid.Children[1];
        Grid.SetColumn(second, narrow ? 0 : 1);
        Grid.SetRow(second, narrow ? 1 : 0);
    }

    private static KeyTime At(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));
}
