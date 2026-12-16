using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// State diagrams (<c>stateDiagram</c>, <c>stateDiagram-v2</c>): states with descriptions, start and end (<c>[*]</c>, one of
/// each in every composite state), transitions with labels, composite states (nested), <c>&lt;&lt;fork&gt;&gt;</c>,
/// <c>&lt;&lt;join&gt;&gt;</c> and <c>&lt;&lt;choice&gt;&gt;</c>, notes, concurrency (<c>--</c>), <c>direction</c> and
/// <c>classDef</c>/<c>class</c>/<c>:::</c>.
/// </summary>
internal static class StateDiagram
{
    private sealed class State
    {
        public required string Id;
        public string Label = "";
        public List<string> Description = [];
        public NodeShape Shape = NodeShape.Rounded;
        public int Cluster = -1;
        public bool Note;
        public List<string> Classes = [];
    }

    public static string? Render(DiagramInput input)
    {
        var states = new List<State>();
        var byId = new Dictionary<string, State>(StringComparer.Ordinal);
        var clusters = new List<(string Id, string Label, int Parent)>();
        var edges = new List<(string From, string To, string Label, bool Dashed)>();
        var classDefs = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var stack = new Stack<int>();
        string direction = "TB";
        bool full = false;

        int Scope() => stack.Count > 0 ? stack.Peek() : -1;

        State? Get(string raw, Stmt s, bool asTarget = false)
        {
            string id = raw.Trim();
            var classes = new List<string>();
            int k = id.IndexOf(":::", StringComparison.Ordinal);
            if (k > 0) { classes.Add(id[(k + 3)..].Trim()); id = id[..k].Trim(); }
            if (id == "[*]") id = $"[*]{(asTarget ? "end" : "start")}:{Scope()}";
            if (!byId.TryGetValue(id, out var st))
            {
                if (states.Count >= GraphLayout.MaxNodes)
                {
                    if (!full) input.TooLarge(s, GraphLayout.MaxNodes);
                    full = true;
                    return null;
                }
                st = new State { Id = id, Label = id, Cluster = Scope() };
                if (id.StartsWith("[*]start", StringComparison.Ordinal)) { st.Shape = NodeShape.SmallCircle; st.Label = ""; }
                else if (id.StartsWith("[*]end", StringComparison.Ordinal)) { st.Shape = NodeShape.Bullseye; st.Label = ""; }
                states.Add(st);
                byId[id] = st;
            }
            st.Classes.AddRange(classes);
            return st;
        }

        var lines = input.Lines;
        for (int i = 0; i < lines.Count; i++)
        {
            var s = lines[i];
            string t = s.Text;
            Match m;
            if ((m = Regex.Match(t, @"^direction\s+(TB|TD|BT|LR|RL)$")).Success) { if (stack.Count == 0) direction = Flowchart.Direction(m.Groups[1].Value); continue; }
            if ((m = Regex.Match(t, @"^state\s+(?:""(?<label>[^""]*)""\s+as\s+)?(?<id>[^\s{:<]+)\s*(?:<<(?<kind>\w+)>>)?\s*(?<brace>\{)?$")).Success)
            {
                string id = m.Groups["id"].Value;
                if (m.Groups["brace"].Success)
                {
                    clusters.Add((id, m.Groups["label"].Success ? Txt.Label(m.Groups["label"].Value) : id, Scope()));
                    stack.Push(clusters.Count - 1);
                    continue;
                }
                if (Get(id, s) is not { } st) continue;
                if (m.Groups["label"].Success) st.Label = Txt.Label(m.Groups["label"].Value);
                switch (m.Groups["kind"].Value.ToLowerInvariant())
                {
                    case "fork" or "join": st.Shape = NodeShape.ForkBar; st.Label = ""; break;
                    case "choice": st.Shape = NodeShape.Diamond; st.Label = ""; break;
                }
                continue;
            }
            if ((m = Regex.Match(t, @"^state\s+(?<id>[^\s:]+)\s*:\s*(?<desc>.*)$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is { } st) st.Description.Add(Txt.Label(m.Groups["desc"].Value));
                continue;
            }
            if (t == "}")
            {
                if (stack.Count > 0) stack.Pop(); else input.Unknown(s);
                continue;
            }
            if (t == "--") continue;
            if ((m = Regex.Match(t, @"^note\s+(?<place>left of|right of)\s+(?<id>[^\s:]+)\s*(?::\s*(?<text>.*))?$", RegexOptions.IgnoreCase)).Success)
            {
                string text = m.Groups["text"].Value;
                if (!m.Groups["text"].Success)
                {
                    var parts = new List<string>();
                    while (++i < lines.Count && !Regex.IsMatch(lines[i].Text, @"^end\s*note$", RegexOptions.IgnoreCase)) parts.Add(lines[i].Text);
                    text = string.Join("<br>", parts);
                }
                if (Get(m.Groups["id"].Value, s) is not { } target) continue;
                if (states.Count >= GraphLayout.MaxNodes) continue;
                var note = new State { Id = "\0note" + states.Count, Label = Txt.Label(text), Note = true, Cluster = target.Cluster, Shape = NodeShape.Rect };
                states.Add(note);
                byId[note.Id] = note;
                bool left = m.Groups["place"].Value.StartsWith("left", StringComparison.OrdinalIgnoreCase);
                edges.Add(left ? (note.Id, target.Id, "", true) : (target.Id, note.Id, "", true));
                continue;
            }
            if ((m = Regex.Match(t, @"^classDef\s+(?<names>\S+)\s+(?<props>.+)$")).Success)
            {
                var props = Flowchart.Props(m.Groups["props"].Value);
                foreach (var name in m.Groups["names"].Value.Split(',')) classDefs[name] = props;
                continue;
            }
            if ((m = Regex.Match(t, @"^class\s+(?<ids>\S+)\s+(?<name>\S+)$")).Success)
            {
                foreach (var id in m.Groups["ids"].Value.Split(',')) if (Get(id, s) is { } st) st.Classes.Add(m.Groups["name"].Value);
                continue;
            }
            if (Regex.IsMatch(t, @"^(style|click)\s")) continue;
            if ((m = Regex.Match(t, @"^(?<a>\S+?)\s*-->\s*(?<b>[^:]+?)\s*(?::\s*(?<label>.*))?$")).Success)
            {
                var a = Get(m.Groups["a"].Value, s);
                var b = Get(m.Groups["b"].Value, s, asTarget: true);
                if (a is null || b is null) continue;
                if (edges.Count >= GraphLayout.MaxEdges) { input.TooLarge(s, GraphLayout.MaxEdges); continue; }
                edges.Add((a.Id, b.Id, Txt.Label(m.Groups["label"].Value), false));
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<id>[^\s:]+)\s*:\s*(?<desc>.*)$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is { } st) st.Description.Add(Txt.Label(m.Groups["desc"].Value));
                continue;
            }
            if (Regex.IsMatch(t, @"^[^\s:{}]+$")) { Get(t, s); continue; }
            input.Unknown(s);
        }

        // A transition to or from a composite state goes to its start, or from its end (or its first state).
        var clusterIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int c = 0; c < clusters.Count; c++) clusterIndex.TryAdd(clusters[c].Id, c);
        bool Inside(int cluster, int ancestor)
        {
            for (int c = cluster, g = 0; c >= 0 && g < 100; c = clusters[c].Parent, g++) if (c == ancestor) return true;
            return false;
        }
        string Resolve(string id, bool target)
        {
            if (!clusterIndex.TryGetValue(id, out int c)) return id;
            var inside = states.Where(st => st.Id != id && Inside(st.Cluster, c)).ToList();
            string preferred = target ? $"[*]start:{c}" : $"[*]end:{c}";
            if (byId.ContainsKey(preferred)) return preferred;
            return (target ? inside.FirstOrDefault() : inside.LastOrDefault(st => !st.Id.StartsWith("[*]", StringComparison.Ordinal)) ?? inside.LastOrDefault())?.Id ?? id;
        }
        // Lines to and from a composite state end at its box.
        var cutAt = edges.Select(e => (From: clusterIndex.TryGetValue(e.From, out int a) ? a : -1, To: clusterIndex.TryGetValue(e.To, out int b) ? b : -1)).ToList();
        edges = edges.Select(e => (Resolve(e.From, false), Resolve(e.To, true), e.Label, e.Dashed)).ToList();
        var used = new HashSet<string>(edges.SelectMany(e => new[] { e.From, e.To }));
        states.RemoveAll(st => clusterIndex.ContainsKey(st.Id) && st.Description.Count == 0 && (!used.Contains(st.Id) || states.Any(o => o != st && Inside(o.Cluster, clusterIndex[st.Id]))));
        if (states.Count == 0) return null;

