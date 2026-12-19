using Ofs.Core.Model;

namespace Ofs.Core.Graph;

public readonly record struct Pt(double X, double Y);

public enum NodeKind
{
    Start,
    Stage,
    End,

    /// <summary>An automation: something outside the factory (a message, an issue, an alert, a schedule) that starts work.</summary>
    Entry,
}

/// <summary>An automation drawn on the diagram, pointing at the stage it starts, or at Start when <see cref="Stage"/> is null.</summary>
public sealed record LayoutEntry(string Id, string? Stage);

public sealed class LayoutNode
{
    public const string StartId = "(start)";
    public const string EndId = "(end)";

    public required string Id { get; init; }

    public required NodeKind Kind { get; init; }

    public BlueprintStage? Stage { get; init; }

    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; init; }

    public double Height { get; init; }

    public int Rank { get; set; }

    public double CenterX => X + Width / 2;

    public double Bottom => Y + Height;
}

public enum EdgeStyle
{
    /// <summary>Downward transition.</summary>
    Forward,

    /// <summary>Transition to an earlier (or the same) stage: a revision loop.</summary>
    Loop,

    /// <summary>From an automation to where it starts the work.</summary>
    Entry,
}

/// <summary>A path segment: a straight line to <see cref="To"/>, or a quadratic curve through <see cref="Control"/>.</summary>
public readonly record struct PathSegment(Pt To, Pt? Control = null);

public sealed class LayoutEdge
{
    public required LayoutNode From { get; init; }

    public required LayoutNode To { get; init; }

    public BlueprintEdge? Edge { get; init; }

    public EdgeStyle Style { get; set; }

    public Pt Start { get; set; }

    public List<PathSegment> Segments { get; } = [];

    /// <summary>Corner points before rounding (the orthogonal route).</summary>
    public List<Pt> Route { get; } = [];

    /// <summary>Position of the edge label (center), if the edge has a condition.</summary>
    public Pt? LabelAt { get; set; }

    /// <summary>1-based evaluation order for conditional edges, 0 otherwise.</summary>
    public int Order => Edge is { IsConditional: true } e ? e.Index + 1 : 0;

    public string? When => Edge?.When;

    /// <summary>Direction of the arrowhead at the end of the route, as a unit vector.</summary>
    public Pt ArrowDirection { get; set; }
}

public sealed class GraphLayout
{
    public List<LayoutNode> Nodes { get; } = [];

    public List<LayoutEdge> Edges { get; } = [];

    public double Width { get; set; }

    public double Height { get; set; }

    public LayoutNode? Find(string id) => Nodes.FirstOrDefault(n => n.Id == id);
}

public sealed record LayoutOptions
{
    public double StageWidth { get; init; } = 272;

    public double StageHeight { get; init; } = 92;

    /// <summary>Extra height for a stage that shows a row of chips (gates, nested scope, prompt file).</summary>
    public double ChipRowHeight { get; init; } = 30;

    public double TerminalWidth { get; init; } = 160;

    public double TerminalHeight { get; init; } = 44;

    public double RankGap { get; init; } = 76;

    public double NodeGap { get; init; } = 56;

    public double LaneWidth { get; init; } = 28;

    public double LoopLaneGap { get; init; } = 22;

    public double Margin { get; init; } = 48;

    public double CornerRadius { get; init; } = 10;

    public double LabelWidth { get; init; } = 176;

    public double EntryWidth { get; init; } = 200;

    public double EntryHeight { get; init; } = 34;

    /// <summary>Space between a row of automations and the row they point at, when the row holds nothing else.</summary>
    public double EntryRowGap { get; init; } = 40;

    public double EntryGap { get; init; } = 14;

    public static LayoutOptions Default { get; } = new();
}

/// <summary>
/// Top-down layered layout (a compact Sugiyama variant) for one Blueprint scope: rank by longest path, insert virtual
/// nodes for long edges, reduce crossings with barycenters, then route edges orthogonally with rounded corners.
/// Loops (edges back to an earlier stage) are routed in lanes on the left.
/// </summary>
public static class BlueprintLayout
{
    private sealed class VNode
    {
        public required string Id;
        public LayoutNode? Real;
        public int Rank;
        public double Order;
        public double X;
        public double Width;
        public readonly List<VNode> Up = [];
        public readonly List<VNode> Down = [];
    }

