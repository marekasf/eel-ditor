namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// The layout of a directed graph in layers (after Sugiyama, as Mermaid's dagre): cycles broken, nodes ranked along the
/// direction, long edges split by invisible nodes, the order in each layer chosen to cross few edges (keeping the members
/// of a cluster together), and positions found as close as possible to the nodes each node is joined to. Used by
/// flowcharts, class, state, entity-relationship, requirement, C4 and use-case diagrams.
/// </summary>
internal sealed class GraphLayout
{
    public enum Shape { Box, Ellipse, Diamond }

    public sealed class Node
    {
        public double W, H;
        /// <summary>The centre, after <see cref="Run"/>.</summary>
        public double X, Y;
        public int Cluster = -1;
        public Shape Shape;
        internal bool Dummy;
        internal int Rank, Order;
        internal double LayerX;
    }

    public sealed class Edge
    {
        public int From, To;
        public double LabelW, LabelH;
        public int MinLen = 1;
        /// <summary>The line from <see cref="From"/> to <see cref="To"/>, ending at their outlines.</summary>
        public List<Pt> Points = [];
        public Pt Label;
        internal bool Reversed;
        internal List<int> Chain = [];
        internal int LabelNode = -1;
    }

    public sealed class Cluster
    {
        public int Parent = -1;
        public double LabelW, LabelH;
        /// <summary>The box (top left, size), after <see cref="Run"/>.</summary>
        public double X, Y, W, H;
        internal int Depth;
        public bool Empty => !double.IsFinite(X);
    }

    public List<Node> Nodes { get; } = [];
    public List<Edge> Edges { get; } = [];
    public List<Cluster> Clusters { get; } = [];
    public string Direction = "TB";
    public double NodeSep = 36, RankSep = 46, Pad = 14;

    public const int MaxNodes = 600, MaxEdges = 2000;

    private bool Horizontal => Direction is "LR" or "RL";

    public void Run()
    {
        int real = Nodes.Count;
        if (real == 0) return;
        if (Horizontal)
        {
            foreach (var n in Nodes) (n.W, n.H) = (n.H, n.W);
            foreach (var e in Edges) (e.LabelW, e.LabelH) = (e.LabelH, e.LabelW);
        }
        foreach (var c in Clusters)
        {
            int depth = 0;
            for (int p = c.Parent; p >= 0 && depth < 50; p = Clusters[p].Parent) depth++;
            c.Depth = depth;
        }

        var edges = Edges.Where(e => e.From != e.To && e.From >= 0 && e.To >= 0 && e.From < real && e.To < real).ToList();
        BreakCycles(edges, real);
        bool labels = edges.Any(e => e.LabelW > 0);
        int factor = labels ? 2 : 1;
        Rank(edges, real, factor);
        int maxRank = AddDummies(edges);
        var layers = Order(maxRank);
        Position(layers, maxRank);
        Finish(edges, real);
    }

    // ------------------------------------------------------------------ ranks

    private void BreakCycles(List<Edge> edges, int n)
    {
        var outs = new List<Edge>[n];
        for (int i = 0; i < n; i++) outs[i] = [];
        foreach (var e in edges) outs[e.From].Add(e);
        var state = new byte[n]; // 0 new, 1 on the stack, 2 done
        for (int root = 0; root < n; root++)
        {
            if (state[root] != 0) continue;
            var stack = new Stack<(int Node, int Next)>();
            stack.Push((root, 0));
            state[root] = 1;
            while (stack.Count > 0)
            {
                var (v, k) = stack.Pop();
                if (k < outs[v].Count)
                {
                    stack.Push((v, k + 1));
                    var e = outs[v][k];
                    if (state[e.To] == 1) e.Reversed = true;
                    else if (state[e.To] == 0) { state[e.To] = 1; stack.Push((e.To, 0)); }
                }
                else state[v] = 2;
            }
        }
    }

    private static (int From, int To) Directed(Edge e) => e.Reversed ? (e.To, e.From) : (e.From, e.To);

