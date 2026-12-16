using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// Flowcharts (<c>flowchart</c>, <c>graph</c>), and the diagrams written the same way: swimlanes (<c>swimlane-beta</c>, the
/// top subgraphs as lanes) and agent flows (<c>agentflow</c>, <c>flow … end</c> as containers). Nodes with their shapes,
/// links (arrows, open, dotted, thick, invisible, circle and cross ends, labels, longer links), chains and <c>&amp;</c>,
/// subgraphs (nested), <c>classDef</c>/<c>class</c>/<c>:::</c>, <c>style</c> and <c>linkStyle</c>. Laid out by
/// <see cref="GraphLayout"/>.
/// </summary>
internal static class Flowchart
{
    internal sealed class FNode
    {
        public required string Id;
        public string Text = "";
        public bool HasText;
        public NodeShape Shape = NodeShape.Rect;
        public int Cluster = -1;
        public List<string> Classes = [];
        public Dictionary<string, string> Style = [];
    }

    internal sealed class FEdge
    {
        public required string From, To;
        public string Text = "";
        public Marker Start, End;
        public int Kind; // 0 normal, 1 thick, 2 dotted, 3 invisible
        public int Length = 1;
        public Dictionary<string, string> Style = [];
    }

    internal sealed class FCluster
    {
        public required string Id;
        public string Title = "";
        public int Parent = -1;
        public List<string> Classes = [];
        public Dictionary<string, string> Style = [];
    }

    internal sealed class Graph
    {
        public string Direction = "TB";
        public List<FNode> Nodes = [];
        public Dictionary<string, FNode> ById = new(StringComparer.Ordinal);
        public List<FEdge> Edges = [];
        public List<FCluster> Clusters = [];
        public Dictionary<string, Dictionary<string, string>> ClassDefs = new(StringComparer.Ordinal);
        public bool Full;
    }

    public static string? Render(DiagramInput input)
    {
        var g = Parse(input);
        if (g.Nodes.Count == 0) return null;
        return Draw(g, input, input.Keyword.StartsWith("swimlane", StringComparison.OrdinalIgnoreCase) ? "flowchart swimlane" : "flowchart");
    }

    public static string Direction(string header)
    {
        string d = header.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant() ?? "";
        return d switch { "TD" or "TB" or "V" => "TB", "BT" or "^" => "BT", "LR" or ">" => "LR", "RL" or "<" => "RL", _ => "TB" };
    }