    public static double StageHeightFor(BlueprintStage stage, LayoutOptions o) =>
        o.StageHeight + (HasChips(stage) ? o.ChipRowHeight : 0);

    public static bool HasChips(BlueprintStage s) =>
        s.Gates.Count > 0 || s.Kind != StageKind.Leaf || s.PromptFile is not null || s.Changes.Count > 0 || s.SharedWorker is not null;

    /// <param name="scope">The level to lay out.</param>
    /// <param name="options">Sizes and spacing.</param>
    /// <param name="entries">
    /// Automations to draw. One that starts at Start goes in a row above it; one that starts a stage goes in the row
    /// above that stage. They never change where the stages go relative to each other.
    /// </param>
    public static GraphLayout Compute(BlueprintScope scope, LayoutOptions? options = null, IReadOnlyList<LayoutEntry>? entries = null)
    {
        var o = options ?? LayoutOptions.Default;
        var layout = new GraphLayout();

        var start = new LayoutNode { Id = LayoutNode.StartId, Kind = NodeKind.Start, Width = o.TerminalWidth, Height = o.TerminalHeight };
        var end = new LayoutNode { Id = LayoutNode.EndId, Kind = NodeKind.End, Width = o.TerminalWidth, Height = o.TerminalHeight };
        layout.Nodes.Add(start);
        foreach (var st in scope.Stages)
        {
            layout.Nodes.Add(new LayoutNode { Id = st.Name, Kind = NodeKind.Stage, Stage = st, Width = o.StageWidth, Height = StageHeightFor(st, o) });
        }

        layout.Nodes.Add(end);
        var byId = layout.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        LayoutNode? Resolve(string target) => target == "end" ? end : byId.GetValueOrDefault(target);

        // Collect edges in declaration order; unknown targets are reported by the validator and skipped here.
        var raw = new List<(LayoutNode From, LayoutNode To, BlueprintEdge Edge)>();
        foreach (var e in scope.StartEdges)
        {
            if (e.Target != "end" && Resolve(e.Target) is { } t) raw.Add((start, t, e));
        }

        foreach (var st in scope.Stages)
        {
            foreach (var e in st.Edges)
            {
                if (Resolve(e.Target) is { } t && byId.TryGetValue(st.Name, out var from) && from.Stage == st) raw.Add((from, t, e));
            }
        }

        // 1. Cycle breaking by DFS from start (then from any unvisited stage, in declaration order).
        var back = new HashSet<(LayoutNode, LayoutNode, BlueprintEdge)>();
        var state = new Dictionary<LayoutNode, int>();
        var discovery = new List<LayoutNode>();
        void Dfs(LayoutNode n)
        {
            state[n] = 1;
            discovery.Add(n);
            foreach (var r in raw.Where(r => r.From == n))
            {
                state.TryGetValue(r.To, out var s);
                if (s == 1) back.Add(r);
                else if (s == 0) Dfs(r.To);
            }

            state[n] = 2;
        }

        Dfs(start);
        foreach (var n in layout.Nodes.Where(n => !state.ContainsKey(n) && n != end)) Dfs(n);
        if (!state.ContainsKey(end)) discovery.Add(end);

        var forward = raw.Where(r => !back.Contains(r)).ToList();

        // 2. Ranks: longest path from the sources; end sits alone on the last rank.
        var rank = layout.Nodes.ToDictionary(n => n, _ => 0);
        var preds = layout.Nodes.ToDictionary(n => n, n => forward.Where(f => f.To == n).Select(f => f.From).ToList());
        foreach (var n in TopoOrder(layout.Nodes, forward))
        {
            if (n == start) continue;
            var p = preds[n];
            rank[n] = p.Count == 0 ? 1 : p.Max(x => rank[x]) + 1;
        }

        var maxStageRank = layout.Nodes.Where(n => n.Kind == NodeKind.Stage).Select(n => rank[n]).DefaultIfEmpty(0).Max();
        rank[end] = maxStageRank + 1;

        // Automations sit one row above what they start. Ones that start at Start get a row of their own on top.
        var targets = (entries ?? [])
            .Select(e => (Entry: e, Target: e.Stage is null ? start : byId.GetValueOrDefault(e.Stage)))
            .Where(x => x.Target is not null && x.Target.Kind != NodeKind.End)
            .ToList();
        if (targets.Any(x => x.Target == start))
        {
            foreach (var n in layout.Nodes) rank[n]++;
        }

        var entryIndex = 0;
        foreach (var (entry, target) in targets)
        {
            var node = new LayoutNode { Id = entry.Id, Kind = NodeKind.Entry, Width = o.EntryWidth, Height = o.EntryHeight };
            layout.Nodes.Add(node);
            byId[node.Id] = node;
            rank[node] = rank[target!] - 1;
            // A made-up edge keys the route like any other; it is not stored on the drawn edge.
            forward.Add((node, target!, new BlueprintEdge(target!.Id, null, -1 - entryIndex++, false, 0)));
            var at = discovery.IndexOf(target!);
            discovery.Insert(at < 0 ? discovery.Count : at, node);
        }

        foreach (var n in layout.Nodes) n.Rank = rank[n];

        // 3. Virtual nodes for edges spanning several ranks.
        var vnodes = layout.Nodes.ToDictionary(n => n, n => new VNode { Id = n.Id, Real = n, Rank = n.Rank, Width = n.Width });
        var all = vnodes.Values.ToList();
        var chains = new Dictionary<(LayoutNode, LayoutNode, BlueprintEdge), List<VNode>>();
        foreach (var f in forward)
        {
            var chain = new List<VNode> { vnodes[f.From] };
            for (var r = f.From.Rank + 1; r < f.To.Rank; r++)
            {
                var v = new VNode { Id = $"{f.From.Id}>{f.To.Id}#{f.Edge.Index}@{r}", Rank = r, Width = o.LaneWidth };
                all.Add(v);
                chain.Add(v);
            }

            chain.Add(vnodes[f.To]);
            for (var i = 0; i < chain.Count - 1; i++)
            {
                chain[i].Down.Add(chain[i + 1]);
                chain[i + 1].Up.Add(chain[i]);
            }

            chains[f] = chain;
        }

        // 4. Ordering within ranks: start from discovery order, then barycenter sweeps.
        var maxRank = rank[end];
        var layers = Enumerable.Range(0, maxRank + 1).Select(r => all.Where(v => v.Rank == r).ToList()).ToList();
        foreach (var layer in layers)
        {
            var ordered = layer.OrderBy(v => v.Real is null ? int.MaxValue : discovery.IndexOf(v.Real)).ToList();
            for (var i = 0; i < ordered.Count; i++) ordered[i].Order = i;
        }

        for (var sweep = 0; sweep < 8; sweep++)
        {
            var down = sweep % 2 == 0;
            var range = down ? Enumerable.Range(1, maxRank) : Enumerable.Range(0, maxRank).Reverse();
            foreach (var r in range)
            {
                var layer = layers[r];
                foreach (var v in layer)
                {
                    var nb = down ? v.Up : v.Down;
                    if (nb.Count > 0) v.Order = nb.Average(n => n.Order) + v.Order * 0.001;
                }

                var sorted = layer.OrderBy(v => v.Order).ToList();
                for (var i = 0; i < sorted.Count; i++) sorted[i].Order = i;
                layers[r] = sorted;
            }
        }

        // 5. Horizontal placement (priority method): real stages keep their preferred position, lanes yield.
        foreach (var layer in layers)
        {
            double x = 0;
            foreach (var v in layer)
            {
                v.X = x;
                x += v.Width + Gap(v, o);
            }
        }

        for (var iter = 0; iter < 6; iter++)
        {
            var down = iter % 2 == 0;
            var range = down ? Enumerable.Range(1, maxRank) : Enumerable.Range(0, maxRank).Reverse();
            foreach (var r in range)
            {
                var layer = layers[r];
                var desired = layer.Select(v =>
                {
                    // Automations follow what they start; they never pull a stage toward themselves.
                    List<VNode> Neighbors(bool up) => (up ? v.Up : v.Down).Where(n => IsEntry(v) || !IsEntry(n)).ToList();
                    var nb = Neighbors(down);
                    if (nb.Count == 0) nb = Neighbors(!down);
                    // Real stages align with real neighbors; lanes only matter when there is nothing else.
                    if (v.Real is not null && nb.Any(n => n.Real is not null)) nb = nb.Where(n => n.Real is not null).ToList();
                    return nb.Count == 0 ? v.X : Median(nb.Select(n => n.X + n.Width / 2)) - v.Width / 2;
                }).ToArray();
                PlaceByPriority(layer, desired, o);
            }
        }

        // A row of automations that start at Start is centered over it.
        if (targets.Any(x => x.Target == start))
        {
            var row = layers[0];
            var startV = vnodes[start];
            var total = row.Sum(v => v.Width) + o.EntryGap * (row.Count - 1);
            var x0 = startV.X + startV.Width / 2 - total / 2;
            foreach (var v in row)
            {
                v.X = x0;
                x0 += v.Width + o.EntryGap;
            }
        }

        // Normalize and assign real coordinates; rows are as tall as their tallest node.
        var minX = all.Min(v => v.X);
        foreach (var v in all) v.X -= minX;
        var rowTop = new double[maxRank + 2];
        var rowHeight = layers.Select(l => l.Where(v => v.Real is not null).Select(v => v.Real!.Height).DefaultIfEmpty(0).Max()).ToArray();
        double y = o.Margin;
        for (var r = 0; r <= maxRank; r++)
        {
            rowTop[r] = y;
            var onlyEntries = layers[r].Count > 0 && layers[r].All(IsEntry);
            y += rowHeight[r] + (onlyEntries ? o.EntryRowGap : o.RankGap);
        }

        rowTop[maxRank + 1] = y;

        var loops = raw.Where(back.Contains).ToList();
        var loopLaneSpace = loops.Count == 0 ? 0 : o.LoopLaneGap * (loops.Count + 1) + 8;
        var loopLabelSpace = loops.Any(l => l.Edge.IsConditional) ? o.LabelWidth + 8 : 0;
        var xOffset = o.Margin + loopLaneSpace + loopLabelSpace;
        foreach (var v in all)
        {
            v.X += xOffset;
            if (v.Real is null) continue;
            v.Real.X = v.X;
            // Automations sit at the bottom of their row, close to what they start.
            v.Real.Y = v.Real.Kind == NodeKind.Entry
                ? rowTop[v.Rank] + rowHeight[v.Rank] - v.Real.Height
                : rowTop[v.Rank] + (rowHeight[v.Rank] - v.Real.Height) / 2;
        }

        // 6. Routes.
        var outPorts = PortSlots(forward.Select(f => (f.From, f.Edge)));
        var inPorts = PortSlots(forward.Select(f => (f.To, f.Edge)), byTarget: true, chains: chains, forward: forward);
        foreach (var f in forward)
        {
            var isEntry = f.From.Kind == NodeKind.Entry;
            var le = new LayoutEdge { From = f.From, To = f.To, Edge = isEntry ? null : f.Edge, Style = isEntry ? EdgeStyle.Entry : EdgeStyle.Forward };
            var chain = chains[f];
            var pts = new List<Pt>();
            var sx = Slot(f.From, outPorts, f.Edge, f.From);
            var tx = Slot(f.To, inPorts, f.Edge, f.To);
            pts.Add(new Pt(sx, f.From.Bottom));
            double curX = sx;
            for (var i = 1; i < chain.Count; i++)
            {
                var v = chain[i];
                var nx = v.Real is null ? v.X + v.Width / 2 : tx;
                var topOfRank = v.Real is null ? rowTop[v.Rank] : v.Real.Y;
                var prevBottom = i == 1 ? f.From.Bottom : rowTop[chain[i - 1].Rank] + rowHeight[chain[i - 1].Rank];
                var midY = (prevBottom + topOfRank) / 2;
                if (Math.Abs(nx - curX) > 0.5)
                {
                    pts.Add(new Pt(curX, midY));
                    pts.Add(new Pt(nx, midY));
                }

                if (v.Real is null)
                {
                    pts.Add(new Pt(nx, rowTop[v.Rank]));
                    pts.Add(new Pt(nx, rowTop[v.Rank] + rowHeight[v.Rank]));
                }
                else
                {
                    pts.Add(new Pt(nx, v.Real.Y));
                }

                curX = nx;
            }

            Finish(le, Simplify(pts), o);
            layout.Edges.Add(le);
        }

        // Loops run in lanes left of the graph: out of the source's left side, up, and into the target's left side.
        var lane = 0;
        foreach (var l in loops.OrderBy(l => l.From.Rank - l.To.Rank).ThenBy(l => l.From.Rank))
        {
            lane++;
            var laneX = xOffset - o.LoopLaneGap * lane - 8;
            var le = new LayoutEdge { From = l.From, To = l.To, Edge = l.Edge, Style = EdgeStyle.Loop };
            var fromY = l.From.Y + l.From.Height * 0.62;
            var toY = l.To.Y + l.To.Height * 0.38;
            if (l.From == l.To)
            {
                fromY = l.From.Y + l.From.Height * 0.7;
                toY = l.From.Y + l.From.Height * 0.3;
            }

            var leftFrom = MinLeft(l.From, layers, all);
            var leftTo = MinLeft(l.To, layers, all);
            var pts = new List<Pt>
            {
                new(l.From.X, fromY),
                new(Math.Min(laneX, leftFrom - 12), fromY),
                new(Math.Min(laneX, leftTo - 12), toY),
                new(l.To.X, toY),
            };
            // Keep the vertical lane straight.
            var lx = Math.Min(pts[1].X, pts[2].X);
            pts[1] = pts[1] with { X = lx };
            pts[2] = pts[2] with { X = lx };
            Finish(le, pts, o);
            layout.Edges.Add(le);
        }

        PlaceLabels(layout, o);

        layout.Width = Math.Max(all.Max(v => v.X + v.Width), layout.Edges.SelectMany(e => e.Route).Select(p => p.X).DefaultIfEmpty(0).Max())
            + o.Margin + (layout.Edges.Any(e => e.LabelAt is not null) ? o.LabelWidth / 2 : 0);
        layout.Height = rowTop[maxRank] + rowHeight[maxRank] + o.Margin;
        return layout;
    }

