using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using OfsStudio.ViewModels;

namespace OfsStudio.Views;

public sealed partial class DocumentView : UserControl
{
    private const double TopPadding = 12;

    private readonly List<TextBlock> _numbers = [];
    private DocumentViewModel? _subscribed;
    private ScrollViewer? _editorScroll;
    private TextBlock? _editorText;
    private int _lineCount = 1;
    private double _pitch = 14.4;
    private int _pendingLine;

    // Below this width the file takes the whole width, and its details and problems open over it from a button.
    private const double CompactWidth = 720;
    private bool? _compact;

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < CompactWidth;
        if (compact == _compact) return;
        _compact = compact;

        DetailsColumn.Width = new GridLength(compact ? 0 : 340);
        Grid.SetColumn(DetailsPanel, compact ? 0 : 1);
        Grid.SetRow(DetailsPanel, 0);
        DetailsPanel.Margin = compact ? new Thickness(0, Toolbar.ActualHeight, 0, 0) : new Thickness(0);
        DetailsPanel.BorderThickness = new Thickness(compact ? 0 : 1, 0, 0, 0);
        SchemaText.Visibility = Shown(!compact);
        DetailsToggle.Visibility = Shown(compact);
        Toolbar.Padding = compact ? new Thickness(12, 8, 12, 8) : new Thickness(16, 10, 16, 10);
        ShowDetails(false);
    }

    private bool _detailsShown;

    private void ShowDetails(bool shown)
    {
        _detailsShown = shown;
        DetailsGlyph.Glyph = shown ? "\uE711" : "\uE946";
        DetailsLabel.Text = shown ? "Hide details" : "Details";
        AutomationProperties.SetName(DetailsToggle, shown ? "Close the details" : "Details and problems");
        DetailsPanel.Visibility = Shown(_compact != true || shown);
        if (shown) DetailsPanel.Margin = new Thickness(0, Toolbar.ActualHeight, 0, 0);
    }

    private void OnDetailsToggle(object sender, RoutedEventArgs e) => ShowDetails(!_detailsShown);

    private async void OnBorrowedLink(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.BorrowedUrl is { } url) await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
    }

    // Another file, or a problem picked in the panel: show the file again.
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentViewModel.Path) && _compact == true) ShowDetails(false);
    }

    public DocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => SubscribeToViewModel(ViewModel);
        Loaded += (_, _) => SubscribeToViewModel(ViewModel);
        Editor.TextChanged += (_, _) =>
        {
            _lineCount = CountLines(Editor.Text ?? "");
            RenderGutter();
            if (_pendingLine > 0) DispatcherQueue.TryEnqueue(() => Reveal(_pendingLine));
        };
        Editor.LayoutUpdated += (_, _) => AttachEditorParts();
        GutterHost.SizeChanged += (_, e) =>
        {
            GutterHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            RenderGutter();
        };
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility == Visibility.Visible && _pendingLine > 0) DispatcherQueue.TryEnqueue(() => Reveal(_pendingLine));
        });
    }

    public DocumentViewModel? ViewModel => DataContext as DocumentViewModel;

    /// <summary>Wires view-model property changes after a data-context change or an explicit host connection.</summary>
    public void Connect(DocumentViewModel viewModel) => SubscribeToViewModel(viewModel);

    /// <summary>Reveals a 1-based line requested by the host's document model.</summary>
    public void RevealLine(int line) => OnRevealLine(line);

    private void SubscribeToViewModel(DocumentViewModel? viewModel)
    {
        if (_subscribed == viewModel) return;
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= OnViewModelChanged;
        }

        _subscribed = viewModel;
        if (_subscribed is null) return;
        Bindings.Update();
        _subscribed.PropertyChanged += OnViewModelChanged;
    }

    /// <summary>Finds the editor's scroll viewer and text element once its template is realized.</summary>
    private void AttachEditorParts()
    {
        if (_editorScroll is null && FindChildren<ScrollViewer>(Editor).FirstOrDefault() is { } sv)
        {
            _editorScroll = sv;
            sv.ViewChanged += (_, _) => RenderGutter();
        }

        if (_editorText is null && _editorScroll is not null && FindChildren<TextBlock>(_editorScroll).FirstOrDefault() is { } tb)
        {
            _editorText = tb;
            tb.SizeChanged += (_, _) => MeasurePitch();
            MeasurePitch();
        }

        // WebAssembly realizes the TextBox's scroll viewer after the navigation that requested a line reveal.
        // Keep trying through layout until it has a viewport, rather than selecting the line without scrolling to it.
        if (_pendingLine > 0 && _editorScroll is { ViewportHeight: > 0 })
        {
            DispatcherQueue.TryEnqueue(() => Reveal(_pendingLine));
        }
    }

    /// <summary>The gutter follows the editor's actual line pitch, which differs slightly from a TextBlock's default.</summary>
    private void MeasurePitch()
    {
        if (_editorText is not { ActualHeight: > 0 } tb) return;
        var lines = CountLines(tb.Text ?? "");
        var pitch = tb.ActualHeight / Math.Max(1, lines);
        if (pitch > 4 && Math.Abs(pitch - _pitch) > 0.001)
        {
            _pitch = pitch;
            RenderGutter();
        }
    }

    private static int CountLines(string text)
    {
        var n = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))) n++;
        }

        return n;
    }

    /// <summary>Draws only the visible line numbers, positioned from the editor's scroll offset.</summary>
    private void RenderGutter()
    {
        var offset = _editorScroll?.VerticalOffset ?? 0;
        var height = GutterHost.ActualHeight;
        var first = Math.Max(0, (int)Math.Floor((offset - TopPadding) / _pitch));
        var visible = (int)Math.Ceiling(height / _pitch) + 2;
        var used = 0;
        for (var line = first + 1; line <= _lineCount && used < visible; line++, used++)
        {
            if (used == _numbers.Count)
            {
                var tb = new TextBlock
                {
                    Width = 40,
                    TextAlignment = TextAlignment.Right,
                    FontFamily = (FontFamily)Application.Current.Resources["CodeFontFamily"],
                    FontSize = Editor.FontSize,
                    Foreground = Services.WorkerPalette.Resource("OutlineBrush"),
                    IsHitTestVisible = false,
                };
                _numbers.Add(tb);
                GutterHost.Children.Add(tb);
            }

            var number = _numbers[used];
            number.Text = line.ToString();
            number.Visibility = Visibility.Visible;
            // Center the number in the editor's line box (line boxes are taller in the browser).
            var natural = number.ActualHeight > 0 ? number.ActualHeight : _pitch;
            Canvas.SetTop(number, TopPadding + (line - 1) * _pitch + Math.Max(0, (_pitch - natural) / 2) - offset);
        }

        for (var i = used; i < _numbers.Count; i++) _numbers[i].Visibility = Visibility.Collapsed;
    }

    private void OnRevealLine(int line)
    {
        if (_compact == true) ShowDetails(false);
        _pendingLine = line;
        if (Visibility == Visibility.Visible) DispatcherQueue.TryEnqueue(() => Reveal(line));
    }

    private void Reveal(int line)
    {
        var text = Editor.Text ?? "";
        // A search result changes the view before the TextBox binding receives the newly opened file.
        // Waiting here prevents the old (or empty) document from turning the requested line into line 1.
        if (!string.Equals(text, ViewModel?.Text, StringComparison.Ordinal)) return;
        var start = 0;
        for (var current = 1; current < line && start < text.Length; current++)
        {
            var next = text.IndexOfAny(['\r', '\n'], start);
            if (next < 0) break;
            start = next + (next + 1 < text.Length && text[next] == '\r' && text[next + 1] == '\n' ? 2 : 1);
        }

        var end = text.IndexOfAny(['\r', '\n'], start);
        if (end < 0) end = text.Length;
        Editor.Focus(FocusState.Programmatic);
        Editor.Select(start, Math.Max(0, end - start));

        if (_editorScroll is not { ViewportHeight: > 0 } scroll) return;
        var target = Math.Max(0, (line - 1) * _pitch - scroll.ViewportHeight / 3);
        scroll.ChangeView(null, target, null, true);
        _pendingLine = 0;
    }

    private static IEnumerable<T> FindChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var c in FindChildren<T>(child)) yield return c;
        }
    }
}
