using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>Boxes with lines of text joined by labelled lines, laid out by <see cref="GraphLayout"/>: what the requirement,
/// C4 and use-case diagrams draw.</summary>
internal sealed class BoxGraph
{
    public sealed class Box
    {
        public required string Id;
        /// <summary>Lines of text: (text, size, bold, italic, colour).</summary>
        public List<(string Text, double Size, bool Bold, bool Italic, string Color)> Lines = [];
        public NodeShape Shape = NodeShape.Rect;
        public string Fill = Pal.AccentSoft, Stroke = Pal.Accent;
        public string? Dash;
        public int Cluster = -1;
        public bool Actor;
        /// <summary>A line under the header (after this many lines); -1 for none.</summary>
        public int RuleAfter = -1;
        public double MinWidth = 60;
    }

    public sealed class Link
    {
        public required string From, To;
        public string Label = "";
        public string? Dash;
        public Marker Start, End = Marker.Arrow;
    }

    public List<Box> Boxes { get; } = [];
    public Dictionary<string, Box> ById { get; } = new(StringComparer.Ordinal);
    public List<Link> Links { get; } = [];
    public List<(string Label, int Parent, string Fill, string Stroke, string? Dash, bool LabelBelow)> Clusters { get; } = [];
    public string Direction = "TB";

    public Box? Add(string id, DiagramInput input, Stmt s)
    {
        if (ById.TryGetValue(id, out var box)) return box;
        if (Boxes.Count >= GraphLayout.MaxNodes) { input.TooLarge(s, GraphLayout.MaxNodes); return null; }
        box = new Box { Id = id };
        Boxes.Add(box);
        ById[id] = box;
        return box;
    }

    public string Draw(DiagramInput input, string type)
    {
        var layout = new GraphLayout { Direction = Direction, RankSep = 56, NodeSep = 40 };
        var index = Boxes.Select((b, i) => (b.Id, i)).ToDictionary(x => x.Id, x => x.i);
        foreach (var b in Boxes)
        {
            double textW = b.Lines.Count == 0 ? 0 : b.Lines.Max(l => Txt.Width(l.Text, l.Size, l.Bold));
            double textH = b.Lines.Sum(l => l.Size * 1.3);
            double w, h;
            if (b.Actor) (w, h) = (Math.Max(40, textW + 8), 46 + textH);
            else (w, h) = Shapes.Size(b.Shape, Math.Max(textW, b.MinWidth - 30), textH + (b.RuleAfter >= 0 ? 8 : 0));
            layout.Nodes.Add(new GraphLayout.Node { W = w, H = h, Cluster = b.Cluster, Shape = b.Actor ? GraphLayout.Shape.Box : Shapes.Outline(b.Shape) });
        }
        foreach (var c in Clusters)
            layout.Clusters.Add(new GraphLayout.Cluster { Parent = c.Parent, LabelW = Txt.Width(c.Label, 13, true), LabelH = 18 });
        var labels = new List<List<string>>();
        foreach (var l in Links)
        {
            var lines = l.Label.Length > 0 ? Txt.Wrap(l.Label, 170, 12) : [];
            labels.Add(lines);
            layout.Edges.Add(new GraphLayout.Edge
            {
                From = index.GetValueOrDefault(l.From, -1), To = index.GetValueOrDefault(l.To, -1),
                LabelW = lines.Count > 0 ? Txt.Width(lines, 12) + 10 : 0, LabelH = lines.Count > 0 ? Svg.LinesHeight(lines.Count, 12) + 6 : 0,
            });
        }
        layout.Run();

        var svg = new Svg();
        for (int c = 0; c < Clusters.Count; c++)
        {
            var box = layout.Clusters[c];
            if (box.Empty) continue;
            var cl = Clusters[c];
            svg.Rect(box.X, box.Y, box.W, box.H, cl.Fill, cl.Stroke, 1.2, 4, cl.Dash);
            svg.Text(box.X + 10, box.Y + 18, Txt.Fit(cl.Label, box.W - 16, 13, true), "start", bold: true);
        }
        for (int i = 0; i < Links.Count; i++)
        {
            var e = layout.Edges[i];
            if (e.Points.Count < 2) continue;
            var l = Links[i];
            Shapes.Edge(svg, e.Points, Pal.Dim, 1.3, l.Dash, l.Start, l.End, labels[i], e.LabelW > 0 && e.Label != default ? e.Label : Shapes.Middle(e.Points));
        }
        for (int i = 0; i < Boxes.Count; i++)
        {
            var b = Boxes[i];
            var n = layout.Nodes[i];
            double top = n.Y - n.H / 2;
            if (b.Actor)
            {
                double cx = n.X, t = top;
                svg.Circle(cx, t + 7, 7, b.Fill, b.Stroke, 1.4);
                svg.Line(cx, t + 14, cx, t + 30, b.Stroke, 1.4);
                svg.Line(cx - 12, t + 20, cx + 12, t + 20, b.Stroke, 1.4);
                svg.Line(cx, t + 30, cx - 9, t + 42, b.Stroke, 1.4);
                svg.Line(cx, t + 30, cx + 9, t + 42, b.Stroke, 1.4);
                top += 46;
                foreach (var (text, size, bold, italic, color) in b.Lines)
                {
                    svg.Text(cx, top + size, text, size: size, bold: bold, italic: italic, fill: color);
                    top += size * 1.3;
                }
                continue;
            }
            Shapes.Draw(svg, b.Shape, n.X, n.Y, n.W, n.H, b.Fill, b.Stroke, 1.3, b.Dash);
            double textH = b.Lines.Sum(l => l.Size * 1.3) + (b.RuleAfter >= 0 ? 8 : 0);
            double y = n.Y - textH / 2 + (b.Shape == NodeShape.Cylinder ? 5 : 0);
            for (int k = 0; k < b.Lines.Count; k++)
            {
                var (text, size, bold, italic, color) = b.Lines[k];
                svg.Text(n.X, y + size * 1.02, text, size: size, bold: bold, italic: italic, fill: color);
                y += size * 1.3;
                if (k == b.RuleAfter)
                {
                    svg.Line(n.X - n.W / 2, y + 3, n.X + n.W / 2, y + 3, b.Stroke, 1);
                    y += 8;
                }
            }
        }
        svg.Title(input.Title);
        return svg.Finish(type, input.Label, input.AccDescr);
    }
}