    private static double Gap(VNode v, LayoutOptions o) => v.Real is null ? 18 : v.Real.Kind == NodeKind.Entry ? o.EntryGap : o.NodeGap;

    /// <summary>Stages win over automations, which win over the lanes of long edges.</summary>
    private static double Priority(VNode v) => v.Real is null ? v.Up.Count + v.Down.Count
        : v.Real.Kind == NodeKind.Entry ? 500 : 1000 + 10 * (v.Up.Count + v.Down.Count);

    private static bool IsEntry(VNode v) => v.Real?.Kind == NodeKind.Entry;

    /// <summary>
    /// Places nodes of one layer at their desired positions in order of priority. A node can push lower-priority
    /// nodes aside (they are placed later, within the room left) but never higher-priority ones.
    /// </summary>
    private static void PlaceByPriority(List<VNode> layer, double[] desired, LayoutOptions o)
    {
        var n = layer.Count;
        var placed = new bool[n];
        double Space(int i, int j) => Math.Max(Gap(layer[i], o), Gap(layer[j], o)) * (layer[i].Real is null && layer[j].Real is null ? 0.6 : 1);

        foreach (var i in Enumerable.Range(0, n).OrderByDescending(i => Priority(layer[i])).ThenBy(i => i))
        {
            var lo = double.NegativeInfinity;
            var acc = 0.0;
            for (var j = i - 1; j >= 0; j--)
            {
                acc += Space(j, j + 1) + (j + 1 < i ? layer[j + 1].Width : 0);
                if (placed[j])
                {
                    lo = layer[j].X + layer[j].Width + acc;
                    break;
                }
            }

            var hi = double.PositiveInfinity;
            acc = 0.0;
            for (var j = i + 1; j < n; j++)
            {
                acc += Space(j - 1, j) + (j - 1 > i ? layer[j - 1].Width : 0);
                if (placed[j])
                {
                    hi = layer[j].X - acc - layer[i].Width;
                    break;
                }
            }

            var x = desired[i];
            if (x < lo) x = lo;
            if (x > hi) x = hi;
            layer[i].X = x;
            placed[i] = true;
        }
    }

