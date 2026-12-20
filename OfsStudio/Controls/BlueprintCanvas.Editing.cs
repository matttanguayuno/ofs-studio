using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Ofs.Core.Editing;
using Ofs.Core.Graph;
using OfsStudio.Services;
using OfsStudio.ViewModels;
using Windows.Foundation;
using Windows.System;

namespace OfsStudio.Controls;

/// <summary>
/// Editing on the canvas itself: the + under a stage adds the next stage (or, dragged onto another stage, connects
/// the two), double-clicking a name or a condition edits it in place, the worker line opens a worker menu, and a
/// small toolbar above the selected stage renames or deletes it. Changes go through <see cref="Editor"/>.
/// </summary>
public sealed partial class BlueprintCanvas
{
    private const double HandleSize = 22;

    private readonly Dictionary<string, Border> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<LayoutEdge, ContentControl> _labelViews = [];
    private Border? _selectionTools;
    private string? _hoverId;
    private string? _handleHoverId;

    private string? _dragFrom;
    private Point _dragStart;
    private bool _dragging;
    private Line? _rubberBand;
    private Border? _dropRing;

    private TextBox? _editor;
    private string? _pendingRename;
    private (string From, string To)? _pendingCondition;

    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(BlueprintViewModel), typeof(BlueprintCanvas),
        new PropertyMetadata(null, (d, e) => ((BlueprintCanvas)d).OnEditorChanged(e.OldValue as BlueprintViewModel, e.NewValue as BlueprintViewModel)));

    public BlueprintViewModel? Editor
    {
        get => (BlueprintViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private void OnEditorChanged(BlueprintViewModel? old, BlueprintViewModel? now)
    {
        if (old is not null)
        {
            old.RenameRequested -= OnRenameRequested;
            old.ConditionRequested -= OnConditionRequested;
        }

        if (now is not null)
        {
            now.RenameRequested += OnRenameRequested;
            now.ConditionRequested += OnConditionRequested;
        }
    }

    // The stage or transition is drawn once factory.yaml has been re-read, so these wait for the next redraw.
    private void OnRenameRequested(string id) => _pendingRename = id;

    private void OnConditionRequested(string from, string to) => _pendingCondition = (from, to);

    private void SetUpEditing()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        KeyDown += OnCanvasKeyDown;
    }

    /// <summary>Called by Redraw after the nodes and labels are on the surface.</summary>
    private void AddEditingAdorners()
    {
        _editor = null;
        _rubberBand = null;
        _dropRing = null;
        _dragFrom = null;
        _handles.Clear();
        if (_graph is null || IsReadOnly) return;

        foreach (var n in _graph.Layout.Nodes)
        {
            if (n.Kind is NodeKind.End or NodeKind.Entry || !_graph.Nodes.TryGetValue(n.Id, out var vm)) continue;
            if (n.Kind == NodeKind.Stage && vm.Stage is null) continue;
            var handle = CreateHandle(n.Id);
            Canvas.SetLeft(handle, n.X + _ox + n.Width / 2 - HandleSize / 2);
            Canvas.SetTop(handle, n.Y + _oy + n.Height - HandleSize / 2);
            _surface.Children.Add(handle);
            _handles[n.Id] = handle;
        }

        _selectionTools = CreateSelectionTools();
        _surface.Children.Add(_selectionTools);
        UpdateEditingAdorners();

        if (_pendingRename is { } rename && _nodeViews.ContainsKey(rename))
        {
            _pendingRename = null;
            DispatcherQueue.TryEnqueue(() => BeginRename(rename));
        }
        else if (_pendingCondition is { } c && _labelViews.Keys.FirstOrDefault(e => e.From.Id == c.From && e.To.Id == c.To) is { } edge)
        {
            _pendingCondition = null;
            DispatcherQueue.TryEnqueue(() => BeginConditionEdit(edge));
        }
    }

    /// <summary>Shows the + of the selected or hovered stage, and the toolbar above the selected one.</summary>
    private void UpdateEditingAdorners()
    {
        foreach (var (id, handle) in _handles)
        {
            handle.Visibility = _dragFrom == id || id == SelectedId || id == _hoverId || id == _handleHoverId ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_selectionTools is null) return;
        var node = SelectedId is { } sel ? _graph?.Layout.Find(sel) : null;
        if (node is null || node.Kind != NodeKind.Stage || _graph?.Nodes.GetValueOrDefault(node.Id)?.Stage is null)
        {
            _selectionTools.Visibility = Visibility.Collapsed;
            return;
        }

        _selectionTools.Visibility = Visibility.Visible;
        Canvas.SetLeft(_selectionTools, node.X + _ox + node.Width - 66);
        Canvas.SetTop(_selectionTools, node.Y + _oy - 38);
    }

    private void OnNodeHover(string id, bool entered)
    {
        if (entered)
        {
            _hoverId = id;
            UpdateEditingAdorners();
            return;
        }

        // Moving from a stage onto its + (which sits on the stage's edge) must not hide the +.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_hoverId == id) _hoverId = null;
            UpdateEditingAdorners();
        });
    }

    // ---- the + handle: click to add the next stage, drag onto a stage to connect ----------------------------------

    private Border CreateHandle(string id)
    {
        var handle = new Border
        {
            Width = HandleSize,
            Height = HandleSize,
            CornerRadius = new CornerRadius(HandleSize / 2),
            Background = WorkerPalette.Resource("PrimaryBrush"),
            BorderBrush = WorkerPalette.Resource("SurfaceBrush"),
            BorderThickness = new Thickness(2),
            Visibility = Visibility.Collapsed,
            Child = new FontIcon { Glyph = "\uE710", FontSize = 10, Foreground = WorkerPalette.Resource("OnPrimaryBrush") },
        };
        ToolTipService.SetToolTip(handle, "Click to add the next stage · drag onto a stage to connect them");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(handle, "Add the next stage");

        handle.PointerEntered += (_, _) =>
        {
            _handleHoverId = id;
            UpdateEditingAdorners();
        };
        handle.PointerExited += (_, _) =>
        {
            if (_handleHoverId == id) _handleHoverId = null;
            DispatcherQueue.TryEnqueue(UpdateEditingAdorners);
        };
        handle.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
            _dragFrom = id;
            _dragStart = e.GetCurrentPoint(_surface).Position;
            _dragging = false;
            handle.CapturePointer(e.Pointer);
        };
        handle.PointerMoved += (_, e) =>
        {
            if (_dragFrom != id) return;
            e.Handled = true;
            var p = e.GetCurrentPoint(_surface).Position;
            if (!_dragging && Math.Abs(p.X - _dragStart.X) + Math.Abs(p.Y - _dragStart.Y) < 5) return;
            _dragging = true;
            ShowRubberBand(id, p);
        };
        handle.PointerReleased += (_, e) =>
        {
            if (_dragFrom != id) return;
            e.Handled = true;
            var dragged = _dragging;
            var target = dragged ? DropTargetAt(id, e.GetCurrentPoint(_surface).Position) : null;
            handle.ReleasePointerCapture(e.Pointer);
            EndDrag();
            if (!dragged) Editor?.AddStageAfter(id);
            else if (target is not null) Editor?.Connect(id, target);
        };
        handle.PointerCaptureLost += (_, _) => EndDrag();
        handle.Tapped += (_, e) => e.Handled = true;
        handle.DoubleTapped += (_, e) => e.Handled = true;
        return handle;
    }

    private void ShowRubberBand(string fromId, Point to)
    {
        if (_graph?.Layout.Find(fromId) is not { } from) return;
        if (_rubberBand is null)
        {
            _rubberBand = new Line
            {
                Stroke = WorkerPalette.Resource("PrimaryBrush"),
                StrokeThickness = 2,
                StrokeDashArray = [4, 3],
                IsHitTestVisible = false,
            };
            _surface.Children.Add(_rubberBand);
        }

        _rubberBand.X1 = from.X + _ox + from.Width / 2;
        _rubberBand.Y1 = from.Y + _oy + from.Height;
        _rubberBand.X2 = to.X;
        _rubberBand.Y2 = to.Y;

        var target = DropTargetAt(fromId, to);
        var node = target is null ? null : _graph.Layout.Find(target);
        if (node is null)
        {
            if (_dropRing is not null) _dropRing.Visibility = Visibility.Collapsed;
            return;
        }

        if (_dropRing is null)
        {
            _dropRing = new Border
            {
                BorderBrush = WorkerPalette.Resource("PrimaryBrush"),
                BorderThickness = new Thickness(2.5),
                IsHitTestVisible = false,
            };
            _surface.Children.Add(_dropRing);
        }

        _dropRing.Visibility = Visibility.Visible;
        _dropRing.CornerRadius = new CornerRadius(node.Kind == NodeKind.Stage ? 13 : 25);
        _dropRing.Width = node.Width + 6;
        _dropRing.Height = node.Height + 6;
        Canvas.SetLeft(_dropRing, node.X + _ox - 3);
        Canvas.SetTop(_dropRing, node.Y + _oy - 3);
    }

    /// <summary>The stage (or End) under a point, that a transition from <paramref name="fromId"/> may go to.</summary>
    private string? DropTargetAt(string fromId, Point p)
    {
        if (_graph is null) return null;
        foreach (var n in _graph.Layout.Nodes)
        {
            if (n.Id == fromId || n.Kind is NodeKind.Start or NodeKind.Entry) continue;
            if (n.Kind == NodeKind.Stage && _graph.Nodes.GetValueOrDefault(n.Id)?.Stage is null) continue;
            var x = n.X + _ox;
            var y = n.Y + _oy;
            if (p.X >= x - 6 && p.X <= x + n.Width + 6 && p.Y >= y - 6 && p.Y <= y + n.Height + 6) return n.Id;
        }

        return null;
    }

    private void EndDrag()
    {
        _dragFrom = null;
        _dragging = false;
        if (_rubberBand is not null) _surface.Children.Remove(_rubberBand);
        if (_dropRing is not null) _surface.Children.Remove(_dropRing);
        _rubberBand = null;
        _dropRing = null;
        UpdateEditingAdorners();
    }

    // ---- toolbar above the selected stage -------------------------------------------------------------------------

    private Border CreateSelectionTools()
    {
        Button Tool(string glyph, string name, Action action)
        {
            var b = new Button
            {
                Style = (Style)Application.Current.Resources["ToolIconButtonStyle"],
                Content = new FontIcon { Glyph = glyph, FontSize = 13 },
            };
            ToolTipService.SetToolTip(b, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => action();
            return b;
        }

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        panel.Children.Add(Tool("\uE70F", "Rename (F2)", () => { if (SelectedId is { } id) BeginRename(id); }));
        panel.Children.Add(Tool("\uE74D", "Delete stage (Delete)", () => { if (SelectedId is { } id) Editor?.DeleteStage(id); }));
        var tools = new Border
        {
            Padding = new Thickness(2),
            Background = WorkerPalette.Resource("SurfaceBrush"),
            BorderBrush = WorkerPalette.Resource("OutlineVariantBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = panel,
            Visibility = Visibility.Collapsed,
        };
        tools.PointerPressed += (_, e) => e.Handled = true;
        tools.Tapped += (_, e) => e.Handled = true;
        return tools;
    }

    // ---- worker menu on a stage ---------------------------------------------------------------------------------

    /// <summary>True when the tap landed on the worker line of a stage (named WorkerRow in Styles/Blueprint.xaml).</summary>
    private static FrameworkElement? WorkerRowAt(object? source, DependencyObject stop) => NamedAt(source, stop, "WorkerRow");

    /// <summary>True when a click landed on a card's Open button, which handles it on its own.</summary>
    private static bool IsOpenButton(object? source, DependencyObject stop) => NamedAt(source, stop, "OpenButton") is not null;

    private static FrameworkElement? NamedAt(object? source, DependencyObject stop, string name)
    {
        for (var d = source as DependencyObject; d is not null && d != stop; d = VisualTreeHelper.GetParent(d))
        {
            if (d is FrameworkElement fe && fe.Name == name) return fe;
        }

        return null;
    }

    private void ShowWorkerMenu(string id, FrameworkElement anchor)
    {
        if (Editor is not { } editor || _graph?.Nodes.GetValueOrDefault(id)?.Stage is not { } stage) return;
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var worker in editor.WorkerNames)
        {
            var item = new ToggleMenuFlyoutItem { Text = worker, IsChecked = worker == stage.Worker };
            item.Click += (_, _) => editor.SetStageWorker(id, worker);
            menu.Items.Add(item);
        }

        if (menu.Items.Count > 0) menu.ShowAt(anchor);
    }

    // ---- typing a stage name or a condition in place ------------------------------------------------------------

    private void BeginRename(string id)
    {
        if (_graph?.Layout.Find(id) is not { } n || _graph.Nodes.GetValueOrDefault(id) is not { Stage: not null } vm) return;
        SelectedId = id;
        OpenEditor(vm.Title, "Stage name", n.X + _ox + 52, n.Y + _oy + 8, n.Width - 52 - 12, text => Editor?.RenameStage(id, text));
    }

    private void BeginConditionEdit(LayoutEdge edge)
    {
        if (!_labelViews.TryGetValue(edge, out var label) || edge.Edge is not { } e) return;
        var width = Math.Max(280, label.Width);
        var text = e.When == BlueprintEditor.PlaceholderWhen ? "" : e.When ?? "";
        OpenEditor(text, "When is this path taken?", Canvas.GetLeft(label) + label.Width / 2 - width / 2, Canvas.GetTop(label) - 4, width,
            value => Editor?.SetCondition(edge, value));
    }

    private void OpenEditor(string text, string placeholder, double x, double y, double width, Action<string> commit)
    {
        CloseEditor();
        var box = new TextBox
        {
            Text = text,
            PlaceholderText = placeholder,
            Width = width,
            Style = (Style)Application.Current.Resources["CompactTextBoxStyle"],
        };
        Canvas.SetLeft(box, x);
        Canvas.SetTop(box, y);
        var done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            var value = box.Text;
            if (_editor == box) _editor = null;
            _surface.Children.Remove(box);
            if (keep) commit(value);
            Focus(FocusState.Programmatic);
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; Finish(true); }
            else if (e.Key == VirtualKey.Escape) { e.Handled = true; Finish(false); }
        };
        box.LostFocus += (_, _) => Finish(true);
        box.PointerPressed += (_, e) => e.Handled = true;
        box.Tapped += (_, e) => e.Handled = true;
        box.DoubleTapped += (_, e) => e.Handled = true;
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        _editor = box;
        _surface.Children.Add(box);
    }

    private void CloseEditor()
    {
        if (_editor is null) return;
        _surface.Children.Remove(_editor);
        _editor = null;
    }

    // ---- keyboard ---------------------------------------------------------------------------------------------

    private void OnCanvasKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            SelectedId = null;
            return;
        }

        if (IsReadOnly || Editor is not { } editor) return;
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var stage = SelectedId is { } id && _graph?.Nodes.GetValueOrDefault(id)?.Stage is not null ? id : null;
        switch (e.Key)
        {
            case VirtualKey.Delete or VirtualKey.Back when stage is not null:
                e.Handled = true;
                editor.DeleteStage(stage);
                break;
            case VirtualKey.F2 when stage is not null:
                e.Handled = true;
                BeginRename(stage);
                break;
            case VirtualKey.Z when ctrl:
                e.Handled = true;
                if (editor.UndoCommand.CanExecute(null)) editor.UndoCommand.Execute(null);
                break;
        }
    }
}