/// <summary>Requirement diagrams: requirements of each kind with id, text, risk and verification method, elements with
/// type and document reference, and the relations between them (contains, copies, derives, satisfies, verifies, refines,
/// traces), either way round.</summary>
internal static class Requirement
{
    private static readonly string[] Kinds =
        ["requirement", "functionalRequirement", "interfaceRequirement", "performanceRequirement", "physicalRequirement", "designConstraint", "element"];

    public static string? Render(DiagramInput input)
    {
        var g = new BoxGraph();
        BoxGraph.Box? open = null;
        var fields = new List<(string Key, string Value)>();
        string kind = "";
        foreach (var s in input.Lines)
        {
            string t = s.Text;
            Match m;
            if (open is not null)
            {
                if (t.StartsWith('}'))
                {
                    Finish(open, kind, fields);
                    open = null;
                    continue;
                }
                if ((m = Regex.Match(t, @"^(?<k>\w+)\s*:\s*(?<v>.*)$")).Success) fields.Add((m.Groups["k"].Value, Txt.Label(m.Groups["v"].Value)));
                else input.Unknown(s);
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<kind>\w+)\s+(?<name>""[^""]*""|[^\s{]+)\s*\{$")).Success && Kinds.Contains(m.Groups["kind"].Value))
            {
                string name = Txt.Label(m.Groups["name"].Value);
                open = g.Add(name, input, s);
                kind = m.Groups["kind"].Value;
                fields.Clear();
                continue;
            }
            if ((m = Regex.Match(t, @"^direction\s+(TB|TD|BT|LR|RL)$")).Success) { g.Direction = Flowchart.Direction(m.Groups[1].Value); continue; }
            if ((m = Regex.Match(t, @"^(?<a>""[^""]*""|\S+)\s*-\s*(?<rel>\w+)\s*->\s*(?<b>""[^""]*""|\S+)$")).Success
                || (m = Regex.Match(t, @"^(?<b>""[^""]*""|\S+)\s*<-\s*(?<rel>\w+)\s*-\s*(?<a>""[^""]*""|\S+)$")).Success)
            {
                string a = Txt.Label(m.Groups["a"].Value), b = Txt.Label(m.Groups["b"].Value);
                if (!g.ById.ContainsKey(a)) { input.Undefined(s, a); continue; }
                if (!g.ById.ContainsKey(b)) { input.Undefined(s, b); continue; }
                string rel = m.Groups["rel"].Value;
                g.Links.Add(new BoxGraph.Link { From = a, To = b, Label = "«" + rel + "»", Dash = "5 4", End = rel == "contains" ? Marker.Circle : Marker.Arrow });
                continue;
            }
            if (Regex.IsMatch(t, @"^(classDef|class|style)\s")) continue;
            input.Unknown(s);
        }
        if (open is not null) Finish(open, kind, fields);
        if (g.Boxes.Count == 0) return null;
        return g.Draw(input, "requirement");
    }

    private static void Finish(BoxGraph.Box box, string kind, List<(string Key, string Value)> fields)
    {
        string title = kind switch
        {
            "functionalRequirement" => "Functional Requirement",
            "interfaceRequirement" => "Interface Requirement",
            "performanceRequirement" => "Performance Requirement",
            "physicalRequirement" => "Physical Requirement",
            "designConstraint" => "Design Constraint",
            "element" => "Element",
            _ => "Requirement",
        };
        box.Lines.Add(("«" + title + "»", 11, false, true, Pal.Dim));
        box.Lines.Add((box.Id, 13, true, false, Pal.Ink));
        box.RuleAfter = 1;
        if (kind == "element") { box.Fill = Pal.GreenSoft; box.Stroke = Pal.Green; }
        foreach (var (key, value) in fields)
        {
            string name = key.ToLowerInvariant() switch
            {
                "id" => "Id", "text" => "Text", "risk" => "Risk", "verifymethod" => "Verification", "type" => "Type", "docref" => "Doc ref",
                _ => key,
            };
            foreach (var line in Txt.Wrap($"{name}: {value}", 260, 12)) box.Lines.Add((line, 12, false, false, Pal.Ink));
        }
    }
}

/// <summary>C4 diagrams (context, container, component, dynamic, deployment): people, systems, containers and
/// components (external ones grey, databases and queues by shape), boundaries and nodes as boxes around them, and
/// relations (<c>Rel</c>, <c>BiRel</c>, <c>Rel_Back</c>…) with their technology. Styling statements are read and left.</summary>
internal static class C4
{
    public static string? Render(DiagramInput input)
    {
        var g = new BoxGraph();
        var stack = new Stack<int>();
        foreach (var s in input.Lines)
        {
            string t = s.Text;
            if (t == "}") { if (stack.Count > 0) stack.Pop(); else input.Unknown(s); continue; }
            var m = Regex.Match(t, @"^(?<fn>\w+)\s*\((?<args>.*)\)\s*(?<brace>\{)?\s*$");
            if (!m.Success) { input.Unknown(s); continue; }
            string fn = m.Groups["fn"].Value;
            var (args, named) = Args(m.Groups["args"].Value);
            string Arg(int k, string name) => named.TryGetValue(name, out var v) ? v : k < args.Count ? args[k] : "";
            if (Regex.IsMatch(fn, @"^(Update|Add|Show|Hide|Set|Lay_|SHOW_|HIDE_|LAYOUT_)") || fn is "Lay_U" or "Lay_D" or "Lay_L" or "Lay_R")
                continue;
            if (Regex.IsMatch(fn, @"^(Boundary|Enterprise_Boundary|System_Boundary|Container_Boundary|Node|Node_L|Node_R|Deployment_Node)$"))
            {
                string label = Arg(1, "label"), kind = Arg(2, "type");
                if (kind.Length == 0) kind = fn switch
                {
                    "Enterprise_Boundary" => "Enterprise", "System_Boundary" => "System", "Container_Boundary" => "Container",
                    "Boundary" => "", _ => "Node",
                };
                bool node = fn.StartsWith("Node", StringComparison.Ordinal) || fn == "Deployment_Node";
                g.Clusters.Add((label + (kind.Length > 0 ? " [" + kind + "]" : ""), stack.Count > 0 ? stack.Peek() : -1,
                    node ? Pal.Bg : "#ffffff", node ? Pal.Dim : "#444444", node ? null : "6 4", false));
                if (m.Groups["brace"].Success) stack.Push(g.Clusters.Count - 1);
                continue;
            }
            if (fn.StartsWith("Rel", StringComparison.Ordinal) || fn.StartsWith("BiRel", StringComparison.Ordinal))
            {
                int shift = fn == "RelIndex" ? 1 : 0;
                string from = Arg(shift, "from"), to = Arg(shift + 1, "to"), label = Arg(shift + 2, "label"), techn = Arg(shift + 3, "techn");
                if (!g.ById.ContainsKey(from)) { input.Undefined(s, from); continue; }
                if (!g.ById.ContainsKey(to)) { input.Undefined(s, to); continue; }
                if (g.Links.Count >= GraphLayout.MaxEdges) { input.TooLarge(s, GraphLayout.MaxEdges); continue; }
                bool back = fn.Contains("Back", StringComparison.Ordinal);
                g.Links.Add(new BoxGraph.Link
                {
                    From = back ? to : from, To = back ? from : to, Label = label + (techn.Length > 0 ? "<br>[" + techn + "]" : ""),
                    Dash = "5 4", Start = fn.StartsWith("BiRel", StringComparison.Ordinal) ? Marker.Arrow : Marker.None,
                });
                continue;
            }
            var element = Regex.Match(fn, @"^(?<kind>Person|System|Container|Component)(?<variant>Db|Queue)?(?<ext>_Ext)?$");
            if (!element.Success) { input.Unknown(s); continue; }
            string alias = Arg(0, "alias");
            if (alias.Length == 0) { input.Unknown(s); continue; }
            if (g.Add(alias, input, s) is not { } box) continue;
            box.Cluster = stack.Count > 0 ? stack.Peek() : -1;
            string k = element.Groups["kind"].Value;
            bool ext = element.Groups["ext"].Success;
            bool withTechn = k is "Container" or "Component";
            string labelText = Arg(1, "label"), technText = withTechn ? Arg(2, "techn") : "", descr = withTechn ? Arg(3, "descr") : Arg(2, "descr");
            (box.Fill, box.Stroke) = (k, ext) switch
            {
                ("Person", false) => ("#08427b", "#073b6f"),
                ("Person", true) => ("#686868", "#4d4d4d"),
                ("System", false) => ("#1168bd", "#0b4884"),
                ("Container", false) => ("#438dd5", "#3c7fc0"),
                ("Component", false) => ("#85bbf0", "#78a8d8"),
                ("System", true) => ("#999999", "#8a8a8a"),
                ("Container", true) => ("#b3b3b3", "#a6a6a6"),
                _ => ("#cccccc", "#bfbfbf"),
            };
            string ink = k == "Component" || (ext && k != "Person" && k != "System") ? Pal.Ink : "#ffffff";
            box.Shape = element.Groups["variant"].Value switch { "Db" => NodeShape.Cylinder, "Queue" => NodeShape.Stadium, _ => k == "Person" ? NodeShape.Rounded : NodeShape.Rect };
            box.MinWidth = 160;
            string stereotype = (k == "Person" ? "person" : k.ToLowerInvariant()) + (element.Groups["variant"].Success ? (element.Groups["variant"].Value == "Db" ? " database" : " queue") : "");
            box.Lines.Add(("«" + (ext ? "external " : "") + stereotype + "»", 11, false, true, ink));
            foreach (var line in Txt.Wrap(labelText, 200, 14, true)) box.Lines.Add((line, 14, true, false, ink));
            if (technText.Length > 0) box.Lines.Add(("[" + technText + "]", 11, false, true, ink));
            foreach (var line in Txt.Wrap(descr, 210, 12)) box.Lines.Add((line, 12, false, false, ink));
        }
        if (g.Boxes.Count == 0) return null;
        return g.Draw(input, "c4");
    }

    /// <summary>The arguments of a C4 call: in order, and by name (<c>$techn="…"</c>).</summary>
    private static (List<string> Args, Dictionary<string, string> Named) Args(string text)
    {
        var args = new List<string>();
        var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match a in Regex.Matches(text, @"\s*(?:\$(?<name>\w+)\s*=\s*)?(?<value>""[^""]*""|[^,]*)\s*(?:,|$)"))
        {
            if (a.Length == 0) break;
            string value = Txt.Label(a.Groups["value"].Value.Trim());
            if (a.Groups["name"].Success) named[a.Groups["name"].Value] = value;
            else args.Add(value);
        }
        return (args, named);
    }
}

/// <summary>Use-case diagrams: actors (figures), use cases (ellipses, or boxes), system boundaries, associations with
/// their ends and labels, include/extend and generalization, notes and <c>direction</c>.</summary>
internal static class UseCase
{
    public static string? Render(DiagramInput input)
    {
        var g = new BoxGraph();
        int boundary = -1;
        BoxGraph.Box? Node(string text, DiagramInput input, Stmt s)
        {
            var m = Regex.Match(text.Trim(), @"^(?<id>[^\s(\[@:]+)\s*(?:\((?<round>[^)]*)\)|\[(?<square>[^\]]*)\])?(?:@\{[^}]*\})?(?::::\S+)?$");
            if (!m.Success) return null;
            string id = m.Groups["id"].Value;
            bool isNew = !g.ById.ContainsKey(id);
            var box = g.Add(id, input, s);
            if (box is null) return null;
            if (isNew)
            {
                box.Shape = NodeShape.Ellipse;
                box.Cluster = boundary;
                box.Lines.Add((id, 13, false, false, Pal.Ink));
            }
            if (m.Groups["round"].Success || m.Groups["square"].Success)
            {
                box.Lines.Clear();
                foreach (var line in Txt.Wrap(Txt.Label(m.Groups["round"].Success ? m.Groups["round"].Value : m.Groups["square"].Value), 180))
                    box.Lines.Add((line, 13, false, false, Pal.Ink));
                if (m.Groups["square"].Success) box.Shape = NodeShape.Rect;
            }
            return box;
        }
        foreach (var s in input.Lines)
        {
            string t = s.Text;
            Match m;
            if ((m = Regex.Match(t, @"^direction\s+(TB|TD|BT|LR|RL)$")).Success) { g.Direction = Flowchart.Direction(m.Groups[1].Value); continue; }
            if ((m = Regex.Match(t, @"^actor\s+(?<id>[^\s(@]+)\s*(?:\((?<label>[^)]*)\))?(?:@\{[^}]*\})?(?::::\S+)?$")).Success)
            {
                if (g.Add(m.Groups["id"].Value, input, s) is not { } a) continue;
                a.Actor = true;
                a.Lines.Clear();
                a.Lines.Add((m.Groups["label"].Success ? Txt.Label(m.Groups["label"].Value) : a.Id, 13, false, false, Pal.Ink));
                continue;
            }
            if ((m = Regex.Match(t, @"^systemBoundary\s*(?<id>[^\s\[""]*)\s*(?:\[(?<label>[^\]]*)\]|(?<quoted>""[^""]*""))?.*$")).Success)
            {
                string label = m.Groups["label"].Success ? Txt.Label(m.Groups["label"].Value) : m.Groups["quoted"].Success ? Txt.Label(m.Groups["quoted"].Value) : m.Groups["id"].Value;
                g.Clusters.Add((label, -1, Pal.ClusterFill, Pal.Dim, null, false));
                boundary = g.Clusters.Count - 1;
                continue;
            }
            if (t == "end") { boundary = -1; continue; }
            if ((m = Regex.Match(t, @"^note\s+for\s+(?<id>\S+)\s+""(?<text>[^""]*)""$")).Success)
            {
                if (!g.ById.ContainsKey(m.Groups["id"].Value)) { input.Undefined(s, m.Groups["id"].Value); continue; }
                var note = g.Add("\0note" + g.Boxes.Count, input, s);
                if (note is null) continue;
                note.Fill = Pal.NoteFill; note.Stroke = Pal.NoteStroke;
                foreach (var line in Txt.Wrap(Txt.Label(m.Groups["text"].Value), 180, 12)) note.Lines.Add((line, 12, false, false, Pal.Ink));
                g.Links.Add(new BoxGraph.Link { From = note.Id, To = m.Groups["id"].Value, Dash = "4 3", End = Marker.None });
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<a>\S+)\s*\.\.>\s*:?\s*(?<kind>include|extend)\s+(?<b>\S+)$")).Success)
            {
                var a = Node(m.Groups["a"].Value, input, s);
                var b = Node(m.Groups["b"].Value, input, s);
                if (a is null || b is null) { input.Unknown(s); continue; }
                g.Links.Add(new BoxGraph.Link { From = a.Id, To = b.Id, Label = "«" + m.Groups["kind"].Value + "»", Dash = "5 4", End = Marker.OpenArrow });
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<a>.+?)\s*(?:[\w-]+@)?(?<op>-->|<--|--\|>|--o|o--|--x|x--|--)(?:-*)\s*(?:""(?<label>[^""]*)""\s*(?<op2>-->|--|--o|--x)-*\s*)?(?<b>[^\s""].*)$")).Success)
            {
                var a = Node(m.Groups["a"].Value, input, s);
                var b = Node(m.Groups["b"].Value, input, s);
                if (a is null || b is null) { input.Unknown(s); continue; }
                string op = m.Groups["op2"].Success ? m.Groups["op2"].Value : m.Groups["op"].Value;
                var link = new BoxGraph.Link { From = a.Id, To = b.Id, Label = Txt.Label(m.Groups["label"].Value), End = Marker.None };
                switch (op)
                {
                    case "-->": link.End = Marker.Arrow; break;
                    case "<--": link.Start = Marker.Arrow; break;
                    case "--|>": link.End = Marker.Triangle; break;
                    case "--o": link.End = Marker.Circle; break;
                    case "o--": link.Start = Marker.Circle; break;
                    case "--x": link.End = Marker.Cross; break;
                    case "x--": link.Start = Marker.Cross; break;
                }
                g.Links.Add(link);
                continue;
            }
            if (Regex.IsMatch(t, @"^(classDef|class|style|json)\s")) continue;
            if (Node(t, input, s) is not null) continue;
            input.Unknown(s);
        }
        if (g.Boxes.Count == 0) return null;
        return g.Draw(input, "usecase");
    }
}