        bool horizontal = direction is "LR" or "RL";
        var layout = new GraphLayout { Direction = direction };
        var index = states.Select((st, k) => (st.Id, k)).ToDictionary(x => x.Id, x => x.k);
        var texts = new List<(List<string> Head, List<string> Desc)>();
        foreach (var st in states)
        {
            var head = st.Label.Length > 0 ? Txt.Wrap(st.Label, 200, st.Note ? 12 : 13) : [];
            var desc = st.Description.SelectMany(d => Txt.Wrap(d, 220, 12)).ToList();
            texts.Add((head, desc));
            double w, h;
            if (st.Shape is NodeShape.SmallCircle or NodeShape.Bullseye) (w, h) = Shapes.Size(st.Shape, 0, 0);
            else if (st.Shape == NodeShape.ForkBar) (w, h) = horizontal ? (8, 70) : (70, 8);
            else if (st.Shape == NodeShape.Diamond) (w, h) = (28, 28);
            else
            {
                w = Math.Max(Txt.Width(head, 13, !st.Note), Txt.Width(desc, 12)) + 24;
                h = Svg.LinesHeight(head.Count, 13) + 14 + (desc.Count > 0 ? Svg.LinesHeight(desc.Count, 12) + 10 : 0);
                w = Math.Max(st.Note ? 40 : 70, w);
            }
            layout.Nodes.Add(new GraphLayout.Node { W = w, H = h, Cluster = st.Cluster, Shape = Shapes.Outline(st.Shape) });
        }
        foreach (var (_, label, parent) in clusters)
            layout.Clusters.Add(new GraphLayout.Cluster { Parent = parent, LabelW = Txt.Width(label, 13, true), LabelH = 18 });
        var labels = new List<List<string>>();
        foreach (var (from, to, label, _) in edges)
        {
            var wrapped = label.Length > 0 ? Txt.Wrap(label, 160, 12) : [];
            labels.Add(wrapped);
            layout.Edges.Add(new GraphLayout.Edge
            {
                From = index.GetValueOrDefault(from, -1), To = index.GetValueOrDefault(to, -1),
                LabelW = wrapped.Count > 0 ? Txt.Width(wrapped, 12) + 10 : 0, LabelH = wrapped.Count > 0 ? Svg.LinesHeight(wrapped.Count, 12) + 6 : 0,
            });
        }
        layout.Run();