    private static double Median(IEnumerable<double> values)
    {
        var a = values.OrderBy(v => v).ToArray();
        return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }

    private static double MinLeft(LayoutNode n, List<List<VNode>> layers, List<VNode> all) =>
        all.Where(v => v.Real == n).Select(v => v.X).FirstOrDefault(n.X);

    private static IEnumerable<LayoutNode> TopoOrder(List<LayoutNode> nodes, List<(LayoutNode From, LayoutNode To, BlueprintEdge Edge)> edges)
    {
        var indeg = nodes.ToDictionary(n => n, n => edges.Count(e => e.To == n));
        var queue = new Queue<LayoutNode>(nodes.Where(n => indeg[n] == 0));
        var result = new List<LayoutNode>();
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            result.Add(n);
            foreach (var e in edges.Where(e => e.From == n))
            {
                if (--indeg[e.To] == 0) queue.Enqueue(e.To);
            }
        }

        return result.Concat(nodes.Except(result));
    }

    /// <summary>Spread several edges leaving (or entering) one node across its bottom (or top) side.</summary>
    private static Dictionary<(LayoutNode, BlueprintEdge), int> PortSlots(
        IEnumerable<(LayoutNode Node, BlueprintEdge Edge)> uses,
        bool byTarget = false,
        Dictionary<(LayoutNode, LayoutNode, BlueprintEdge), List<VNode>>? chains = null,
        List<(LayoutNode From, LayoutNode To, BlueprintEdge Edge)>? forward = null)
    {
        var slots = new Dictionary<(LayoutNode, BlueprintEdge), int>();
        foreach (var g in uses.GroupBy(u => u.Node))
        {
            IEnumerable<(LayoutNode Node, BlueprintEdge Edge)> ordered = g;
            if (byTarget && chains is not null && forward is not null)
            {
                // Order incoming edges by where they come from, left to right, to avoid crossings at the port.
                ordered = g.OrderBy(u =>
                {
                    var f = forward.First(f => f.To == u.Node && f.Edge == u.Edge);
                    var chain = chains[f];
                    var prev = chain[^2];
                    return prev.X + prev.Width / 2;
                });
            }

            var i = 0;
            foreach (var u in ordered) slots[(u.Node, u.Edge)] = i++;
        }

        return slots;
    }

    private static double Slot(LayoutNode node, Dictionary<(LayoutNode, BlueprintEdge), int> slots, BlueprintEdge edge, LayoutNode owner)
    {
        var count = slots.Keys.Count(k => k.Item1 == owner);
        if (count <= 1) return node.CenterX;
        var index = slots[(owner, edge)];
        var spread = Math.Min(node.Width * 0.6, 28.0 * (count - 1));
        return node.CenterX - spread / 2 + spread * index / (count - 1);
    }

    private static List<Pt> Simplify(List<Pt> pts)
    {
        var result = new List<Pt>();
        foreach (var p in pts)
        {
            if (result.Count > 0 && Math.Abs(result[^1].X - p.X) < 0.5 && Math.Abs(result[^1].Y - p.Y) < 0.5) continue;
            if (result.Count >= 2)
            {
                var a = result[^2];
                var b = result[^1];
                var collinear = (Math.Abs(a.X - b.X) < 0.5 && Math.Abs(b.X - p.X) < 0.5) || (Math.Abs(a.Y - b.Y) < 0.5 && Math.Abs(b.Y - p.Y) < 0.5);
                if (collinear) result.RemoveAt(result.Count - 1);
            }

            result.Add(p);
        }

        return result;
    }

    /// <summary>Stores the route and turns its corners into quadratic curves.</summary>
    private static void Finish(LayoutEdge e, List<Pt> pts, LayoutOptions o)
    {
        e.Route.AddRange(pts);
        e.Start = pts[0];
        for (var i = 1; i < pts.Count; i++)
        {
            var p = pts[i];
            if (i == pts.Count - 1)
            {
                e.Segments.Add(new PathSegment(p));
                break;
            }

            var prev = pts[i - 1];
            var next = pts[i + 1];
            var r = Math.Min(o.CornerRadius, Math.Min(Dist(prev, p), Dist(p, next)) / 2);
            var a = Toward(p, prev, r);
            var b = Toward(p, next, r);
            e.Segments.Add(new PathSegment(a));
            e.Segments.Add(new PathSegment(b, p));
        }

        var last = pts[^1];
        var before = pts[^2];
        var len = Math.Max(Dist(before, last), 0.001);
        e.ArrowDirection = new Pt((last.X - before.X) / len, (last.Y - before.Y) / len);
    }

    private static double Dist(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static Pt Toward(Pt from, Pt to, double d)
    {
        var len = Dist(from, to);
        return len < 0.001 ? from : new Pt(from.X + (to.X - from.X) * d / len, from.Y + (to.Y - from.Y) * d / len);
    }

    /// <summary>
    /// Labels sit on a vertical run of each conditional edge, at the first position (searching outward from the
    /// run's middle) that does not overlap a node or another label. Loop labels sit left of their lane.
    /// </summary>
    private static void PlaceLabels(GraphLayout layout, LayoutOptions o)
    {
        const double h = 24;
        var w = o.LabelWidth;
        var occupied = layout.Nodes.Select(n => (X: n.X - 6, Y: n.Y - 6, W: n.Width + 12, H: n.Height + 12)).ToList();
        bool Free(double cx, double cy) => !occupied.Any(r => cx - w / 2 < r.X + r.W && r.X < cx + w / 2 && cy - h / 2 < r.Y + r.H && r.Y < cy + h / 2);

        foreach (var e in layout.Edges.Where(e => e.Edge is { IsConditional: true }).OrderBy(e => e.Style).ThenBy(e => e.From.Rank).ThenBy(e => e.Order))
        {
            var runs = new List<(double X, double Top, double Bottom)>();
            for (var i = 0; i < e.Route.Count - 1; i++)
            {
                var a = e.Route[i];
                var b = e.Route[i + 1];
                if (Math.Abs(a.X - b.X) > 0.5) continue;
                runs.Add((a.X, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y)));
            }

            if (runs.Count == 0) continue;
            Pt? chosen = null;
            var shift = e.Style == EdgeStyle.Loop ? -(w / 2 + 6) : 0;
            foreach (var run in runs.OrderByDescending(r => r.Bottom - r.Top))
            {
                var mid = (run.Top + run.Bottom) / 2;
                var half = Math.Max(0, (run.Bottom - run.Top) / 2 - h / 2 - 2);
                for (var d = 0.0; d <= half && chosen is null; d += 6)
                {
                    foreach (var cy in d == 0 ? new[] { mid } : new[] { mid - d, mid + d })
                    {
                        if (Free(run.X + shift, cy))
                        {
                            chosen = new Pt(run.X + shift, cy);
                            break;
                        }
                    }
                }

                if (chosen is not null) break;
            }

            if (chosen is null)
            {
                var r = runs.OrderByDescending(r => r.Bottom - r.Top).First();
                chosen = new Pt(r.X + shift, (r.Top + r.Bottom) / 2);
            }

            e.LabelAt = chosen;
            occupied.Add((chosen.Value.X - w / 2 - 4, chosen.Value.Y - h / 2 - 3, w + 8, h + 6));
        }
    }
}
