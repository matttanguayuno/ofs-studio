using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Run = Microsoft.UI.Xaml.Documents.Run;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Ofs.Core.Graph;
using Ofs.Core.Model;
using Ofs.Core.Yaml;
using OfsStudio.Services;
using OfsStudio.ViewModels;
using Windows.Foundation;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace OfsStudio.Controls;

/// <summary>
/// The Overview's map of a factory: what starts the work, which worker does it and where each worker runs, left to
/// right with wires between them, and below that what checks the work. On a narrow screen the same parts stack in one
/// column, and each says in words what it connects to.
/// </summary>
public sealed partial class FactoryMapView : UserControl
{
    /// <summary>Below this width the three columns do not fit, so the map becomes a list.</summary>
    public const double CompactWidth = 760;

    private const double Pad = 24;
    private const double HeaderTop = 20;
    private const double NodesTop = 58;
    private const double SlotGap = 20;
    private const double PillGap = 10;
    private const double RunnerGap = 14;
    private const double CheckGap = 24;
    private const double DotSpacing = 24;

    private readonly Border _card;
    private readonly Canvas _canvas = new();
    private readonly Dictionary<string, List<(Shape Shape, Brush Brush, double Thickness)>> _wires = new(StringComparer.Ordinal);
    private FactoryModel? _model;
    private FactoryMap? _map;
    private WorkerPalette? _palette;
    private double _drawnWidth = -1;
    private bool? _drawnCompact;

