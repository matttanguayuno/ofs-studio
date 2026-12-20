using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Ofs.Core.Graph;
using OfsStudio.Services;
using OfsStudio.ViewModels;
using Windows.Foundation;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace OfsStudio.Controls;

/// <summary>
/// Draws one Blueprint scope from a precomputed <see cref="GraphLayout"/>: stage cards (DataTemplates from
/// Styles/Blueprint.xaml), orthogonal edges with rounded corners, condition labels, zoom (buttons or Ctrl+wheel) and drag-to-pan.
/// </summary>
public sealed partial class BlueprintCanvas : UserControl
{
    private const double DotSpacing = 24;
    private const double LabelHeight = 24;
    private const double OffsetX = 40;
    private const double OffsetY = 24;

    private readonly ScrollViewer _scroll;
    private readonly Canvas _surface;
    private readonly Dictionary<LayoutEdge, (XamlPath Line, Polygon Arrow)> _edgeShapes = [];
    private readonly Dictionary<string, ContentControl> _nodeViews = new(StringComparer.Ordinal);
    private BlueprintGraph? _graph;
    private double _ox = OffsetX;
    private double _oy = OffsetY;
    private Size _drawnFor;
    private bool _fitPending;
    private Point? _panStart;
    private (double H, double V) _panOrigin;
    private bool _panned;

    // True while the view is still where FitToView put it (nobody panned or zoomed since), so a big change of width,
    // such as a side panel moving away or a phone turning, fits it again.
    private bool _autoFitted;
    private double _fittedWidth;

    // Where the last Ctrl+wheel zoom asked the view to go, until the ScrollViewer gets there: wheel events can come
    // faster than it moves, and each step has to start from the previous one.
    private (double H, double V, double Z)? _pendingView;
    private PointerRoutedEventArgs? _lastWheel;