    internal static Graph Parse(DiagramInput input)
    {
        var g = new Graph { Direction = Direction(input.Header) };
        var stack = new Stack<int>();
        bool agentflow = input.Keyword.StartsWith("agentflow", StringComparison.OrdinalIgnoreCase);
        foreach (var s in DiagramInput.SplitSemicolons(input.Lines))
        {
            string t = s.Text;
            var sub = Regex.Match(t, agentflow ? @"^(subgraph|flow)\b\s*(?<rest>.*)$" : @"^subgraph\b\s*(?<rest>.*)$");
            if (sub.Success)
            {
                string rest = sub.Groups["rest"].Value.Trim();
                var m = Regex.Match(rest, @"^(?<id>[^\s\[""]+)\s*\[(?<title>.*)\]$");
                string id, title;
                if (m.Success) { id = m.Groups["id"].Value; title = Txt.Label(m.Groups["title"].Value); }
                else if (rest.StartsWith('"')) { title = Txt.Label(rest); id = "subgraph" + g.Clusters.Count; }
                else if (rest.Length == 0) { id = title = "subgraph" + g.Clusters.Count; title = ""; }
                else { id = rest.Split(' ')[0]; title = Txt.Label(rest); }
                g.Clusters.Add(new FCluster { Id = id, Title = title, Parent = stack.Count > 0 ? stack.Peek() : -1 });
                stack.Push(g.Clusters.Count - 1);
                continue;
            }
            if (t == "end")
            {
                if (stack.Count > 0) stack.Pop(); else input.Unknown(s);
                continue;
            }
            if (Regex.IsMatch(t, @"^direction\s+\w+$") || Regex.IsMatch(t, @"^(click|call|href)\s")) continue;
            var classDef = Regex.Match(t, @"^classDef\s+(?<names>[^\s]+)\s+(?<props>.+)$");
            if (classDef.Success)
            {
                var props = Props(classDef.Groups["props"].Value);
                foreach (var name in classDef.Groups["names"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries)) g.ClassDefs[name] = props;
                continue;
            }
            var cls = Regex.Match(t, @"^class\s+(?<ids>[^\s]+)\s+(?<name>[^\s;]+)$");
            if (cls.Success)
            {
                foreach (var id in cls.Groups["ids"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (g.ById.TryGetValue(id, out var node)) node.Classes.Add(cls.Groups["name"].Value);
                    else if (g.Clusters.FirstOrDefault(c => c.Id == id) is { } cluster) cluster.Classes.Add(cls.Groups["name"].Value);
                    else Get(g, id, stack, input, s)?.Classes.Add(cls.Groups["name"].Value);
                }
                continue;
            }
            var style = Regex.Match(t, @"^style\s+(?<id>[^\s]+)\s+(?<props>.+)$");
            if (style.Success)
            {
                string id = style.Groups["id"].Value;
                var props = Props(style.Groups["props"].Value);
                if (g.Clusters.FirstOrDefault(c => c.Id == id) is { } cluster) foreach (var p in props) cluster.Style[p.Key] = p.Value;
                else if (Get(g, id, stack, input, s) is { } node) foreach (var p in props) node.Style[p.Key] = p.Value;
                continue;
            }
            var linkStyle = Regex.Match(t, @"^linkStyle\s+(?<which>[^\s]+)\s+(?<props>.+)$");
            if (linkStyle.Success)
            {
                var props = Props(linkStyle.Groups["props"].Value);
                var which = linkStyle.Groups["which"].Value;
                IEnumerable<int> indices = which == "default" ? Enumerable.Range(0, int.MaxValue)
                    : which.Split(',').Select(w => int.TryParse(w, out int k) ? k : -1).Where(k => k >= 0);
                _pendingLinkStyles.Add((indices, props, which == "default"));
                continue;
            }
            if (!Chain(g, t, stack, input, s, agentflow)) input.Unknown(s);
        }
        // Link styles apply to the links by number, whatever their place.
        foreach (var (indices, props, all) in _pendingLinkStyles)
        {
            if (all) foreach (var e in g.Edges) foreach (var p in props) e.Style.TryAdd(p.Key, p.Value);
            else foreach (int k in indices) if (k < g.Edges.Count) foreach (var p in props) g.Edges[k].Style[p.Key] = p.Value;
        }
        _pendingLinkStyles.Clear();
        return g;
    }

    [ThreadStatic] private static List<(IEnumerable<int>, Dictionary<string, string>, bool)>? t_linkStyles;
    private static List<(IEnumerable<int> Indices, Dictionary<string, string> Props, bool All)> _pendingLinkStyles => t_linkStyles ??= [];

    internal static Dictionary<string, string> Props(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.TrimEnd(';').Split(','))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            result[part[..colon].Trim()] = part[(colon + 1)..].Trim().Replace("\\,", ",");
        }
        return result;
    }

    private static FNode? Get(Graph g, string id, Stack<int> stack, DiagramInput input, Stmt s)
    {
        if (!g.ById.TryGetValue(id, out var node))
        {
            if (g.Nodes.Count >= GraphLayout.MaxNodes)
            {
                if (!g.Full) input.TooLarge(s, GraphLayout.MaxNodes);
                g.Full = true;
                return null;
            }
            node = new FNode { Id = id, Text = id };
            g.Nodes.Add(node);
            g.ById[id] = node;
        }
        if (stack.Count > 0 && node.Cluster < 0 && !g.Clusters.Any(c => c.Id == id)) node.Cluster = stack.Peek();
        return node;
    }

    private static readonly (string Open, string Close, NodeShape Shape)[] Brackets =
    [
        ("(((", ")))", NodeShape.DoubleCircle), ("([", "])", NodeShape.Stadium), ("[[", "]]", NodeShape.Subroutine),
        ("[(", ")]", NodeShape.Cylinder), ("((", "))", NodeShape.Circle), ("{{", "}}", NodeShape.Hexagon),
        ("[/", "/]", NodeShape.LeanRight), ("[\\", "\\]", NodeShape.LeanLeft), ("[/", "\\]", NodeShape.TrapBottom),
        ("[\\", "/]", NodeShape.TrapTop), (">", "]", NodeShape.Asymmetric), ("[", "]", NodeShape.Rect), ("(", ")", NodeShape.Rounded),
        ("{", "}", NodeShape.Diamond),
    ];

    private static readonly Regex LinkPlain = new(@"\G\s*(?:[\w-]+@)?(?<s>[<ox](?=[-=.]))?(?<l>-{2,}|={2,}|-\.+-|~{3,})(?<e>>|[ox](?=[\s|]|$))?(?:\s*\|(?<t>[^|]*)\|)?", RegexOptions.Compiled);
    private static readonly Regex LinkText = new(@"\G\s*(?:[\w-]+@)?(?<s>[<ox](?=[-=.]))?(?<a>--|==|-\.)(?![->=.])\s*(?<t>.+?)\s*(?<l>-{2,}|={2,}|\.+-)(?<e>>|[ox](?=[\s|]|$))?", RegexOptions.Compiled);

    /// <summary>A line of nodes and links: <c>A --> B &amp; C -- text --> D</c>.</summary>
    private static bool Chain(Graph g, string t, Stack<int> stack, DiagramInput input, Stmt s, bool agentflow)
    {
        int k = 0;
        var previous = Group(g, t, ref k, stack, input, s);
        if (previous is null) return false;
        while (true)
        {
            while (k < t.Length && char.IsWhiteSpace(t[k])) k++;
            if (k >= t.Length) return true;
            var link = Link(t, ref k);
            if (link is null) return false;
            var next = Group(g, t, ref k, stack, input, s);
            if (next is null) return false;
            foreach (var a in previous)
                foreach (var b in next)
                {
                    if (g.Edges.Count >= GraphLayout.MaxEdges)
                    {
                        if (!g.Full) input.TooLarge(s, GraphLayout.MaxEdges);
                        g.Full = true;
                        continue;
                    }
                    g.Edges.Add(new FEdge { From = a.Id, To = b.Id, Text = link.Text, Start = link.Start, End = link.End, Kind = link.Kind, Length = link.Length });
                }
            previous = next;
        }
    }

    private static FEdge? Link(string t, ref int k)
    {
        var m = LinkPlain.Match(t, k);
        bool plain = m.Success && (m.Groups["e"].Success || m.Groups["l"].Value.Length >= 3 || m.Groups["l"].Value.StartsWith("-."));
        if (!plain)
        {
            m = LinkText.Match(t, k);
            if (!m.Success) return null;
            string a = m.Groups["a"].Value, l = m.Groups["l"].Value;
            bool matches = a == "--" ? l.StartsWith('-') : a == "==" ? l.StartsWith('=') : l.StartsWith('.');
            if (!matches) return null;
        }
        k = m.Index + m.Length;
        string body = m.Groups["l"].Value;
        var edge = new FEdge { From = "", To = "", Text = Txt.Label(m.Groups["t"].Value) };
        edge.Kind = body.StartsWith('~') ? 3 : body.Contains('=') ? 1 : body.Contains('.') ? 2 : 0;
        int length = body.Count(c => c is '-' or '=' or '.');
        edge.Length = Math.Clamp(plain ? (m.Groups["e"].Success ? length - 1 : length - 2) : length - 1, 1, 10);
        if (edge.Kind == 2) edge.Length = Math.Clamp(body.Count(c => c == '.'), 1, 10);
        edge.End = EndMarker(m.Groups["e"].Value);
        edge.Start = EndMarker(m.Groups["s"].Value switch { "<" => ">", var v => v });
        return edge;
    }

    private static Marker EndMarker(string c) => c switch { ">" => Marker.Arrow, "o" => Marker.Circle, "x" => Marker.Cross, _ => Marker.None };

    private static List<FNode>? Group(Graph g, string t, ref int k, Stack<int> stack, DiagramInput input, Stmt s)
    {
        var nodes = new List<FNode>();
        while (true)
        {
            while (k < t.Length && char.IsWhiteSpace(t[k])) k++;
            var node = Node(g, t, ref k, stack, input, s);
            if (node is null) return null;
            nodes.Add(node);
            int save = k;
            while (k < t.Length && char.IsWhiteSpace(t[k])) k++;
            if (k < t.Length && t[k] == '&') { k++; continue; }
            k = save;
            return nodes;
        }
    }

    private static FNode? Node(Graph g, string t, ref int k, Stack<int> stack, DiagramInput input, Stmt s)
    {
        int start = k;
        while (k < t.Length)
        {
            char c = t[k];
            if (char.IsWhiteSpace(c) || "[](){}|&;\"@<>:".Contains(c)) break;
            if ((c == '-' || c == '=' || c == '.' || c == '~') && k + 1 < t.Length && (t[k + 1] is '-' or '=' or '.' or '~' or '>')) break;
            if ((c == 'o' || c == 'x') && k > start && k + 1 < t.Length && t[k + 1] is '-' or '=' && k + 2 < t.Length && t[k + 2] is '-' or '=' or '.') break;
            k++;
        }
        // "A>text]" is an asymmetric node; a lone ">" belongs to a link.
        if (k == start) return null;
        string id = t[start..k];
        var node = Get(g, id, stack, input, s);
        if (node is null) { k = t.Length; return new FNode { Id = id }; }
        foreach (var (open, close, shape) in Brackets)
        {
            if (string.CompareOrdinal(t, k, open, 0, open.Length) != 0) continue;
            int textStart = k + open.Length;
            int end;
            if (textStart < t.Length && t[textStart] == '"')
            {
                int q = t.IndexOf('"', textStart + 1);
                if (q < 0) continue;
                end = string.CompareOrdinal(t, q + 1, close, 0, close.Length) == 0 ? q + 1 : -1;
                if (end < 0) continue;
            }
            else
            {
                end = t.IndexOf(close, textStart, StringComparison.Ordinal);
                if (end < 0) continue;
                // "[/text\]" against "[/text/]": the closer that comes first decides.
                if (open is "[/" or "[\\")
                {
                    int other = t.IndexOf(close == "/]" ? "\\]" : close == "\\]" ? "/]" : close, textStart, StringComparison.Ordinal);
                    if (other >= 0 && other < end) continue;
                }
            }
            node.Text = Txt.Label(t[textStart..end]);
            node.HasText = true;
            node.Shape = shape;
            k = end + close.Length;
            break;
        }
        if (k + 1 < t.Length && t[k] == '@' && t[k + 1] == '{')
        {
            int close = t.IndexOf('}', k);
            if (close < 0) return null;
            var props = Meta(t[(k + 2)..close]);
            if (props.TryGetValue("shape", out var shapeName) && Shapes.Named(shapeName) is { } named) node.Shape = named;
            if (props.TryGetValue("label", out var label)) { node.Text = Txt.Label(label); node.HasText = true; }
            k = close + 1;
        }
        if (string.CompareOrdinal(t, k, ":::", 0, 3) == 0)
        {
            int e = k + 3;
            while (e < t.Length && !char.IsWhiteSpace(t[e]) && t[e] is not '&' and not '-' and not '=' and not '.' and not '~') e++;
            node.Classes.Add(t[(k + 3)..e]);
            k = e;
        }
        return node;
    }

    /// <summary>The pairs of <c>@{ shape: rect, label: "…" }</c>.</summary>
    internal static Dictionary<string, string> Meta(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text, @"[""']?(?<k>[\w-]+)[""']?\s*:\s*(?<v>""[^""]*""|'[^']*'|[^,]*)"))
            result[m.Groups["k"].Value] = m.Groups["v"].Value.Trim().Trim('"', '\'');
        return result;
    }

    // ------------------------------------------------------------------ drawing

    internal static string Draw(Graph g, DiagramInput input, string type)
    {
        // Links to a subgraph go to its first node.
        var clusterIds = g.Clusters.Select((c, i) => (c.Id, i)).GroupBy(c => c.Id).ToDictionary(x => x.Key, x => x.First().i);
        string Resolve(string id)
        {
            if (!clusterIds.TryGetValue(id, out int c)) return id;
            var member = g.Nodes.FirstOrDefault(n => n.Id != id && In(g, n.Cluster, c));
            return member?.Id ?? id;
        }
        var cutAt = g.Edges.Select(e => (From: clusterIds.TryGetValue(e.From, out int a) && !g.ById.GetValueOrDefault(e.From)!.HasText ? a : -1,
            To: clusterIds.TryGetValue(e.To, out int b) && !g.ById.GetValueOrDefault(e.To)!.HasText ? b : -1)).ToList();
        foreach (var e in g.Edges) { e.From = Resolve(e.From); e.To = Resolve(e.To); }
        var used = new HashSet<string>(g.Edges.SelectMany(e => new[] { e.From, e.To }));
        g.Nodes.RemoveAll(n => clusterIds.ContainsKey(n.Id) && !n.HasText && !used.Contains(n.Id) || clusterIds.ContainsKey(n.Id) && !n.HasText && g.Nodes.Any(m => m.Id != n.Id && In(g, m.Cluster, clusterIds[n.Id])));
        if (g.Nodes.Count == 0) return new Svg().Finish(type, input.Label, input.AccDescr);

        var layout = new GraphLayout { Direction = g.Direction };
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var labels = new List<List<string>>();
        foreach (var n in g.Nodes)
        {
            var lines = n.Shape is NodeShape.SmallCircle or NodeShape.FilledCircle or NodeShape.Bullseye or NodeShape.ForkBar ? [] : Txt.Wrap(n.Text, 220);
            labels.Add(lines);
            var (w, h) = Shapes.Size(n.Shape, Txt.Width(lines), lines.Count == 0 ? 0 : Svg.LinesHeight(lines.Count));
            index[n.Id] = layout.Nodes.Count;
            layout.Nodes.Add(new GraphLayout.Node { W = w, H = h, Cluster = n.Cluster, Shape = Shapes.Outline(n.Shape) });
        }
        foreach (var c in g.Clusters)
            layout.Clusters.Add(new GraphLayout.Cluster { Parent = c.Parent, LabelW = c.Title.Length > 0 ? Txt.Width(c.Title, 13, true) : 0, LabelH = c.Title.Length > 0 ? 18 : 0 });
        var edgeLabels = new List<List<string>>();
        foreach (var e in g.Edges)
        {
            var lines = e.Text.Length > 0 ? Txt.Wrap(e.Text, 160, 12) : [];
            edgeLabels.Add(lines);
            layout.Edges.Add(new GraphLayout.Edge
            {
                From = index.GetValueOrDefault(e.From, -1), To = index.GetValueOrDefault(e.To, -1), MinLen = e.Length,
                LabelW = lines.Count > 0 ? Txt.Width(lines, 12) + 10 : 0, LabelH = lines.Count > 0 ? Svg.LinesHeight(lines.Count, 12) + 6 : 0,
            });
        }
        layout.Run();

        var svg = new Svg();
        // Subgraphs, outermost first.
        for (int c = 0; c < g.Clusters.Count; c++)
        {
            var box = layout.Clusters[c];
            if (box.Empty) continue;
            var cluster = g.Clusters[c];
            var style = StyleOf(g, cluster.Classes, cluster.Style);
            bool lane = type.Contains("swimlane") && cluster.Parent < 0;
            svg.Rect(box.X, box.Y, box.W, box.H, Pal.User(style.GetValueOrDefault("fill")) ?? (lane ? Pal.Band : Pal.ClusterFill),
                Pal.User(style.GetValueOrDefault("stroke")) ?? Pal.Grid, 1, lane ? 0 : 4, cls: "cluster");
            if (cluster.Title.Length > 0)
                svg.Text(box.X + box.W / 2, box.Y + 18, Txt.Fit(cluster.Title, box.W - 8, 13, true), "middle", Pal.User(style.GetValueOrDefault("color")) ?? Pal.Ink, bold: true);
        }
        for (int i = 0; i < g.Edges.Count; i++)
        {
            var e = g.Edges[i];
            var le = layout.Edges[i];
            if (e.Kind == 3 || le.Points.Count < 2) continue;
            if (cutAt[i].To >= 0 && layout.Clusters[cutAt[i].To] is { Empty: false } to) le.Points = Shapes.CutAtBox(le.Points, to.X, to.Y, to.W, to.H, true);
            if (cutAt[i].From >= 0 && layout.Clusters[cutAt[i].From] is { Empty: false } from) le.Points = Shapes.CutAtBox(le.Points, from.X, from.Y, from.W, from.H, false);
            string stroke = Pal.User(e.Style.GetValueOrDefault("stroke")) ?? Pal.Dim;
            double width = e.Kind == 1 ? 3 : Number(e.Style.GetValueOrDefault("stroke-width"), 1.4);
            string? dash = e.Kind == 2 ? "4 3" : e.Style.GetValueOrDefault("stroke-dasharray") is { } d && Regex.IsMatch(d, @"^[\d.\s,]+$") ? d : null;
            var at = le.LabelW > 0 && le.Label != default ? le.Label : Shapes.Middle(le.Points);
            Shapes.Edge(svg, le.Points, stroke, width, dash, e.Start, e.End, edgeLabels[i], at, Pal.User(e.Style.GetValueOrDefault("color")) ?? Pal.Ink);
        }
        for (int i = 0; i < g.Nodes.Count; i++)
        {
            var n = g.Nodes[i];
            var ln = layout.Nodes[i];
            var style = StyleOf(g, n.Classes, n.Style);
            string fill = Pal.User(style.GetValueOrDefault("fill")) ?? Pal.AccentSoft;
            string stroke = Pal.User(style.GetValueOrDefault("stroke")) ?? Pal.Accent;
            double width = Number(style.GetValueOrDefault("stroke-width"), 1.3);
            string? dash = style.GetValueOrDefault("stroke-dasharray") is { } d && Regex.IsMatch(d, @"^[\d.\s,]+$") ? d : null;
            Shapes.Draw(svg, n.Shape, ln.X, ln.Y, ln.W, ln.H, fill, stroke, width, dash);
            if (labels[i].Count > 0)
                svg.Lines(ln.X, ln.Y + (n.Shape == NodeShape.Cylinder ? 4 : 0), labels[i], fill: Pal.User(style.GetValueOrDefault("color")) ?? Pal.Ink,
                    bold: style.GetValueOrDefault("font-weight") is "bold" or "700");
        }
        svg.Title(input.Title);
        return svg.Finish(type, input.Label, input.AccDescr);
    }

    private static bool In(Graph g, int cluster, int ancestor)
    {
        for (int c = cluster, guard = 0; c >= 0 && guard < 100; c = g.Clusters[c].Parent, guard++) if (c == ancestor) return true;
        return false;
    }

    private static Dictionary<string, string> StyleOf(Graph g, List<string> classes, Dictionary<string, string> own)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (g.ClassDefs.TryGetValue("default", out var d)) foreach (var p in d) result[p.Key] = p.Value;
        foreach (var c in classes) if (g.ClassDefs.TryGetValue(c, out var props)) foreach (var p in props) result[p.Key] = p.Value;
        foreach (var p in own) result[p.Key] = p.Value;
        return result;
    }

    internal static double Number(string? text, double fallback) =>
        double.TryParse(text?.Replace("px", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
            && v is >= 0 and <= 20 ? v : fallback;
}