    public FactoryMapView()
    {
        _card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) };
        Content = _card;
        SizeChanged += (_, e) => Draw(e.NewSize.Width, force: false);
        ActualThemeChanged += (_, _) => Draw(ActualWidth, force: true);
    }

    /// <summary>Raised with a file's path when one of the map's parts is clicked.</summary>
    public event EventHandler<string>? OpenRequested;

    public void Show(FactoryModel? model, FactoryMap? map, WorkerPalette palette)
    {
        _model = model;
        _map = map;
        _palette = palette;
        Draw(ActualWidth, force: true);
    }

    private void Draw(double width, bool force)
    {
        if (width <= 0) return;
        var compact = width < CompactWidth;
        if (!force && compact == _drawnCompact && (compact || Math.Abs(width - _drawnWidth) < 1)) return;
        _drawnWidth = width;
        _drawnCompact = compact;
        _wires.Clear();
        _canvas.Children.Clear();
        _card.BorderBrush = Res("OutlineVariantBrush");
        _card.Background = Res(compact ? "SurfaceBrush" : "CanvasBackgroundBrush");
        if (_map is null || _model is null)
        {
            _card.Child = null;
            return;
        }

        if (_map.Workers.Count == 0)
        {
            _card.Child = new TextBlock
            {
                Margin = new Thickness(24),
                Text = "No workers yet. Add one under workers/ and it will show here with what starts its work and where it runs.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("OnSurfaceVariantBrush"),
            };
            return;
        }

        if (compact) DrawCompact();
        else DrawWide(width);
    }

    // ---- Wide: three columns with wires -------------------------------------------------------------------------

    private void DrawWide(double width)
    {
        var map = _map!;
        _card.Child = _canvas;
        var canvasWidth = width - 2;
        var inner = canvasWidth - 2 * Pad;
        double wa = Math.Clamp(inner * 0.22, 190, 250), ww = Math.Clamp(inner * 0.28, 240, 310), wr = Math.Clamp(inner * 0.2, 170, 236);
        var gutter = Math.Max(44, (inner - wa - ww - wr) / 2);
        double xa = Pad, xw = xa + wa + gutter, xr = xw + ww + gutter;

        var rects = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var nodes = new List<(string Key, FrameworkElement View)>();

        double Measure(FrameworkElement view, double w)
        {
            view.Width = w;
            _canvas.Children.Add(view);
            view.Measure(new Size(w, double.PositiveInfinity));
            return Math.Ceiling(view.DesiredSize.Height);
        }

        void Place(string key, FrameworkElement view, double x, double y, double w, double h)
        {
            Canvas.SetLeft(view, x);
            Canvas.SetTop(view, y);
            rects[key] = new Rect(x, y, w, h);
            nodes.Add((key, view));
        }

        // Headers.
        var runnerCount = map.Runners.Count(r => r.Kind != MapPartKind.RuntimeDefault);
        AddHeader("Starts the work", map.Automations.Count == 0 ? "nothing automatic" : Plural(map.Automations.Count, "automation"), xa, HeaderTop);
        AddHeader("Does the work", Plural(map.Workers.Count, "worker") + " · click one to open it", xw, HeaderTop);
        AddHeader("Runs on", runnerCount == 0 ? "the runtime's default" : Plural(runnerCount, "runner"), xr, HeaderTop);

        // Automations, grouped by the worker they hand work to.
        var groups = new Dictionary<string, List<(string Key, FrameworkElement View, double H)>>(StringComparer.Ordinal);
        var loose = new List<(string Key, FrameworkElement View, double H)>();
        for (var i = 0; i < map.Automations.Count; i++)
        {
            var a = map.Automations[i];
            var view = AutomationNode(a, compact: false);
            var item = ($"a:{i}", (FrameworkElement)view, Measure(view, wa));
            if (a.Worker is { } w && map.FindWorker(w) is not null)
            {
                if (!groups.TryGetValue(w, out var list)) groups[w] = list = [];
                list.Add(item);
            }
            else
            {
                loose.Add(item);
            }
        }

        if (map.Automations.Count == 0 && map.EntryWorker is { } entry)
        {
            var view = ByHandNode(entry, compact: false);
            groups[entry] = [("a:hand", view, Measure(view, wa))];
        }

        // Workers down the middle, each level with the automations that start it.
        double y = NodesTop, workersBottom = NodesTop;
        foreach (var w in map.Workers)
        {
            var view = WorkerNode(w, compact: false);
            var h = Measure(view, ww);
            var group = groups.GetValueOrDefault(w.Name) ?? [];
            var gh = group.Sum(g => g.H) + Math.Max(0, group.Count - 1) * PillGap;
            var slot = Math.Max(h, gh);
            Place($"w:{w.Name}", view, xw, y + (slot - h) / 2, ww, h);
            workersBottom = y + (slot + h) / 2;
            var gy = y + (slot - gh) / 2;
            foreach (var g in group)
            {
                Place(g.Key, g.View, xa, gy, wa, g.H);
                gy += g.H + PillGap;
            }

            y += slot + SlotGap;
        }

        var leftBottom = y - SlotGap;
        foreach (var g in loose)
        {
            leftBottom += PillGap;
            Place(g.Key, g.View, xa, leftBottom, wa, g.H);
            leftBottom += g.H;
        }

        // Runners level with the workers that use them; unused ones at the bottom.
        var runnerItems = map.Runners.Select(r =>
        {
            var view = RunnerNode(r, compact: false);
            return (Runner: r, View: (FrameworkElement)view, H: Measure(view, wr));
        }).ToList();
        double ry = NodesTop;
        foreach (var item in runnerItems.Where(r => r.Runner.Workers.Count > 0)
                     .Select(r => (Item: r, Want: r.Runner.Workers.Select(n => Center(rects[$"w:{n}"]).Y).Average()))
                     .OrderBy(r => r.Want))
        {
            var top = Math.Max(item.Want - item.Item.H / 2, ry);
            Place($"r:{item.Item.Runner.Name}", item.Item.View, xr, top, wr, item.Item.H);
            ry = top + item.Item.H + RunnerGap;
        }

        foreach (var item in runnerItems.Where(r => r.Runner.Workers.Count == 0))
        {
            Place($"r:{item.Runner.Name}", item.View, xr, ry, wr, item.H);
            ry += item.H + RunnerGap;
        }

        var contentBottom = Math.Max(Math.Max(workersBottom, leftBottom), ry - RunnerGap);
        var wires = new List<UIElement>();

        // Wires: automation → worker (dotted), worker → runner (solid).
        var entryBrush = Res("EntryBrush");
        var edgeBrush = Res("EdgeBrush");
        foreach (var (worker, group) in groups)
        {
            if (!rects.TryGetValue($"w:{worker}", out var to)) continue;
            for (var i = 0; i < group.Count; i++)
            {
                var from = rects[group[i].Key];
                var a = new Point(from.Right, Center(from).Y);
                var b = new Point(to.Left - 1, Center(to).Y + (i - (group.Count - 1) / 2.0) * 10);
                AddWire(wires, Horizontal(a, b), b, new Point(1, 0), entryBrush, [1, 3], group[i].Key, $"w:{worker}");
            }
        }

        foreach (var r in map.Runners)
        {
            if (!rects.TryGetValue($"r:{r.Name}", out var to)) continue;
            for (var i = 0; i < r.Workers.Count; i++)
            {
                var from = rects[$"w:{r.Workers[i]}"];
                var a = new Point(from.Right, Center(from).Y);
                var b = new Point(to.Left - 1, Center(to).Y + (i - (r.Workers.Count - 1) / 2.0) * 8);
                AddWire(wires, Horizontal(a, b), b, new Point(1, 0), edgeBrush, null, $"w:{r.Workers[i]}", $"r:{r.Name}");
            }
        }

        // What checks the work, in a lane under the map.
        var height = contentBottom + Pad;
        if (map.Checks.Count > 0)
        {
            var laneTop = contentBottom + 30;
            _canvas.Children.Add(new Line
            {
                X1 = 0, Y1 = laneTop, X2 = canvasWidth, Y2 = laneTop,
                Stroke = Res("OutlineVariantBrush"), StrokeThickness = 1, StrokeDashArray = [4, 4],
            });
            var scorers = map.Checks.Count(c => !c.IsBenchmark);
            var benches = map.Checks.Count - scorers;
            var headerRight = AddHeader("Checks the work", string.Join(" · ", new[] { scorers > 0 ? Plural(scorers, "scorer") : null, benches > 0 ? Plural(benches, "benchmark") : null }.OfType<string>()), xa, laneTop + 16);

            var perRow = Math.Clamp((int)((inner + CheckGap) / (260 + CheckGap)), 1, 3);
            var cw = Math.Min(320, (inner - (perRow - 1) * CheckGap) / perRow);
            var ordered = map.Checks.Select((c, i) => (Check: c, Key: $"c:{i}")).OrderBy(c => c.Check.IsWholeTask ? 0 : 1).ToList();
            double firstRowTop = laneTop + 52, rowTop = firstRowTop, rowH = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (i > 0 && i % perRow == 0)
                {
                    rowTop += rowH + CheckGap;
                    rowH = 0;
                }

                var view = CheckNode(ordered[i].Check, compact: false);
                var h = Measure(view, cw);
                Place(ordered[i].Key, view, Pad + (i % perRow) * (cw + CheckGap), rowTop, cw, h);
                rowH = Math.Max(rowH, h);
            }

            // Cards in a row share its height.
            foreach (var (_, key) in ordered)
            {
                var r = rects[key];
                var view = nodes.First(n => n.Key == key).View;
                var rowMax = ordered.Select(o => rects[o.Key]).Where(o => Math.Abs(o.Y - r.Y) < 0.5).Max(o => o.Height);
                view.Height = rowMax;
                rects[key] = new Rect(r.X, r.Y, r.Width, rowMax);
            }

            height = rowTop + rowH + Pad;

            // Check → worker: straight up when the worker is the lowest card, else around its right side.
            // A card in the first row sends its wire from its top, clear of the lane's header; a card in a later
            // row sends it from its left edge and up the gap between the columns, so it never runs behind a card.
            var gold = Res("GateBrush");
            var lowest = map.Workers.Select(w => rects[$"w:{w.Name}"]).Max(r => r.Bottom);
            var turn = laneTop - 12;
            var incoming = new Dictionary<string, int>(StringComparer.Ordinal);
            // One trunk per worker in the gutter on its right, so checks of the same worker share a line.
            var trunks = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (check, key) in ordered)
            {
                var from = rects[key];
                var firstRow = from.Top <= firstRowTop + 0.5;
                for (var t = 0; t < check.Workers.Count; t++)
                {
                    var target = check.Workers[t];
                    if (!rects.TryGetValue($"w:{target}", out var to)) continue;

                    var fig = new PathFigure { IsClosed = false, IsFilled = false };
                    Point at;
                    if (firstRow)
                    {
                        var x = from.Left + from.Width * (t + 1) / (check.Workers.Count + 1);
                        if (x < headerRight + 14) x = Math.Min(headerRight + 14 + 10 * t, from.Right - 16);
                        fig.StartPoint = at = new Point(x, from.Top);
                    }
                    else
                    {
                        var gapX = from.Left - CheckGap / 2;
                        var exitY = from.Top + 18 + 10 * t;
                        fig.StartPoint = new Point(from.Left, exitY);
                        fig.Segments.Add(new LineSegment { Point = new Point(gapX + 6, exitY) });
                        fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(gapX, exitY), Point2 = new Point(gapX, exitY - 6) });
                        at = new Point(gapX, turn);
                        fig.Segments.Add(new LineSegment { Point = at });
                    }

                    Point tip;
                    Point direction;
                    if (to.Bottom >= lowest - 0.5)
                    {
                        var n = incoming.GetValueOrDefault(target);
                        incoming[target] = n + 1;
                        tip = new Point(to.Left + to.Width * (0.4 + 0.2 * n), to.Bottom + 1);
                        direction = new Point(0, -1);
                        fig.Segments.Add(new BezierSegment { Point1 = new Point(at.X, at.Y - 44), Point2 = new Point(tip.X, tip.Y + 44), Point3 = tip });
                    }
                    else
                    {
                        if (!trunks.TryGetValue(target, out var gx)) trunks[target] = gx = to.Right + 18 + 8 * trunks.Count;
                        tip = new Point(to.Right + 1, to.Bottom - 16);
                        direction = new Point(-1, 0);
                        if (firstRow && Math.Abs(gx - at.X) < 28)
                        {
                            fig.Segments.Add(new LineSegment { Point = new Point(gx, tip.Y + 12) });
                        }
                        else
                        {
                            var dir = Math.Sign(gx - at.X);
                            if (dir == 0) dir = 1;
                            fig.Segments.Add(new LineSegment { Point = new Point(at.X, turn) });
                            fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(at.X, turn - 12), Point2 = new Point(at.X + 12 * dir, turn - 12) });
                            fig.Segments.Add(new LineSegment { Point = new Point(gx - 12 * dir, turn - 12) });
                            fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(gx, turn - 12), Point2 = new Point(gx, turn - 24) });
                            fig.Segments.Add(new LineSegment { Point = new Point(gx, tip.Y + 12) });
                        }

                        fig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(gx, tip.Y), Point2 = tip });
                    }

                    var path = new PathGeometry();
                    path.Figures.Add(fig);
                    AddWire(wires, path, tip, direction, gold, [5, 4], key, $"w:{target}");
                }
            }
        }

        _canvas.Width = canvasWidth;
        _canvas.Height = Math.Ceiling(height);

        // Dots and wires go under the cards.
        var index = 0;
        _canvas.Children.Insert(index++, Dots(canvasWidth, height));
        foreach (var wire in wires) _canvas.Children.Insert(index++, wire);

        foreach (var (key, view) in nodes)
        {
            view.PointerEntered += (_, _) => Highlight(key, true);
            view.PointerExited += (_, _) => Highlight(key, false);
        }
    }

    /// <summary>Adds a lane's header and returns where its text ends.</summary>
    private double AddHeader(string title, string detail, double x, double y)
    {
        var text = new TextBlock { FontSize = 11.5 };
        text.Inlines.Add(new Run { Text = title.ToUpperInvariant(), FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Res("OnSurfaceVariantBrush") });
        text.Inlines.Add(new Run { Text = "   " + detail, FontSize = 12, Foreground = Res("OutlineBrush") });
        Canvas.SetLeft(text, x);
        Canvas.SetTop(text, y);
        _canvas.Children.Add(text);
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return x + text.DesiredSize.Width;
    }

    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static PathGeometry Horizontal(Point a, Point b)
    {
        var dx = Math.Max(40, (b.X - a.X) / 2);
        return Figure(a, new BezierSegment { Point1 = new Point(a.X + dx, a.Y), Point2 = new Point(b.X - dx, b.Y), Point3 = b });
    }

    private static PathGeometry Figure(Point start, Microsoft.UI.Xaml.Media.PathSegment segment)
    {
        var fig = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        fig.Segments.Add(segment);
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        return geo;
    }

    private void AddWire(List<UIElement> into, PathGeometry geometry, Point tip, Point direction, Brush brush, double[]? dash, params string[] keys)
    {
        var line = new XamlPath { Data = geometry, Stroke = brush, StrokeThickness = 1.6, IsHitTestVisible = false };
        if (dash is not null)
        {
            var dc = new DoubleCollection();
            foreach (var d in dash) dc.Add(d);
            line.StrokeDashArray = dc;
            line.StrokeDashCap = PenLineCap.Round;
        }

        const double size = 8;
        var (ux, uy) = (direction.X, direction.Y);
        double bx = tip.X - ux * size, by = tip.Y - uy * size;
        var arrow = new Polygon
        {
            Points =
            [
                tip,
                new Point(bx - uy * size * 0.55, by + ux * size * 0.55),
                new Point(bx + uy * size * 0.55, by - ux * size * 0.55),
            ],
            Fill = brush,
            IsHitTestVisible = false,
        };
        into.Add(line);
        into.Add(arrow);
        foreach (var key in keys)
        {
            if (!_wires.TryGetValue(key, out var list)) _wires[key] = list = [];
            list.Add((line, brush, 1.6));
            list.Add((arrow, brush, 0));
        }
    }

    private void Highlight(string key, bool on)
    {
        if (!_wires.TryGetValue(key, out var list)) return;
        var strong = Res("EdgeHighlightBrush");
        foreach (var (shape, brush, thickness) in list)
        {
            if (shape is Polygon p) p.Fill = on ? strong : brush;
            else
            {
                shape.Stroke = on ? strong : brush;
                shape.StrokeThickness = on ? 2.4 : thickness;
            }
        }
    }

    private static XamlPath Dots(double width, double height)
    {
        var group = new GeometryGroup();
        for (var y = DotSpacing; y < height; y += DotSpacing)
        {
            for (var x = DotSpacing; x < width; x += DotSpacing)
            {
                group.Children.Add(new RectangleGeometry { Rect = new Rect(x - 1, y - 1, 2, 2) });
            }
        }

        return new XamlPath { Data = group, Fill = Res("CanvasDotBrush"), IsHitTestVisible = false };
    }

    // ---- Compact: one column, relationships in words ------------------------------------------------------------

    private void DrawCompact()
    {
        var map = _map!;
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(14, 16, 14, 18) };
        _card.Child = stack;

        void Section(string title, string detail, bool first = false)
        {
            if (!first)
            {
                stack.Children.Add(new FontIcon
                {
                    Glyph = "\uE74B", FontSize = 14, Foreground = Res("OutlineBrush"),
                    HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 2, 0, 2),
                });
            }

            var text = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, first ? 0 : 2, 0, 2) };
            text.Inlines.Add(new Run { Text = title.ToUpperInvariant(), FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Res("OnSurfaceVariantBrush") });
            text.Inlines.Add(new Run { Text = "   " + detail, FontSize = 12, Foreground = Res("OutlineBrush") });
            stack.Children.Add(text);
        }

        Section("Starts the work", map.Automations.Count == 0 ? "nothing automatic" : Plural(map.Automations.Count, "automation"), first: true);
        if (map.Automations.Count == 0 && map.EntryWorker is { } entry) stack.Children.Add(ByHandNode(entry, compact: true));
        var rank = map.Workers.Select((w, i) => (w.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        foreach (var a in map.Automations.OrderBy(a => a.Worker is { } w && rank.TryGetValue(w, out var i) ? i : int.MaxValue))
        {
            stack.Children.Add(AutomationNode(a, compact: true));
        }

        Section("Does the work", Plural(map.Workers.Count, "worker"));
        foreach (var w in map.Workers) stack.Children.Add(WorkerNode(w, compact: true));

        var runnerCount = map.Runners.Count(r => r.Kind != MapPartKind.RuntimeDefault);
        Section("Runs on", runnerCount == 0 ? "the runtime's default" : Plural(runnerCount, "runner"));
        foreach (var r in map.Runners) stack.Children.Add(RunnerNode(r, compact: true));

        if (map.Checks.Count > 0)
        {
            var scorers = map.Checks.Count(c => !c.IsBenchmark);
            var benches = map.Checks.Count - scorers;
            var rule = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 4), Background = Res("OutlineVariantBrush") };
            stack.Children.Add(rule);
            var text = new TextBlock { FontSize = 11.5, Margin = new Thickness(2, 0, 0, 2) };
            text.Inlines.Add(new Run { Text = "CHECKS THE WORK", FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Res("OnSurfaceVariantBrush") });
            text.Inlines.Add(new Run { Text = "   " + string.Join(" · ", new[] { scorers > 0 ? Plural(scorers, "scorer") : null, benches > 0 ? Plural(benches, "benchmark") : null }.OfType<string>()), FontSize = 12, Foreground = Res("OutlineBrush") });
            stack.Children.Add(text);
            foreach (var c in map.Checks.OrderBy(c => c.IsWholeTask ? 0 : 1)) stack.Children.Add(CheckNode(c, compact: true));
        }
    }

    // ---- The parts --------------------------------------------------------------------------------------------

    private FrameworkElement AutomationNode(MapAutomation a, bool compact)
    {
        var m = a.Model;
        var detail = TriggersText(m.Triggers);
        if (a.Stage is { } stage && !a.IsStageMissing) detail += $" · at the {stage} stage";
        if (!m.Enabled) detail += " · turned off";

        var lines = new List<(string Text, Brush? Brush)> { (detail, null) };
        if (a.IsStageMissing) lines.Add(($"Stage {a.Stage} isn't in the blueprint", Res("ErrorBrush")));
        else if (a.Worker is null) lines.Add(("No worker gets this work", Res("ErrorBrush")));
        else if (compact) lines.Add(($"Hands the work to {a.Worker}", Res("OnSurfaceBrush")));

        var glyph = m.Triggers.FirstOrDefault()?.Provider switch
        {
            "schedule" => "\uE823",
            "slack" => "\uE8BD",
            "webhook" => Glyphs.Webhook,
            "github" => "\uE943",
            "linear" => "\uE9D5",
            _ => Glyphs.Automation,
        };
        var bad = a.IsStageMissing || a.Worker is null;
        var node = Pill(glyph, m.Title, lines, compact, bad ? Res("ErrorBrush") : Res("EntryBrush"), m.Path);
        if (!m.Enabled) node.Opacity = 0.55;
        return node;
    }

    private FrameworkElement ByHandNode(string worker, bool compact)
    {
        var lines = new List<(string, Brush?)> { ("No automations: someone gives the work by hand", null) };
        if (compact) lines.Add(($"Hands the work to {worker}", Res("OnSurfaceBrush")));
        var node = Pill("\uE77B", "A person", lines, compact, Res("OutlineBrush"), null);
        node.Opacity = 0.8;
        return node;
    }

    /// <summary>A rounded pill with an icon: how an automation looks.</summary>
    private FrameworkElement Pill(string glyph, string title, List<(string Text, Brush? Brush)> lines, bool compact, Brush border, string? path)
    {
        var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(6, 6, 14, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Center,
            Background = Res("EntryTintBrush"),
            Child = new FontIcon { Glyph = glyph, FontSize = 13, Foreground = Res("EntryBrush") },
        };
        grid.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        foreach (var (line, brush) in lines)
        {
            text.Children.Add(new TextBlock
            {
                Text = line, FontSize = 11.5, Foreground = brush ?? Res("OnSurfaceVariantBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap,
                MaxLines = compact ? 3 : 2,
            });
        }

        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return Node(grid, title, path, radius: compact ? 14 : 22, border: border, thickness: 1.5);
    }

    private FrameworkElement WorkerNode(MapWorker w, bool compact)
    {
        var map = _map!;
        var accent = _palette?.BrushFor(w.Name) ?? Res("OutlineBrush");
        var outer = new Grid();
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        outer.Children.Add(new Border { Background = accent, CornerRadius = new CornerRadius(9, 0, 0, 9) });

        var body = new StackPanel { Spacing = 4, Padding = new Thickness(12, 10, 12, 11) };
        Grid.SetColumn(body, 1);
        outer.Children.Add(body);

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var title = w.Kind == MapPartKind.Borrowed && w.Model is { } bm ? bm.ShortName : w.Name;
        titleRow.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var role = w.Model is { } wm ? (wm.IsForeman ? "foreman" : wm.EffectiveRole is "custom" or "inherited" ? null : wm.EffectiveRole) : null;
        if (role is not null && role != title) titleRow.Children.Add(Badge(role, Res("SurfaceVariantBrush"), Res("OnSurfaceVariantBrush")));
        if (w.Model?.BorrowedFrom is { } from) titleRow.Children.Add(Badge($"from {from}", Res("SharedTintBrush"), Res("SharedBrush")));
        body.Children.Add(titleRow);

        string? description = w.Kind switch
        {
            MapPartKind.Shared => $"A shared worker from {w.Name.Split('/')[0]}: its file is in another repository.",
            MapPartKind.Missing => "Named in this factory but not defined anywhere.",
            _ => FirstSentence(w.Model?.Description),
        };
        if (description is not null)
        {
            body.Children.Add(new TextBlock
            {
                Text = description, FontSize = 12, LineHeight = 16, TextWrapping = TextWrapping.Wrap, MaxLines = compact ? 3 : 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = w.Kind == MapPartKind.Missing ? Res("ErrorBrush") : Res("OnSurfaceVariantBrush"),
            });
        }

        var chips = new WrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6, Margin = new Thickness(0, 3, 0, 0) };
        if (w.Kind == MapPartKind.Local && w.Model?.Extends is { } based)
            chips.Children.Add(Chip(Glyphs.Import, $"based on {based}", Res("SharedTintBrush"), Res("SharedBrush")));
        if (w.Stages.Count > 0) chips.Children.Add(Chip(null, Plural(w.Stages.Count, "stage")));
        foreach (var skill in w.Model?.Skills.Take(2) ?? []) chips.Children.Add(Chip(Glyphs.Skill, skill.Name));
        if ((w.Model?.Skills.Count ?? 0) > 2) chips.Children.Add(Chip(null, $"+{w.Model!.Skills.Count - 2} skills"));
        if (w.Model?.Harness?.Str("type") is { } harness) chips.Children.Add(Chip(null, $"{harness} harness"));
        var repos = w.Model?.RequiredRepos.Count() ?? 0;
        if (repos > 0) chips.Children.Add(Chip(null, Plural(repos, "repository", "repositories")));
        if (compact && w.Kind is MapPartKind.Local or MapPartKind.Borrowed)
            chips.Children.Add(Chip(Glyphs.Runner, w.Runner is { } r ? $"on {r}" : "on the runtime's default"));
        var checks = map.ChecksFor(w.Name).ToList();
        if (checks.Count > 0)
        {
            var label = !compact ? "graded" : checks.Count == 1 ? $"graded by {checks[0].Model.Name}" : $"graded by {checks.Count} checks";
            chips.Children.Add(Chip("\uE734", label, Res("GateTintBrush"), Res("GateBrush")));
        }

        if (chips.Children.Count > 0) body.Children.Add(chips);

        var border = w.Kind switch
        {
            MapPartKind.Missing => Res("ErrorBrush"),
            MapPartKind.Shared => Res("OutlineBrush"),
            MapPartKind.Borrowed => Res("SharedBrush"),
            _ => Res("OutlineVariantBrush"),
        };
        var node = Node(outer, title, w.Model?.Path, radius: 10, border: border, thickness: 1);
        return node;
    }

    private FrameworkElement RunnerNode(MapRunner r, bool compact)
    {
        var body = new StackPanel { Spacing = 3, Padding = new Thickness(12, 10, 12, 11) };
        var isDefault = r.Kind == MapPartKind.RuntimeDefault;
        var name = new TextBlock
        {
            Text = isDefault ? "Runtime default" : r.Model is { IsBorrowed: true } brm ? brm.ShortName : r.Name,
            FontSize = isDefault ? 13.5 : 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (!isDefault && Application.Current.Resources.TryGetValue("CodeFontFamily", out var code) && code is FontFamily family) name.FontFamily = family;
        body.Children.Add(name);

        var parts = new List<string>();
        switch (r.Kind)
        {
            case MapPartKind.RuntimeDefault:
                parts.Add("No runner named: the runtime picks one");
                break;
            case MapPartKind.Missing:
                break;
            case MapPartKind.Shared:
                parts.Add($"Shared, from {r.Name.Split('/')[0]}");
                break;
            default:
                if (r.Model?.BorrowedFrom is { } from) parts.Add($"from {from}");
                if (r.Model is { } rm)
                {
                    parts.Add(OsName(rm.Os));
                    if (!string.IsNullOrEmpty(rm.Shape)) parts.Add(rm.Shape!);
                }

                if (r.IsDefault) parts.Add("the default");
                if (r.Workers.Count == 0) parts.Add("no worker uses it yet");
                break;
        }

        if (parts.Count > 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", parts), FontSize = 11.5, Foreground = Res("OnSurfaceVariantBrush"),
                TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        if (r.Kind == MapPartKind.Missing)
        {
            body.Children.Add(new TextBlock { Text = "Not defined in this factory", FontSize = 11.5, Foreground = Res("ErrorBrush") });
        }

        if (compact && r.Workers.Count > 0)
        {
            body.Children.Add(new TextBlock
            {
                Text = "Used by " + string.Join(", ", r.Workers.Select(n => n.TrimStart('@'))), FontSize = 11.5, Foreground = Res("OnSurfaceBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var border = r.Kind switch
        {
            MapPartKind.Missing => Res("ErrorBrush"),
            MapPartKind.Borrowed => Res("SharedBrush"),
            MapPartKind.Shared or MapPartKind.RuntimeDefault => Res("OutlineBrush"),
            _ => Res("OutlineVariantBrush"),
        };
        var node = Node(body, isDefault ? "Runtime default" : name.Text, r.Model?.Path, radius: 10, border: border, thickness: 1);
        if (r.Workers.Count == 0 && r.Kind is MapPartKind.Local or MapPartKind.Borrowed) node.Opacity = 0.55;
        if (isDefault) node.Opacity = 0.85;
        return node;
    }

    private FrameworkElement CheckNode(MapCheck c, bool compact)
    {
        var body = new StackPanel { Spacing = 2, Padding = new Thickness(12, 9, 12, 10) };
        body.Children.Add(new TextBlock
        {
            Text = (c.IsBenchmark ? "BENCHMARK" : "SCORER") + (c.Model.BorrowedFrom is { } from ? $" · FROM {from.ToUpperInvariant()}" : ""),
            FontSize = 10, FontWeight = FontWeights.Bold, CharacterSpacing = 60,
            Foreground = Res("GateBrush"),
        });
        body.Children.Add(new TextBlock { Text = c.Model.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        body.Children.Add(new TextBlock
        {
            Text = CheckText(c, compact), FontSize = 11.5, LineHeight = 15, Foreground = Res("OnSurfaceVariantBrush"),
            TextWrapping = TextWrapping.Wrap, MaxLines = compact ? 4 : 2, TextTrimming = TextTrimming.CharacterEllipsis,
        });

        Brush border = Res("GateBrush") is SolidColorBrush { Color: var gold }
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(0x66, gold.R, gold.G, gold.B))
            : Res("OutlineVariantBrush");
        return Node(body, c.Model.Name, c.Model.Path, radius: 10, border: border, thickness: 1, background: Res("GateTintBrush"));
    }

    private static string CheckText(MapCheck c, bool compact)
    {
        string target;
        if (c.IsWholeTask) target = c.IsBenchmark ? "Tests whole tasks" : "Grades every task as a whole";
        else if (c.Stages.Count > 0)
        {
            var stages = c.Stages.Count == 1 ? $"the {c.Stages[0]} stage" : $"the {string.Join(", ", c.Stages.Take(c.Stages.Count - 1))} and {c.Stages[^1]} stages";
            target = (c.IsBenchmark ? "Tests " : "Grades ") + stages;
            if (compact && c.Workers.Count > 0) target += $" ({string.Join(", ", c.Workers.Select(n => n.TrimStart('@')))})";
        }
        else if (c.Workers.Count > 0) target = (c.IsBenchmark ? "Tests " : "Grades ") + string.Join(", ", c.Workers.Select(n => n.TrimStart('@')));
        else target = c.IsBenchmark ? "Tests an inherited target" : "Grades an inherited target";

        switch (c.Model)
        {
            case ScorerModel s when s.Labels.Count > 0:
                return $"{target}: {string.Join(", ", s.Labels.Select(l => l.Value).OfType<string>())}";
            case BenchmarkSuiteModel b:
                var setups = b.ConfigurationNames.Count;
                return $"{target} on {Plural(b.Tasks.Count, "task")}" + (setups > 0 ? $", {Plural(setups, "setup")}" : "");
            default:
                return target;
        }
    }

    /// <summary>A clickable card that opens its file, or a plain one for a part that has no file here.</summary>
    private FrameworkElement Node(UIElement content, string name, string? path, double radius, Brush border, double thickness, Brush? background = null)
    {
        FrameworkElement node;
        if (path is not null)
        {
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["MapNodeButtonStyle"],
                Content = content,
                CornerRadius = new CornerRadius(radius),
                BorderBrush = border,
                BorderThickness = new Thickness(thickness),
            };
            if (background is not null) button.Background = background;
            button.Click += (_, _) => OpenRequested?.Invoke(this, path);
            AutomationProperties.SetName(button, $"{name}, open {path}");
            node = button;
        }
        else
        {
            node = new Border
            {
                Child = content,
                CornerRadius = new CornerRadius(radius),
                BorderBrush = border,
                BorderThickness = new Thickness(thickness),
                Background = background ?? Res("SurfaceBrush"),
            };
            AutomationProperties.SetName(node, name);
        }

        return node;
    }

    private static Border Badge(string text, Brush background, Brush foreground) => new()
    {
        Padding = new Thickness(7, 1, 7, 2),
        VerticalAlignment = VerticalAlignment.Center,
        CornerRadius = new CornerRadius(8),
        Background = background,
        Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = foreground },
    };

    private static Border Chip(string? glyph, string text, Brush? background = null, Brush? foreground = null)
    {
        var fg = foreground ?? Res("OnSurfaceVariantBrush");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        if (glyph is not null) row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 10, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = text, FontSize = 11, Foreground = fg, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return new Border { Padding = new Thickness(8, 2, 8, 3), CornerRadius = new CornerRadius(9), Background = background ?? Res("SurfaceVariantBrush"), Child = row };
    }

    // ---- Words ----------------------------------------------------------------------------------------------

    /// <summary>
    /// All of an automation's triggers in one short line. Events from the same provider share it:
    /// "GitHub · pull request merged or closed", "GitHub · issue mentioned + 3 more".
    /// </summary>
    public static string TriggersText(IReadOnlyList<TriggerModel> triggers)
    {
        if (triggers.Count == 0) return "No trigger";
        var parts = new List<string>();
        var byProvider = new Dictionary<string, List<string>>();
        foreach (var t in triggers)
        {
            if (t.IsSchedule || t.Provider == "webhook" || t.Event is null) { parts.Add(TriggerText(t)); continue; }
            var provider = ProviderName(t.Provider);
            if (!byProvider.TryGetValue(provider, out var events))
            {
                byProvider[provider] = events = [];
                parts.Add(provider); // placeholder, filled in below so the providers keep their order
            }
            var what = EventText(t);
            if (!events.Contains(what)) events.Add(what);
        }
        return string.Join("  ·  ", parts.Select(p => byProvider.TryGetValue(p, out var events) ? $"{p} · {Events(events)}" : p));

        static string Events(List<string> events)
        {
            if (events.Count == 1) return events[0];
            // "pull request merged" + "pull request closed" → "pull request merged or closed"
            var words = events.Select(e => e.Split(' ')).ToList();
            var prefix = words[0][..^1];
            if (prefix.Length > 0 && words.All(w => w.Length == prefix.Length + 1 && w.Take(prefix.Length).SequenceEqual(prefix)))
            {
                var lasts = words.Select(w => w[^1]).ToList();
                return $"{string.Join(' ', prefix)} {string.Join(", ", lasts.SkipLast(1))} or {lasts[^1]}";
            }
            return events.Count == 2 ? $"{events[0]} or {events[1]}" : $"{events[0]} + {events.Count - 1} more";
        }
    }

    /// <summary>"GitHub · issue labeled", "Slack · app mention in #eng-requests", "Schedule · Mondays 14:00 UTC".</summary>
    public static string TriggerText(TriggerModel t)
    {
        if (t.IsSchedule) return $"Schedule · {(t.Cron is { } cron ? CronText(cron) : "no time set")}";
        if (t.Provider == "webhook") return t.Filter.Str("webhook") is { } hook ? $"Webhook from {hook}" : "Webhook";
        var provider = ProviderName(t.Provider);
        return t.Event is null ? provider : $"{provider} · {EventText(t)}";
    }

    private static string ProviderName(string? provider) => provider switch
    {
        null => "Unknown",
        "github" => "GitHub",
        "gitlab" => "GitLab",
        var p => char.ToUpperInvariant(p[0]) + p[1..],
    };

    private static string EventText(TriggerModel t)
    {
        var what = t.Event?.Replace('_', ' ') ?? "";
        if (t.Provider == "slack" && t.Filter.StrList("channels") is { Count: > 0 } channels) what = $"{what} in #{channels[0]}";
        return what;
    }

    /// <summary>Common cron schedules in words ("Mondays 14:00 UTC"); anything else as written.</summary>
    public static string CronText(string cron)
    {
        var f = cron.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (f.Length != 5 || f[2] != "*" || f[3] != "*" || !int.TryParse(f[0], out var min) || !int.TryParse(f[1], out var hour)) return $"cron {cron}";
        var time = $"{hour:00}:{min:00} UTC";
        string[] days = ["Sundays", "Mondays", "Tuesdays", "Wednesdays", "Thursdays", "Fridays", "Saturdays", "Sundays"];
        return f[4] switch
        {
            "*" => $"daily {time}",
            "1-5" => $"weekdays {time}",
            var d when int.TryParse(d, out var day) && day is >= 0 and <= 7 => $"{days[day]} {time}",
            _ => $"cron {cron}",
        };
    }

    private static string OsName(string os) => os switch
    {
        "linux" => "Linux",
        "macos" => "macOS",
        "windows" => "Windows",
        "inherited" => "Inherited platform",
        _ => os,
    };

    private static string Plural(int n, string word, string? plural = null) => $"{n} {(n == 1 ? word : plural ?? word + "s")}";

    private static string? FirstSentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return text.Replace('\n', ' ').Trim();
    }

    private static Brush Res(string key) => WorkerPalette.Resource(key);
}