    private void Rank(List<Edge> edges, int n, int factor)
    {
        var ins = new int[n];
        var outs = new List<Edge>[n];
        var inl = new List<Edge>[n];
        for (int i = 0; i < n; i++) { outs[i] = []; inl[i] = []; }
        foreach (var e in edges)
        {
            var (u, v) = Directed(e);
            outs[u].Add(e); inl[v].Add(e); ins[v]++;
        }
        var order = new List<int>();
        var queue = new Queue<int>(Enumerable.Range(0, n).Where(i => ins[i] == 0));
        var rank = new int[n];
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            order.Add(u);
            foreach (var e in outs[u])
            {
                int v = Directed(e).To;
                rank[v] = Math.Max(rank[v], rank[u] + Math.Max(1, e.MinLen) * factor);
                if (--ins[v] == 0) queue.Enqueue(v);
            }
        }
        // Sources move down next to what they lead to.
        for (int k = order.Count - 1; k >= 0; k--)
        {
            int u = order[k];
            if (inl[u].Count == 0 && outs[u].Count > 0)
                rank[u] = outs[u].Min(e => rank[Directed(e).To] - Math.Max(1, e.MinLen) * factor);
        }
        int min = rank.Min();
        for (int i = 0; i < n; i++) Nodes[i].Rank = rank[i] - min;
    }

    private int AddDummies(List<Edge> edges)
    {
        foreach (var e in edges)
        {
            var (u, v) = Directed(e);
            e.Chain = [u];
            int ru = Nodes[u].Rank, rv = Nodes[v].Rank;
            int cluster = CommonCluster(Nodes[u].Cluster, Nodes[v].Cluster);
            int labelRank = e.LabelW > 0 ? (ru + rv) / 2 : -1;
            for (int r = ru + 1; r < rv; r++)
            {
                var d = new Node { Dummy = true, Rank = r, Cluster = cluster };
                if (r == labelRank) { d.W = e.LabelW; d.H = e.LabelH; e.LabelNode = Nodes.Count; }
                Nodes.Add(d);
                e.Chain.Add(Nodes.Count - 1);
            }
            e.Chain.Add(v);
        }
        return Nodes.Max(n => n.Rank);
    }

    private int CommonCluster(int a, int b)
    {
        var up = new HashSet<int>();
        for (int c = a, guard = 0; c >= 0 && guard < 100; c = Clusters[c].Parent, guard++) up.Add(c);
        for (int c = b, guard = 0; c >= 0 && guard < 100; c = Clusters[c].Parent, guard++) if (up.Contains(c)) return c;
        return -1;
    }

    // ------------------------------------------------------------------ order in the layers

    private List<int>[] _up = [], _down = [];

    private List<List<int>> Order(int maxRank)
    {
        int n = Nodes.Count;
        _up = new List<int>[n];
        _down = new List<int>[n];
        for (int i = 0; i < n; i++) { _up[i] = []; _down[i] = []; }
        foreach (var e in Edges)
            for (int k = 0; k + 1 < e.Chain.Count; k++) { _down[e.Chain[k]].Add(e.Chain[k + 1]); _up[e.Chain[k + 1]].Add(e.Chain[k]); }

        var layers = Enumerable.Range(0, maxRank + 1).Select(_ => new List<int>()).ToList();
        // First order: as the nodes are met going down from the sources, in the order written.
        var seen = new bool[n];
        foreach (int start in Enumerable.Range(0, n).OrderBy(i => Nodes[i].Rank))
        {
            if (seen[start]) continue;
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int v = stack.Pop();
                if (seen[v]) continue;
                seen[v] = true;
                layers[Nodes[v].Rank].Add(v);
                for (int k = _down[v].Count - 1; k >= 0; k--) if (!seen[_down[v][k]]) stack.Push(_down[v][k]);
            }
        }
        for (int r = 0; r <= maxRank; r++) { layers[r] = SortClusters(layers[r], layers[r].Select((v, i) => (v, (double)i)).ToDictionary(t => t.v, t => t.Item2)); Number(layers[r]); }

        var best = layers.Select(l => l.ToList()).ToList();
        long bestCrossings = Crossings(layers);
        int iterations = n > 300 ? 6 : 16;
        for (int it = 0; it < iterations && bestCrossings > 0; it++)
        {
            bool down = it % 2 == 0;
            for (int k = 1; k <= maxRank; k++)
            {
                int r = down ? k : maxRank - k;
                var keys = new Dictionary<int, double>();
                foreach (int v in layers[r])
                {
                    var adjacent = down ? _up[v] : _down[v];
                    keys[v] = adjacent.Count == 0 ? Nodes[v].Order : adjacent.Average(a => (double)Nodes[a].Order) + Nodes[v].Order * 1e-6;
                }
                layers[r] = SortClusters(layers[r], keys);
                Number(layers[r]);
            }
            long crossings = Crossings(layers);
            if (crossings < bestCrossings)
            {
                bestCrossings = crossings;
                best = layers.Select(l => l.ToList()).ToList();
            }
        }
        foreach (var layer in best) Number(layer);
        return best;
    }

    private void Number(List<int> layer)
    {
        for (int i = 0; i < layer.Count; i++) Nodes[layer[i]].Order = i;
    }

    /// <summary>The layer sorted by the keys, the members of each cluster kept together (a cluster's key: its members'
    /// mean).</summary>
    private List<int> SortClusters(List<int> layer, Dictionary<int, double> keys)
    {
        if (Clusters.Count == 0) return [.. layer.OrderBy(v => keys[v])];
        return Group(layer, -1, keys);
    }

    private List<int> Group(List<int> items, int cluster, Dictionary<int, double> keys)
    {
        var units = new List<(double Key, int Node, int Child, List<int>? Members)>();
        var children = new Dictionary<int, List<int>>();
        foreach (int v in items)
        {
            int child = ChildOf(Nodes[v].Cluster, cluster);
            if (child < 0) units.Add((keys[v], v, -1, null));
            else
            {
                if (!children.TryGetValue(child, out var list)) children[child] = list = [];
                list.Add(v);
            }
        }
        foreach (var (child, members) in children) units.Add((members.Average(m => keys[m]), -1, child, members));
        var result = new List<int>();
        foreach (var unit in units.OrderBy(u => u.Key))
        {
            if (unit.Members is null) result.Add(unit.Node);
            else result.AddRange(Group(unit.Members, unit.Child, keys));
        }
        return result;
    }

    /// <summary>The child of <paramref name="parent"/> that holds <paramref name="cluster"/>; -1 when the node is
    /// directly in <paramref name="parent"/>.</summary>
    private int ChildOf(int cluster, int parent)
    {
        int c = cluster, guard = 0;
        while (c >= 0 && guard++ < 100)
        {
            if (Clusters[c].Parent == parent) return c;
            c = Clusters[c].Parent;
        }
        return -1;
    }

    private long Crossings(List<List<int>> layers)
    {
        long total = 0;
        for (int r = 0; r + 1 < layers.Count; r++)
        {
            var pairs = new List<(int A, int B)>();
            foreach (int v in layers[r]) foreach (int w in _down[v]) pairs.Add((Nodes[v].Order, Nodes[w].Order));
            if (pairs.Count > 3000) continue;
            for (int i = 0; i < pairs.Count; i++)
                for (int j = i + 1; j < pairs.Count; j++)
                    if ((pairs[i].A - pairs[j].A) * (long)(pairs[i].B - pairs[j].B) < 0) total++;
        }
        return total;
    }

    // ------------------------------------------------------------------ positions

    private bool Contains(int cluster, int node)
    {
        for (int c = Nodes[node].Cluster, guard = 0; c >= 0 && guard < 100; c = Clusters[c].Parent, guard++) if (c == cluster) return true;
        return false;
    }

    private int ClusterDepth(int node) => Nodes[node].Cluster < 0 ? 0 : Clusters[Nodes[node].Cluster].Depth + 1;

    /// <summary>The distance between the centres of two neighbours in a layer.</summary>
    private double Separation(int a, int b)
    {
        Node na = Nodes[a], nb = Nodes[b];
        double gap = na.Dummy && nb.Dummy ? 12 : na.Dummy || nb.Dummy ? NodeSep / 2 : NodeSep;
        int common = CommonCluster(na.Cluster, nb.Cluster);
        int commonDepth = common < 0 ? 0 : Clusters[common].Depth + 1;
        int boundaries = ClusterDepth(a) - commonDepth + ClusterDepth(b) - commonDepth;
        double extra = boundaries * Pad;
        if (Horizontal)
        {
            // In a left-to-right graph the clusters' names take room across the layers.
            for (int c = nb.Cluster; c >= 0 && c != common; c = Clusters[c].Parent) extra += Clusters[c].LabelH;
        }
        return (na.W + nb.W) / 2 + gap + extra;
    }

    private void Position(List<List<int>> layers, int maxRank)
    {
        // Across the layers: packed first, then each node moved toward its neighbours, keeping the order.
        foreach (var layer in layers)
        {
            double x = 0;
            for (int i = 0; i < layer.Count; i++)
            {
                if (i > 0) x += Separation(layer[i - 1], layer[i]);
                Nodes[layer[i]].LayerX = x;
            }
        }
        for (int it = 0; it < 12; it++)
        {
            bool down = it % 2 == 0, both = it >= 8;
            for (int k = 0; k <= maxRank; k++)
            {
                int r = down ? k : maxRank - k;
                var layer = layers[r];
                var desired = new double[layer.Count];
                var weight = new double[layer.Count];
                for (int i = 0; i < layer.Count; i++)
                {
                    int v = layer[i];
                    IEnumerable<int> adjacent = both ? _up[v].Concat(_down[v]) : down ? _up[v] : _down[v];
                    double sum = 0, w = 0;
                    foreach (int a in adjacent)
                    {
                        double ew = Nodes[v].Dummy && Nodes[a].Dummy ? 8 : Nodes[v].Dummy || Nodes[a].Dummy ? 2 : 1;
                        sum += Nodes[a].LayerX * ew; w += ew;
                    }
                    desired[i] = w > 0 ? sum / w : Nodes[v].LayerX;
                    weight[i] = w > 0 ? w : 0.25;
                }
                Place(layer, desired, weight);
            }
        }

        KeepOutOfClusters(layers);

        // Along the layers: each layer as deep as its tallest node, with room for the clusters starting and ending there.
        bool bottomUp = Direction == "BT";
        var starting = new double[maxRank + 2];
        var ending = new double[maxRank + 2];
        for (int c = 0; c < Clusters.Count; c++)
        {
            var ranks = Enumerable.Range(0, Nodes.Count).Where(v => Contains(c, v)).Select(v => Nodes[v].Rank).ToList();
            if (ranks.Count == 0) continue;
            double label = Horizontal ? 0 : Clusters[c].LabelH + 4;
            int first = ranks.Min(), last = ranks.Max();
            if (bottomUp) { starting[first] += Pad; ending[last] += Pad + label; }
            else { starting[first] += Pad + label; ending[last] += Pad; }
        }
        double y = 0;
        for (int r = 0; r <= maxRank; r++)
        {
            var layer = layers[r];
            double h = layer.Count == 0 ? 0 : layer.Max(v => Nodes[v].H);
            if (r > 0) y += RankSep / (Edges.Any(e => e.LabelW > 0) ? 2 : 1) + ending[r - 1] + starting[r];
            foreach (int v in layer) Nodes[v].Y = y + h / 2;
            y += h;
        }
        foreach (var n in Nodes) n.X = n.LayerX;
    }

    /// <summary>Nodes of other clusters out of each cluster's box: in every layer the cluster spans, the nodes that are not
    /// its members are pushed left or right of its widest extent (deepest clusters first).</summary>
    private void KeepOutOfClusters(List<List<int>> layers)
    {
        foreach (int c in Enumerable.Range(0, Clusters.Count).OrderByDescending(c => Clusters[c].Depth))
        {
            var members = Enumerable.Range(0, Nodes.Count).Where(v => Contains(c, v)).ToList();
            if (members.Count == 0) continue;
            double left = members.Min(v => Nodes[v].LayerX - Nodes[v].W / 2), right = members.Max(v => Nodes[v].LayerX + Nodes[v].W / 2);
            int first = members.Min(v => Nodes[v].Rank), last = members.Max(v => Nodes[v].Rank);
            double center = (left + right) / 2;
            double pad = Pad * (Clusters[c].Depth + 1) + (Horizontal ? Clusters[c].LabelH + 4 : 0);
            for (int r = first; r <= last; r++)
            {
                var layer = layers[r];
                var outside = layer.Where(v => !Contains(c, v)).ToList();
                if (outside.Count == 0) continue;
                // Left of the cluster, from the nearest outwards.
                double limit = left - pad - NodeSep / 2;
                foreach (int v in outside.Where(v => Nodes[v].LayerX < center).OrderByDescending(v => Nodes[v].Order))
                {
                    var n = Nodes[v];
                    if (n.LayerX + n.W / 2 > limit) n.LayerX = limit - n.W / 2;
                    limit = n.LayerX - n.W / 2 - (n.Dummy ? 6 : NodeSep / 2);
                }
                limit = right + pad + (Horizontal ? 0 : NodeSep / 2);
                foreach (int v in outside.Where(v => Nodes[v].LayerX >= center).OrderBy(v => Nodes[v].Order))
                {
                    var n = Nodes[v];
                    if (n.LayerX - n.W / 2 < limit) n.LayerX = limit + n.W / 2;
                    limit = n.LayerX + n.W / 2 + (n.Dummy ? 6 : NodeSep / 2);
                }
            }
        }
    }

    /// <summary>Positions as near as possible to the wished ones (weighted), keeping each node's separation from the one
    /// before: blocks of touching nodes, each at the weighted mean of its members' wishes.</summary>
    private void Place(List<int> layer, double[] desired, double[] weight)
    {
        int count = layer.Count;
        if (count == 0) return;
        var offset = new double[count];
        for (int i = 1; i < count; i++) offset[i] = offset[i - 1] + Separation(layer[i - 1], layer[i]);
        var blocks = new List<(int Start, int End, double Sum, double Weight)>();
        for (int i = 0; i < count; i++)
        {
            var block = (Start: i, End: i, Sum: (desired[i] - offset[i]) * weight[i], Weight: weight[i]);
            while (blocks.Count > 0)
            {
                var prev = blocks[^1];
                if (prev.Sum / prev.Weight < block.Sum / block.Weight) break;
                blocks.RemoveAt(blocks.Count - 1);
                block = (prev.Start, block.End, prev.Sum + block.Sum, prev.Weight + block.Weight);
            }
            blocks.Add(block);
        }
        foreach (var b in blocks)
        {
            double origin = b.Sum / b.Weight;
            for (int i = b.Start; i <= b.End; i++) Nodes[layer[i]].LayerX = origin + offset[i];
        }
    }

    // ------------------------------------------------------------------ result

    private void Finish(List<Edge> edges, int real)
    {
        // Clusters: around their members, deepest first.
        foreach (var c in Clusters) { c.X = double.PositiveInfinity; c.Y = double.PositiveInfinity; c.W = double.NegativeInfinity; c.H = double.NegativeInfinity; }
        var boxes = new (double X0, double Y0, double X1, double Y1)[Clusters.Count];
        for (int c = 0; c < Clusters.Count; c++) boxes[c] = (double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        foreach (int c in Enumerable.Range(0, Clusters.Count).OrderByDescending(c => Clusters[c].Depth))
        {
            var box = boxes[c];
            for (int v = 0; v < Nodes.Count; v++)
            {
                if (Nodes[v].Cluster != c) continue;
                var n = Nodes[v];
                box = (Math.Min(box.X0, n.X - n.W / 2), Math.Min(box.Y0, n.Y - n.H / 2), Math.Max(box.X1, n.X + n.W / 2), Math.Max(box.Y1, n.Y + n.H / 2));
            }
            for (int k = 0; k < Clusters.Count; k++)
                if (Clusters[k].Parent == c && double.IsFinite(boxes[k].X0))
                    box = (Math.Min(box.X0, boxes[k].X0), Math.Min(box.Y0, boxes[k].Y0), Math.Max(box.X1, boxes[k].X1), Math.Max(box.Y1, boxes[k].Y1));
            if (!double.IsFinite(box.X0)) continue;
            var cl = Clusters[c];
            box = (box.X0 - Pad, box.Y0 - Pad, box.X1 + Pad, box.Y1 + Pad);
            // Room for the name: before the first layer, or (left to right) before the first node across.
            if (Horizontal) box.X0 -= cl.LabelH + 4;
            else if (Direction == "BT") box.Y1 += cl.LabelH + 4;
            else box.Y0 -= cl.LabelH + 4;
            double need = Horizontal ? cl.LabelW + 2 * Pad - (box.Y1 - box.Y0) : cl.LabelW + 2 * Pad - (box.X1 - box.X0);
            if (need > 0)
            {
                if (Horizontal) box = (box.X0, box.Y0 - need / 2, box.X1, box.Y1 + need / 2);
                else box = (box.X0 - need / 2, box.Y0, box.X1 + need / 2, box.Y1);
            }
            boxes[c] = box;
        }

        // Edges: through their invisible nodes, cut at the outlines.
        foreach (var e in edges)
        {
            var chain = e.Reversed ? Enumerable.Reverse(e.Chain).ToList() : e.Chain;
            var points = chain.Select(v => new Pt(Nodes[v].X, Nodes[v].Y)).ToList();
            if (e.LabelNode >= 0) e.Label = new Pt(Nodes[e.LabelNode].X, Nodes[e.LabelNode].Y);
            e.Points = points;
        }
        foreach (var e in Edges.Where(e => e.From == e.To && e.From >= 0 && e.From < real))
        {
            // A loop: out of the node's side and back in.
            var n = Nodes[e.From];
            double x = n.X + n.W / 2, y = n.Y;
            e.Points = Horizontal
                ? [new(n.X - 8, n.Y + n.H / 2), new(n.X, n.Y + n.H / 2 + 22), new(n.X + 8, n.Y + n.H / 2)]
                : [new(x, y - 8), new(x + 22, y), new(x, y + 8)];
            e.Label = Horizontal ? new(n.X, n.Y + n.H / 2 + 22 + e.LabelW / 2) : new(x + 26 + e.LabelW / 2, y);
        }

        // To the requested direction.
        Pt T(Pt p) => Direction switch { "BT" => new(p.X, -p.Y), "LR" => new(p.Y, p.X), "RL" => new(-p.Y, p.X), _ => p };
        foreach (var n in Nodes)
        {
            var p = T(new Pt(n.X, n.Y));
            (n.X, n.Y) = (p.X, p.Y);
            if (Horizontal) (n.W, n.H) = (n.H, n.W);
        }
        foreach (var e in Edges)
        {
            e.Points = e.Points.Select(T).ToList();
            e.Label = T(e.Label);
            if (Horizontal) (e.LabelW, e.LabelH) = (e.LabelH, e.LabelW);
        }
        for (int c = 0; c < Clusters.Count; c++)
        {
            var b = boxes[c];
            if (!double.IsFinite(b.X0)) { Clusters[c].X = double.NaN; continue; }
            Pt a = T(new Pt(b.X0, b.Y0)), z = T(new Pt(b.X1, b.Y1));
            Clusters[c].X = Math.Min(a.X, z.X); Clusters[c].Y = Math.Min(a.Y, z.Y);
            Clusters[c].W = Math.Abs(z.X - a.X); Clusters[c].H = Math.Abs(z.Y - a.Y);
        }
        foreach (var e in edges)
        {
            if (e.Points.Count < 2) continue;
            var from = Nodes[e.From];
            var to = Nodes[e.To];
            // Lines between two layers that are not straight below one another leave and enter vertically first.
            e.Points[0] = Clip(from, e.Points[1]);
            e.Points[^1] = Clip(to, e.Points[^2]);
        }
        Nodes.RemoveRange(real, Nodes.Count - real);
    }

    /// <summary>Where the line from the node's centre toward <paramref name="toward"/> leaves its outline.</summary>
    public static Pt Clip(Node n, Pt toward)
    {
        Pt c = new(n.X, n.Y), d = toward - c;
        if (d.Length < 1e-6) return c;
        double hw = Math.Max(1, n.W / 2), hh = Math.Max(1, n.H / 2);
        double t = n.Shape switch
        {
            Shape.Ellipse => 1 / Math.Sqrt(d.X * d.X / (hw * hw) + d.Y * d.Y / (hh * hh)),
            Shape.Diamond => 1 / (Math.Abs(d.X) / hw + Math.Abs(d.Y) / hh),
            _ => Math.Min(Math.Abs(d.X) < 1e-9 ? double.MaxValue : hw / Math.Abs(d.X), Math.Abs(d.Y) < 1e-9 ? double.MaxValue : hh / Math.Abs(d.Y)),
        };
        return c + d * Math.Min(1, t);
    }
}
