using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// Class diagrams: classes with members (in <c>{ … }</c> or <c>Name : member</c>), generics (<c>~T~</c>), annotations
/// (<c>&lt;&lt;interface&gt;&gt;</c>), labels (<c>class A["…"]</c>), relations (inheritance, composition, aggregation,
/// association, dependency, realization, links; solid or dashed) with cardinalities and labels, namespaces, notes and
/// <c>direction</c>.
/// </summary>
internal static class ClassDiagram
{
    private sealed class Cls
    {
        public required string Id;
        public string Label = "";
        public string? Annotation;
        public List<string> Attributes = [], Methods = [];
        public int Namespace = -1;
        public bool IsNote;
    }

    private sealed record Rel(string A, string B, Marker MarkA, Marker MarkB, bool Dashed, string CardA, string CardB, string Label);

    private static readonly Regex RelRx = new(
        @"^(?<a>[^\s""]+)\s*(?:""(?<ca>[^""]*)"")?\s*(?<la><\||\*|o|<|\(\))?(?<line>--|\.\.)(?<lb>\|>|\*|o|>|\(\))?\s*(?:""(?<cb>[^""]*)"")?\s*(?<b>[^\s:""]+)\s*(?::\s*(?<label>.*))?$",
        RegexOptions.Compiled);