    public BlueprintCanvas()
    {
        _surface = new Canvas();
        _scroll = new ScrollViewer
        {
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = 0.3f,
            MaxZoomFactor = 2f,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Enabled,
            Content = _surface,
        };
        Content = _scroll;
        _surface.PointerPressed += OnSurfacePointerPressed;
        _surface.PointerMoved += OnSurfacePointerMoved;
        _surface.PointerReleased += OnSurfacePointerReleased;
        _surface.PointerCaptureLost += (_, _) => _panStart = null;

        // Ctrl+wheel zooms around the pointer (browsers also report a trackpad pinch this way). Heard on the surface,
        // before the ScrollViewer could scroll with it, and on the control itself for the empty space around a small
        // diagram.
        _surface.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
        AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnWheel), true);
        _scroll.ViewChanged += (_, e) =>
        {
            if (!e.IsIntermediate) _pendingView = null;
        };

        // In the browser, Ctrl+wheel zooms the whole page: hand it to the diagram while the pointer is over it.
        PointerEntered += (_, _) => AllowBrowserZoom(false);
        PointerExited += (_, _) => AllowBrowserZoom(true);
        Unloaded += (_, _) => AllowBrowserZoom(true);
        SizeChanged += (_, e) =>
        {
            // Keep the dotted surface at least as large as the viewport.
            if (_graph is not null && (e.NewSize.Width > _drawnFor.Width + 1 || e.NewSize.Height > _drawnFor.Height + 1)) Redraw();
            if (_fitPending || (_autoFitted && Math.Abs(e.NewSize.Width - _fittedWidth) > 40)) FitToView();
        };
        ActualThemeChanged += (_, _) => Redraw();
        SetUpEditing();
    }

    public static readonly DependencyProperty GraphProperty = DependencyProperty.Register(
        nameof(Graph), typeof(BlueprintGraph), typeof(BlueprintCanvas), new PropertyMetadata(null, (d, e) => ((BlueprintCanvas)d).OnGraphChanged(e.OldValue as BlueprintGraph)));

    public BlueprintGraph? Graph
    {
        get => (BlueprintGraph?)GetValue(GraphProperty);
        set => SetValue(GraphProperty, value);
    }

    public static readonly DependencyProperty SelectedIdProperty = DependencyProperty.Register(
        nameof(SelectedId), typeof(string), typeof(BlueprintCanvas), new PropertyMetadata(null, (d, _) => ((BlueprintCanvas)d).OnSelectedIdChanged()));

    public string? SelectedId
    {
        get => (string?)GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(
        nameof(IsReadOnly), typeof(bool), typeof(BlueprintCanvas), new PropertyMetadata(false, (d, _) => ((BlueprintCanvas)d).Redraw()));

    /// <summary>No adding, connecting, renaming or worker menu: used for comparisons.</summary>
    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public double Zoom => _scroll.ZoomFactor;

    public void ZoomIn() => ZoomTo(_scroll.ZoomFactor * 1.2);

    public void ZoomOut() => ZoomTo(_scroll.ZoomFactor / 1.2);

    public void ResetZoom() => ZoomTo(1);

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        // The same event reaches both handlers.
        if (ReferenceEquals(e, _lastWheel)) return;
        _lastWheel = e;
        if ((e.KeyModifiers & Windows.System.VirtualKeyModifiers.Control) == 0 || _graph is null) return;
        e.Handled = true;
        var point = e.GetCurrentPoint(_scroll);
        var delta = Math.Clamp(point.Properties.MouseWheelDelta, -360, 360);
        if (delta == 0) return;

        // One notch of a mouse wheel (120) is the same step as the zoom buttons; a trackpad sends many small ones.
        var (h, v, z) = _pendingView ?? (_scroll.HorizontalOffset, _scroll.VerticalOffset, _scroll.ZoomFactor);
        var factor = Math.Clamp(z * Math.Pow(1.2, delta / 120.0), _scroll.MinZoomFactor, _scroll.MaxZoomFactor);
        if (Math.Abs(factor - z) < 0.0001) return;

        // Keep the point under the pointer where it is.
        _autoFitted = false;
        var at = point.Position;
        var nh = Math.Clamp((h + at.X) / z * factor - at.X, 0, Math.Max(0, _surface.Width * factor - _scroll.ViewportWidth));
        var nv = Math.Clamp((v + at.Y) / z * factor - at.Y, 0, Math.Max(0, _surface.Height * factor - _scroll.ViewportHeight));
        _pendingView = (nh, nv, factor);
        _scroll.ChangeView(nh, nv, (float)factor, true);
    }

    private static void AllowBrowserZoom(bool allow)
    {
#if __WASM__
        Uno.UI.Runtime.BrowserInputHelper.IsBrowserZoomEnabled = allow;
#endif
    }

    private void ZoomTo(double factor)
    {
        factor = Math.Clamp(factor, _scroll.MinZoomFactor, _scroll.MaxZoomFactor);
        _autoFitted = false;
        _pendingView = null;
        var cx = (_scroll.HorizontalOffset + _scroll.ViewportWidth / 2) / _scroll.ZoomFactor;
        var cy = (_scroll.VerticalOffset + _scroll.ViewportHeight / 2) / _scroll.ZoomFactor;
        _scroll.ChangeView(cx * factor - _scroll.ViewportWidth / 2, cy * factor - _scroll.ViewportHeight / 2, (float)factor, true);
    }

    /// <summary>Scales the graph to fit the viewport (never above 100%) and centers it horizontally.</summary>
    public void FitToView()
    {
        if (_graph is null) return;
        if (ActualWidth < 10 || ActualHeight < 10)
        {
            _fitPending = true;
            return;
        }

        _fitPending = false;
        var w = _graph.Layout.Width + OffsetX * 2;
        var h = _graph.Layout.Height + OffsetY * 2;

        // Fit the whole graph when that keeps text readable; otherwise stay near 100% and scroll. A phone may go a
        // little smaller, to show more of the diagram at once.
        var readable = ActualWidth < 600 ? 0.75 : 0.85;
        var fit = Math.Min(ActualWidth / w, ActualHeight / h);
        var factor = Math.Clamp(Math.Min(1.0, Math.Max(fit, Math.Min(1.0, ActualWidth / w))), readable, 1.0);
        if (fit >= readable) factor = Math.Min(1.0, fit);

        // Center on the entry point (the spine) rather than on the bounding box.
        var start = _graph.Layout.Nodes.FirstOrDefault(n => n.Kind == NodeKind.Start);
        var centerX = start is null ? _surface.Width / 2 : start.CenterX + _ox;
        var x = Math.Clamp(centerX * factor - ActualWidth / 2, 0, Math.Max(0, _surface.Width * factor - ActualWidth));
        var y = Math.Max(0, (_oy - OffsetY) * factor - Math.Max(0, (ActualHeight - h * factor) / 2));
        _pendingView = null;
        _scroll.ChangeView(x, y, (float)factor, true);
        _autoFitted = true;
        _fittedWidth = ActualWidth;
    }

    private void OnGraphChanged(BlueprintGraph? old)
    {
        var sameScope = old is not null && Graph is not null && ScopeKey(old) == ScopeKey(Graph);
        Redraw();
        if (!sameScope) FitToView();
    }

    private static string ScopeKey(BlueprintGraph g) =>
        string.Join("/", g.Layout.Nodes.FirstOrDefault(n => n.Stage is not null)?.Stage?.Scope.Path ?? []);

    private void Redraw()
    {
        _graph = Graph;
        _surface.Children.Clear();
        _edgeShapes.Clear();
        _nodeViews.Clear();
        _labelViews.Clear();
        _selectionTools = null;
        if (_graph is null) return;

        var layout = _graph.Layout;
        // At the smallest fit zoom the surface still covers the viewport; the graph is centered in it.
        _drawnFor = new Size(ActualWidth, ActualHeight);
        var width = Math.Max(layout.Width + OffsetX * 2, ActualWidth / 0.85);
        var height = Math.Max(layout.Height + OffsetY * 2, ActualHeight / 0.85);
        _ox = Math.Max(OffsetX, (width - layout.Width) / 2);
        _oy = Math.Max(OffsetY, (height - layout.Height) / 2);
        _surface.Width = width;
        _surface.Height = height;
        _surface.Background = WorkerPalette.Resource("CanvasBackgroundBrush");
        _scroll.Background = _surface.Background; // around the surface when zoomed far out
        _surface.Children.Add(Dots(width, height));

        var ox = _ox;
        var oy = _oy;

        var edgeBrush = WorkerPalette.Resource("EdgeBrush");
        var entryBrush = WorkerPalette.Resource("EntryBrush");
        foreach (var e in layout.Edges)
        {
            var mark = DiffOf(e);
            var plain = e.Style == EdgeStyle.Entry ? entryBrush : edgeBrush;
            var (line, arrow) = EdgeShapes(e, mark == DiffMark.None ? plain : WorkerPalette.Resource(DiffMarks.BrushKey(mark)), ox, oy);
            if (mark == DiffMark.Removed) line.StrokeDashArray = [5, 3];
            if (mark != DiffMark.None) line.StrokeThickness = 2;
            _surface.Children.Add(line);
            _surface.Children.Add(arrow);
            _edgeShapes[e] = (line, arrow);
        }

        var stageTemplate = (DataTemplate)Application.Current.Resources["StageNodeTemplate"];
        var terminalTemplate = (DataTemplate)Application.Current.Resources["TerminalNodeTemplate"];
        var entryTemplate = (DataTemplate)Application.Current.Resources["EntryNodeTemplate"];
        foreach (var n in layout.Nodes)
        {
            if (!_graph.Nodes.TryGetValue(n.Id, out var vm)) continue;
            var view = new ContentControl
            {
                Content = vm,
                ContentTemplate = vm.IsEntry ? entryTemplate : vm.IsTerminal ? terminalTemplate : stageTemplate,
                Width = n.Width,
                Height = n.Height,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                IsTabStop = false,
            };
            AutomationProperties.SetName(view, vm.IsEntry ? $"Automation {vm.Title}" : vm.IsTerminal ? vm.Title : $"Stage {vm.Title}");
            if (vm.Tooltip is { } tip) ToolTipService.SetToolTip(view, tip);
            Canvas.SetLeft(view, n.X + ox);
            Canvas.SetTop(view, n.Y + oy);
            var id = n.Id;
            view.Tapped += (_, args) =>
            {
                args.Handled = true;
                if (IsOpenButton(args.OriginalSource, view)) return;
                SetSelected(id);
                Focus(FocusState.Pointer);
                if (!IsReadOnly && vm.Stage is not null && WorkerRowAt(args.OriginalSource, view) is { } row) ShowWorkerMenu(id, row);
            };
            view.DoubleTapped += (_, args) =>
            {
                args.Handled = true;
                if (IsOpenButton(args.OriginalSource, view)) return;
                if (!IsReadOnly && WorkerRowAt(args.OriginalSource, view) is not null) return;
                if (vm.IsEntry)
                {
                    // Close the tag's tooltip first: the page is about to change under it.
                    ToolTipService.SetToolTip(view, null);
                    vm.OpenCommand?.Execute(vm.Automation!.Path);
                }
                else if (vm.IsScope) vm.OpenScopeCommand?.Execute(vm.Stage!.Name);
                else if (vm.Stage is not null && !IsReadOnly) BeginRename(id);
            };
            view.PointerPressed += (_, args) => args.Handled = true;
            view.PointerEntered += (_, _) => OnNodeHover(id, true);
            view.PointerExited += (_, _) => OnNodeHover(id, false);
            _surface.Children.Add(view);
            _nodeViews[n.Id] = view;
        }

        var labelTemplate = (DataTemplate)Application.Current.Resources["EdgeLabelTemplate"];
        foreach (var (edge, label) in _graph.Labels)
        {
            if (edge.LabelAt is not { } at) continue;
            var w = LayoutOptions.Default.LabelWidth;
            var view = new ContentControl
            {
                Content = label,
                ContentTemplate = labelTemplate,
                Width = w,
                Height = LabelHeight,
                HorizontalContentAlignment = label.IsLoop ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                IsTabStop = false,
            };
            ToolTipService.SetToolTip(view, label.Tooltip);
            Canvas.SetLeft(view, at.X + ox - w / 2);
            Canvas.SetTop(view, at.Y + oy - LabelHeight / 2);
            var from = edge.From.Id;
            var labelEdge = edge;
            view.Tapped += (_, args) =>
            {
                args.Handled = true;
                SetSelected(from == LayoutNode.StartId ? LayoutNode.StartId : from);
                Focus(FocusState.Pointer);
            };
            view.DoubleTapped += (_, args) =>
            {
                args.Handled = true;
                if (!IsReadOnly) BeginConditionEdit(labelEdge);
            };
            view.PointerPressed += (_, args) => args.Handled = true;
            _surface.Children.Add(view);
            _labelViews[edge] = view;
        }

        AddEditingAdorners();
        UpdateHighlights();
    }

    private DiffMark DiffOf(LayoutEdge e) => _graph?.EdgeDiffs.GetValueOrDefault(e) ?? DiffMark.None;

    private void SetSelected(string? id)
    {
        if (id == LayoutNode.EndId) id = null;
        SelectedId = id == LayoutNode.StartId ? LayoutNode.StartId : id;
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

        return new XamlPath { Data = group, Fill = WorkerPalette.Resource("CanvasDotBrush"), IsHitTestVisible = false };
    }

    private static (XamlPath, Polygon) EdgeShapes(LayoutEdge e, Brush brush, double ox, double oy)
    {
        var figure = new PathFigure { StartPoint = new Point(e.Start.X + ox, e.Start.Y + oy), IsFilled = false, IsClosed = false };
        foreach (var s in e.Segments)
        {
            var to = new Point(s.To.X + ox, s.To.Y + oy);
            figure.Segments.Add(s.Control is { } c
                ? new QuadraticBezierSegment { Point1 = new Point(c.X + ox, c.Y + oy), Point2 = to }
                : new LineSegment { Point = to });
        }

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        var line = new XamlPath
        {
            Data = geometry,
            Stroke = brush,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
        };
        if (e.Style == EdgeStyle.Loop) line.StrokeDashArray = [4, 3];
        if (e.Style == EdgeStyle.Entry)
        {
            // Dotted: an automation hands over the work; it is not a step of the blueprint.
            line.StrokeDashArray = [1, 2];
            line.StrokeDashCap = PenLineCap.Round;
        }

        // Arrowhead at the end of the route.
        var tip = e.Segments.Count > 0 ? e.Segments[^1].To : e.Start;
        var d = e.ArrowDirection;
        var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        var (ux, uy) = len < 0.001 ? (0.0, 1.0) : (d.X / len, d.Y / len);
        const double size = 8;
        var bx = tip.X - ux * size;
        var by = tip.Y - uy * size;
        var arrow = new Polygon
        {
            Points =
            [
                new Point(tip.X + ox, tip.Y + oy),
                new Point(bx - uy * size * 0.55 + ox, by + ux * size * 0.55 + oy),
                new Point(bx + uy * size * 0.55 + ox, by - ux * size * 0.55 + oy),
            ],
            Fill = brush,
            IsHitTestVisible = false,
        };
        return (line, arrow);
    }

    private void OnSelectedIdChanged()
    {
        UpdateHighlights();
        if (SelectedId is { } id) DispatcherQueue.TryEnqueue(() => BringIntoView(id));
    }

    /// <summary>Scrolls just enough to show a node that is (partly) outside the viewport.</summary>
    private void BringIntoView(string id)
    {
        if (_graph?.Layout.Find(id) is not { } n || ActualWidth < 10) return;
        var z = _scroll.ZoomFactor;
        double left = (n.X + _ox) * z, top = (n.Y + _oy) * z, right = (n.X + n.Width + _ox) * z, bottom = (n.Y + n.Height + _oy) * z;
        double x = _scroll.HorizontalOffset, y = _scroll.VerticalOffset, vw = _scroll.ViewportWidth, vh = _scroll.ViewportHeight;
        const double pad = 32;
        var nx = left < x ? left - pad : right > x + vw ? right - vw + pad : x;
        var ny = top < y ? top - pad : bottom > y + vh ? bottom - vh + pad : y;
        if (Math.Abs(nx - x) > 1 || Math.Abs(ny - y) > 1) _scroll.ChangeView(Math.Max(0, nx), Math.Max(0, ny), null, false);
    }

    private void UpdateHighlights()
    {
        if (_graph is null) return;
        var normal = WorkerPalette.Resource("EdgeBrush");
        var strong = WorkerPalette.Resource("EdgeHighlightBrush");
        var dim = WorkerPalette.Resource("EdgeDimBrush");
        var selected = SelectedId;
        foreach (var (edge, (line, arrow)) in _edgeShapes)
        {
            var hit = selected is not null && (edge.From.Id == selected || edge.To.Id == selected);
            var mark = DiffOf(edge);
            if (mark != DiffMark.None)
            {
                // Changed paths keep their color; the ones around the selection get thicker.
                line.StrokeThickness = hit ? 3 : 2;
                continue;
            }

            if (edge.Style == EdgeStyle.Entry)
            {
                // Automation paths keep their color and fade when something else is selected.
                var faded = selected is not null && !hit;
                line.Opacity = arrow.Opacity = faded ? 0.35 : 1;
                line.StrokeThickness = hit ? 2.25 : 1.5;
                continue;
            }

            var brush = selected is null ? normal : hit ? strong : dim;
            line.Stroke = brush;
            arrow.Fill = brush;
            line.StrokeThickness = hit ? 2.25 : 1.5;
        }

        foreach (var (edge, label) in _graph.Labels)
        {
            label.IsHighlighted = selected is not null && (edge.From.Id == selected || edge.To.Id == selected);
        }

        foreach (var (id, view) in _nodeViews)
        {
            if (view.Content is StageNodeViewModel vm) vm.IsSelected = id == selected;
        }

        UpdateEditingAdorners();
    }

    // ---- background: click to deselect, drag to pan -------------------------------------------------------------

    private void OnSurfacePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_scroll);
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !p.Properties.IsLeftButtonPressed) return;
        Focus(FocusState.Pointer);
        _panStart = p.Position;
        _panOrigin = (_scroll.HorizontalOffset, _scroll.VerticalOffset);
        _panned = false;
        _surface.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnSurfacePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_panStart is not { } start) return;
        var p = e.GetCurrentPoint(_scroll).Position;
        var dx = p.X - start.X;
        var dy = p.Y - start.Y;
        if (!_panned && Math.Abs(dx) + Math.Abs(dy) < 4) return;
        _panned = true;
        _autoFitted = false;
        _scroll.ChangeView(_panOrigin.H - dx, _panOrigin.V - dy, null, true);
    }

    private void OnSurfacePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_panStart is null) return;
        _panStart = null;
        _surface.ReleasePointerCapture(e.Pointer);
        if (!_panned) SetSelected(null);
    }
}
