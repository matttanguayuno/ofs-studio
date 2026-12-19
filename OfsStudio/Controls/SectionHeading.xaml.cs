namespace OfsStudio.Controls;

/// <summary>The heading of a page section: an icon, a title, a count and a one-line hint.</summary>
public sealed partial class SectionHeading : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SectionHeading), new PropertyMetadata("", (d, _) => ((SectionHeading)d).Update()));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint), typeof(string), typeof(SectionHeading), new PropertyMetadata("", (d, _) => ((SectionHeading)d).Update()));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(SectionHeading), new PropertyMetadata("", (d, _) => ((SectionHeading)d).Update()));

    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(
        nameof(Count), typeof(int), typeof(SectionHeading), new PropertyMetadata(0, (d, _) => ((SectionHeading)d).Update()));

    public SectionHeading()
    {
        InitializeComponent();
        Update();
    }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public string Hint { get => (string)GetValue(HintProperty); set => SetValue(HintProperty, value); }

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    /// <summary>How many items the section holds; the pill is hidden at zero.</summary>
    public int Count { get => (int)GetValue(CountProperty); set => SetValue(CountProperty, value); }

    private void Update()
    {
        if (TitleText is null) return;
        TitleText.Text = Title;
        HintText.Text = Hint;
        HintText.Visibility = string.IsNullOrEmpty(Hint) ? Visibility.Collapsed : Visibility.Visible;
        Icon.Glyph = Glyph;
        IconTile.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        CountText.Text = Count.ToString();
        CountPill.Visibility = Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