    public static string? Render(DiagramInput input)
    {
        var classes = new List<Cls>();
        var byId = new Dictionary<string, Cls>(StringComparer.Ordinal);
        var namespaces = new List<(string Name, int Parent)>();
        var rels = new List<Rel>();
        var notes = new List<(string? For, string Text)>();
        string direction = "TB";
        var nsStack = new Stack<int>();
        Cls? open = null;

        Cls? Get(string raw, Stmt s)
        {
            string id = Generic(raw.Trim().Trim('`'));
            if (byId.TryGetValue(id, out var c)) return c;
            if (classes.Count >= GraphLayout.MaxNodes) { input.TooLarge(s, GraphLayout.MaxNodes); return null; }
            c = new Cls { Id = id, Label = id, Namespace = nsStack.Count > 0 ? nsStack.Peek() : -1 };
            classes.Add(c);
            byId[id] = c;
            return c;
        }

        foreach (var s in input.Lines)
        {
            string t = s.Text;
            Match m;
            if (open is not null)
            {
                if (t == "}") { open = null; continue; }
                if (t.StartsWith('}')) { open = null; t = t[1..].Trim(); if (t.Length == 0) continue; }
                else
                {
                    AddMember(open, t);
                    continue;
                }
            }
            if ((m = Regex.Match(t, @"^direction\s+(TB|TD|BT|LR|RL)$")).Success) { direction = Flowchart.Direction(m.Groups[1].Value); continue; }
            if ((m = Regex.Match(t, @"^namespace\s+(?<name>[^\s{]+)\s*\{?$")).Success)
            {
                namespaces.Add((m.Groups["name"].Value, nsStack.Count > 0 ? nsStack.Peek() : -1));
                nsStack.Push(namespaces.Count - 1);
                continue;
            }
            if (t == "}" && nsStack.Count > 0) { nsStack.Pop(); continue; }
            if ((m = Regex.Match(t, @"^class\s+(?<id>[^\s\[{:~]+(?:~[^~]+~)?)(?:\s*\[(?<label>[^\]]*)\])?(?:\s*:::\s*\S+)?\s*(?<brace>\{)?\s*(?<rest>.*?)\s*(?<close>\})?$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is not { } c) continue;
                if (m.Groups["label"].Success) c.Label = Txt.Label(m.Groups["label"].Value);
                if (m.Groups["brace"].Success)
                {
                    if (m.Groups["rest"].Value.Length > 0) AddMember(c, m.Groups["rest"].Value);
                    if (!m.Groups["close"].Success) open = c;
                }
                continue;
            }
            if ((m = Regex.Match(t, @"^<<(?<a>[^>]+)>>\s*(?<id>\S+)$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is { } c) c.Annotation = m.Groups["a"].Value.Trim();
                continue;
            }
            if ((m = Regex.Match(t, @"^note\s+(?:for\s+(?<id>\S+)\s+)?""(?<text>.*)""$")).Success)
            {
                string? target = m.Groups["id"].Success ? m.Groups["id"].Value : null;
                if (target is not null && !byId.ContainsKey(Generic(target))) { input.Undefined(s, target); continue; }
                notes.Add((target is null ? null : Generic(target), Txt.Label(m.Groups["text"].Value.Replace("\\n", "<br>"))));
                continue;
            }
            if (Regex.IsMatch(t, @"^(classDef|cssClass|style|click|callback|link)\s")) continue;
            if ((m = RelRx.Match(t)).Success)
            {
                var a = Get(m.Groups["a"].Value, s);
                var b = Get(m.Groups["b"].Value, s);
                if (a is null || b is null) continue;
                if (rels.Count >= GraphLayout.MaxEdges) { input.TooLarge(s, GraphLayout.MaxEdges); continue; }
                rels.Add(new Rel(a.Id, b.Id, Mark(m.Groups["la"].Value), Mark(m.Groups["lb"].Value), m.Groups["line"].Value == "..",
                    m.Groups["ca"].Value, m.Groups["cb"].Value, Txt.Label(m.Groups["label"].Value)));
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<id>[^\s:]+)\s*:\s*(?<member>.+)$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is { } c) AddMember(c, m.Groups["member"].Value);
                continue;
            }
            if (Regex.IsMatch(t, @"^[\w.$-]+(~[^~]+~)?$")) { Get(t, s); continue; }
            input.Unknown(s);
        }
        if (classes.Count == 0) return null;

        // Notes are boxes of their own, joined to their class by a dashed line.
        foreach (var (target, text) in notes)
        {
            if (classes.Count >= GraphLayout.MaxNodes) break;
            var note = new Cls { Id = "\0note" + classes.Count, Label = text, IsNote = true, Namespace = target is null ? -1 : byId[target].Namespace };
            classes.Add(note);
            if (target is not null) rels.Add(new Rel(note.Id, target, Marker.None, Marker.None, true, "", "", ""));
        }

        var layout = new GraphLayout { Direction = direction, RankSep = 56 };
        var index = classes.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var sizes = new List<(List<string> Head, double HeadH)>();
        foreach (var c in classes)
        {
            List<string> head = c.IsNote ? Txt.Wrap(c.Label, 200, 12) : [.. c.Annotation is null ? [] : new[] { "«" + c.Annotation + "»" }, c.Label];
            double w = c.IsNote ? Txt.Width(head, 12) + 20
                : Math.Max(Txt.Width(head, 13, true), Math.Max(Txt.Width(c.Attributes, 12), Txt.Width(c.Methods, 12))) + 24;
            double headH = Svg.LinesHeight(head.Count, c.IsNote ? 12 : 13) + 12;
            double h = c.IsNote ? headH : headH + Section(c.Attributes) + Section(c.Methods);
            sizes.Add((head, headH));
            layout.Nodes.Add(new GraphLayout.Node { W = Math.Max(c.IsNote ? 40 : 90, w), H = h, Cluster = c.Namespace });
        }
        foreach (var (name, parent) in namespaces)
            layout.Clusters.Add(new GraphLayout.Cluster { Parent = parent, LabelW = Txt.Width(name, 13, true), LabelH = 18 });
        var labels = new List<List<string>>();
        foreach (var r in rels)
        {
            var lines = r.Label.Length > 0 ? Txt.Wrap(r.Label, 160, 12) : [];
            labels.Add(lines);
            layout.Edges.Add(new GraphLayout.Edge
            {
                From = index[r.A], To = index[r.B],
                LabelW = lines.Count > 0 ? Txt.Width(lines, 12) + 10 : 0, LabelH = lines.Count > 0 ? Svg.LinesHeight(lines.Count, 12) + 6 : 0,
            });
        }
        layout.Run();

        var svg = new Svg();
        for (int n = 0; n < namespaces.Count; n++)
        {
            var box = layout.Clusters[n];
            if (box.Empty) continue;
            svg.Rect(box.X, box.Y, box.W, box.H, Pal.ClusterFill, Pal.Grid, 1, 4);
            svg.Text(box.X + box.W / 2, box.Y + 18, namespaces[n].Name, bold: true);
        }
        for (int i = 0; i < rels.Count; i++)
        {
            var r = rels[i];
            var e = layout.Edges[i];
            if (e.Points.Count < 2) continue;
            Shapes.Edge(svg, e.Points, Pal.Dim, 1.3, r.Dashed ? "4 3" : null, r.MarkA, r.MarkB, labels[i],
                e.LabelW > 0 && e.Label != default ? e.Label : Shapes.Middle(e.Points));
            if (r.CardA.Length > 0) Cardinality(svg, e.Points[0], e.Points[1], r.CardA);
            if (r.CardB.Length > 0) Cardinality(svg, e.Points[^1], e.Points[^2], r.CardB);
        }
        for (int i = 0; i < classes.Count; i++)
        {
            var c = classes[i];
            var n = layout.Nodes[i];
            double x = n.X - n.W / 2, y = n.Y - n.H / 2;
            if (c.IsNote)
            {
                svg.Rect(x, y, n.W, n.H, Pal.NoteFill, Pal.NoteStroke, 1);
                svg.Lines(n.X, n.Y, sizes[i].Head, size: 12);
                continue;
            }
            svg.Rect(x, y, n.W, n.H, Pal.AccentSoft, Pal.Accent, 1.3);
            var head = sizes[i].Head;
            double headH = sizes[i].HeadH;
            if (c.Annotation is not null)
            {
                svg.Text(n.X, y + 6 + 13 * 0.95, head[0], size: 12, italic: true);
                svg.Text(n.X, y + 6 + 13 * 1.25 + 13 * 0.95, head[1], bold: true, italic: IsAbstract(c));
            }
            else svg.Text(n.X, y + 6 + 13 * 0.95, head[0], bold: true, italic: IsAbstract(c));
            double cy = y + headH;
            foreach (var group in new[] { c.Attributes, c.Methods })
            {
                svg.Line(x, cy, x + n.W, cy, Pal.Accent, 1);
                double ty = cy + 6;
                foreach (var member in group)
                {
                    bool isAbstract = member.EndsWith('*'), isStatic = member.EndsWith('$');
                    svg.Text(x + 10, ty + 12, isAbstract || isStatic ? member[..^1] : member, "start", size: 12, italic: isAbstract);
                    if (isStatic) svg.Line(x + 10, ty + 14, x + 10 + Txt.Width(member[..^1], 12), ty + 14, Pal.Ink, 0.8);
                    ty += 15;
                }
                cy += Section(group);
            }
        }
        svg.Title(input.Title);
        return svg.Finish("class", input.Label, input.AccDescr);
    }

    private static double Section(List<string> members) => members.Count == 0 ? 10 : members.Count * 15 + 10;

    private static bool IsAbstract(Cls c) => c.Annotation is { } a && a.Equals("abstract", StringComparison.OrdinalIgnoreCase);

    private static string Generic(string text) => Regex.Replace(text, "~([^~]*)~", "<$1>");

    private static void AddMember(Cls c, string raw)
    {
        string member = Generic(raw.Trim());
        if (member.Length == 0) return;
        if (Regex.Match(member, "^<<(.+)>>$") is { Success: true } annotation) { c.Annotation = annotation.Groups[1].Value.Trim(); return; }
        if (c.Attributes.Count + c.Methods.Count >= 200) return;
        if (Regex.IsMatch(member, @"\(.*\)")) c.Methods.Add(member); else c.Attributes.Add(member);
    }

    private static Marker Mark(string text) => text switch
    {
        "<|" or "|>" => Marker.Triangle,
        "*" => Marker.Diamond,
        "o" => Marker.HollowDiamond,
        "<" or ">" => Marker.OpenArrow,
        "()" => Marker.Circle,
        _ => Marker.None,
    };

    private static void Cardinality(Svg svg, Pt end, Pt toward, string text)
    {
        var d = (toward - end).Unit;
        var n = new Pt(-d.Y, d.X);
        var at = end + d * 24 + n * 12;
        svg.Text(at.X, at.Y + 4, text, size: 12);
    }
}