        var svg = new Svg();
        for (int c = 0; c < clusters.Count; c++)
        {
            var box = layout.Clusters[c];
            if (box.Empty) continue;
            svg.Rect(box.X, box.Y, box.W, box.H, Pal.ClusterFill, Pal.Accent, 1, 8);
            svg.Text(box.X + box.W / 2, box.Y + 18, clusters[c].Label, bold: true);
            svg.Line(box.X, box.Y + 24, box.X + box.W, box.Y + 24, Pal.Accent, 1);
        }
        for (int k = 0; k < edges.Count; k++)
        {
            var e = layout.Edges[k];
            if (e.Points.Count < 2) continue;
            bool dashed = edges[k].Dashed;
            if (cutAt[k].To >= 0 && layout.Clusters[cutAt[k].To] is { Empty: false } to) e.Points = Shapes.CutAtBox(e.Points, to.X, to.Y, to.W, to.H, true);
            if (cutAt[k].From >= 0 && layout.Clusters[cutAt[k].From] is { Empty: false } from) e.Points = Shapes.CutAtBox(e.Points, from.X, from.Y, from.W, from.H, false);
            Shapes.Edge(svg, e.Points, Pal.Dim, 1.3, dashed ? "4 3" : null, Marker.None, dashed ? Marker.None : Marker.Arrow, labels[k],
                e.LabelW > 0 && e.Label != default ? e.Label : Shapes.Middle(e.Points));
        }
        for (int k = 0; k < states.Count; k++)
        {
            var st = states[k];
            var n = layout.Nodes[k];
            var style = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in st.Classes) if (classDefs.TryGetValue(c, out var props)) foreach (var p in props) style[p.Key] = p.Value;
            string fill = st.Note ? Pal.NoteFill : Pal.User(style.GetValueOrDefault("fill")) ?? Pal.AccentSoft;
            string stroke = st.Note ? Pal.NoteStroke : Pal.User(style.GetValueOrDefault("stroke")) ?? Pal.Accent;
            string color = Pal.User(style.GetValueOrDefault("color")) ?? Pal.Ink;
            if (st.Shape == NodeShape.ForkBar) { svg.Rect(n.X - n.W / 2, n.Y - n.H / 2, n.W, n.H, Pal.Ink, null, 0, 2); continue; }
            Shapes.Draw(svg, st.Shape, n.X, n.Y, n.W, n.H, fill, stroke, 1.3);
            var (head, desc) = texts[k];
            if (head.Count == 0) continue;
            if (desc.Count == 0) { svg.Lines(n.X, n.Y, head, fill: color, size: st.Note ? 12 : 13); continue; }
            double top = n.Y - n.H / 2;
            double headH = Svg.LinesHeight(head.Count, 13) + 10;
            svg.Lines(n.X, top + headH / 2 + 2, head, fill: color, bold: true);
            svg.Line(n.X - n.W / 2, top + headH + 2, n.X + n.W / 2, top + headH + 2, stroke, 1);
            svg.Lines(n.X, top + headH + 4 + (n.H - headH - 4) / 2, desc, fill: color, size: 12);
        }
        svg.Title(input.Title);
        return svg.Finish("state", input.Label, input.AccDescr);
    }
}
