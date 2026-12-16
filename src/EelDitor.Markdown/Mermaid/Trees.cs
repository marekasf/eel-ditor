using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>A tree read from indentation: each line's parent is the nearest line above it indented less.</summary>
internal sealed class TreeNode
{
    public string Text = "";
    public NodeShape Shape = NodeShape.Rounded;
    public bool Plain = true;
    public int Line;
    public string Extra = "";
    public TreeNode? Parent;
    public List<TreeNode> Children = [];
    public double W, H, X, Y;
    public int Branch;

    public const int MaxNodes = 2000;

    public static List<TreeNode> Build(IEnumerable<(Stmt Line, TreeNode Node)> lines, DiagramInput input)
    {
        var roots = new List<TreeNode>();
        var stack = new List<(int Indent, TreeNode Node)>();
        int count = 0;
        foreach (var (s, node) in lines)
        {
            if (++count > MaxNodes) { input.TooLarge(s.Line, MaxNodes); break; }
            node.Line = s.Line;
            while (stack.Count > 0 && stack[^1].Indent >= s.Indent) stack.RemoveAt(stack.Count - 1);
            if (stack.Count == 0) roots.Add(node);
            else { node.Parent = stack[^1].Node; stack[^1].Node.Children.Add(node); }
            stack.Add((s.Indent, node));
        }
        return roots;
    }

    public IEnumerable<TreeNode> All()
    {
        yield return this;
        foreach (var c in Children) foreach (var d in c.All()) yield return d;
    }

    public int Depth { get { int d = 0; for (var p = Parent; p is not null && d < 1000; p = p.Parent) d++; return d; } }
}

file static class TreeInput
{
    public static void TooLarge(this DiagramInput input, int line, int limit) =>
        input.Problems.Add(new(line, DiagramProblemKind.TooLarge, limit.ToString(System.Globalization.CultureInfo.InvariantCulture)));
}

/// <summary>Mind maps: the root in the middle, its branches to both sides (each in its own colour), node shapes
/// (square, rounded, circle, bang, cloud, hexagon, plain); icons and classes are read and left.</summary>
internal static class Mindmap
{
    private static readonly (string Open, string Close, NodeShape Shape)[] Brackets =
    [
        ("((", "))", NodeShape.Circle), ("))", "((", NodeShape.Bang), ("{{", "}}", NodeShape.Hexagon), ("(", ")", NodeShape.Rounded),
        (")", "(", NodeShape.Cloud), ("[", "]", NodeShape.Rect),
    ];

    public static TreeNode Parse(string text)
    {
        var node = new TreeNode();
        text = Regex.Replace(text, @"\s*:::.*$", "");
        foreach (var (open, close, shape) in Brackets)
        {
            int at = text.IndexOf(open, StringComparison.Ordinal);
            if (at < 0 || !text.EndsWith(close, StringComparison.Ordinal) || text.Length < at + open.Length + close.Length) continue;
            if (text[..at].Contains(' ')) continue;
            node.Text = Txt.Label(text[(at + open.Length)..^close.Length]);
            node.Shape = shape;
            node.Plain = false;
            return node;
        }
        node.Text = Txt.Label(text);
        return node;
    }

    public static string? Render(DiagramInput input)
    {
        var lines = input.Lines.Where(s => !s.Text.StartsWith("::icon", StringComparison.Ordinal) && !s.Text.StartsWith(":::", StringComparison.Ordinal));
        var roots = TreeNode.Build(lines.Select(s => (s, Parse(s.Text))), input);
        if (roots.Count == 0) return null;
        var root = roots[0];
        foreach (var extra in roots.Skip(1))
        {
            // Mermaid has one root; more are its children.
            input.Problems.Add(new(extra.Line, DiagramProblemKind.UnknownStatement, extra.Text));
            extra.Parent = root;
            root.Children.Add(extra);
        }
        foreach (var n in root.All())
        {
            int depth = n.Depth;
            double size = depth == 0 ? 16 : depth == 1 ? 14 : 13;
            var text = Txt.Wrap(n.Text, 200, size, depth <= 1);
            var (w, h) = n.Plain && depth > 0 ? (Txt.Width(text, size, depth <= 1) + 20, Svg.LinesHeight(text.Count, size) + 12)
                : Shapes.Size(n.Shape, Txt.Width(text, size, depth <= 1), Svg.LinesHeight(text.Count, size));
            (n.W, n.H) = (w, h);
        }
        // Branches to the right and left, balanced by their size.
        var right = new List<TreeNode>();
        var left = new List<TreeNode>();
        double rh = 0, lh = 0;
        for (int i = 0; i < root.Children.Count; i++)
        {
            var c = root.Children[i];
            foreach (var d in c.All()) d.Branch = i;
            double h = Height(c);
            if (rh <= lh) { right.Add(c); rh += h + 16; } else { left.Add(c); lh += h + 16; }
        }
        root.X = 0; root.Y = 0;
        Place(right, root.W / 2 + 60, 1, root.Y);
        Place(left, -root.W / 2 - 60, -1, root.Y);

        var svg = new Svg();
        foreach (var n in root.All())
            foreach (var c in n.Children)
            {
                double side = Math.Sign(c.X - n.X);
                Pt a = new(n.X + side * (n == root ? 0 : n.W / 2), n.Y), b = new(c.X - side * c.W / 2, c.Y);
                double mx = (a.X + b.X) / 2;
                svg.Path($"M{Txt.F(a.X)},{Txt.F(a.Y)} C{Txt.F(mx)},{Txt.F(a.Y)} {Txt.F(mx)},{Txt.F(b.Y)} {Txt.F(b.X)},{Txt.F(b.Y)}",
                    null, Pal.Cat(c.Branch), Math.Max(1.5, 5 - c.Depth), extent: [a, b]);
            }
        foreach (var n in root.All())
        {
            int depth = n.Depth;
            double size = depth == 0 ? 16 : depth == 1 ? 14 : 13;
            var text = Txt.Wrap(n.Text, 200, size, depth <= 1);
            string fill = depth == 0 ? Pal.Accent : Pal.Soft(n.Branch, depth == 1 ? 0.6 : 0.82);
            string stroke = depth == 0 ? Pal.Accent : Pal.Cat(n.Branch);
            if (n.Plain && depth > 0)
            {
                svg.Rect(n.X - n.W / 2, n.Y - n.H / 2, n.W, n.H, fill, null, 0, 6, title: n.Text);
                svg.Line(n.X - n.W / 2, n.Y + n.H / 2, n.X + n.W / 2, n.Y + n.H / 2, stroke, 2);
            }
            else Shapes.Draw(svg, n.Shape, n.X, n.Y, n.W, n.H, fill, stroke, 1.5);
            svg.Lines(n.X, n.Y, text, fill: depth == 0 ? Pal.Bg : Pal.Ink, size: size, bold: depth <= 1);
        }
        return svg.Finish("mindmap", input.Label, input.AccDescr);
    }

    private static double Height(TreeNode n) => Math.Max(n.H, n.Children.Count == 0 ? 0 : n.Children.Sum(Height) + (n.Children.Count - 1) * 10);

    private static void Place(List<TreeNode> nodes, double x, int side, double centerY)
    {
        double total = nodes.Sum(Height) + Math.Max(0, nodes.Count - 1) * 16;
        double y = centerY - total / 2;
        foreach (var n in nodes)
        {
            double h = Height(n);
            n.X = x + side * n.W / 2;
            n.Y = y + h / 2;
            double childX = x + side * (n.W + 50);
            double cy = y + (h - (n.Children.Sum(Height) + (n.Children.Count - 1) * 10)) / 2;
            foreach (var c in n.Children)
            {
                double ch = Height(c);
                PlaceSub(c, childX, side, cy + ch / 2);
                cy += ch + 10;
            }
            y += h + 16;
        }
    }

    private static void PlaceSub(TreeNode n, double x, int side, double centerY)
    {
        n.X = x + side * n.W / 2;
        n.Y = centerY;
        double total = n.Children.Sum(Height) + Math.Max(0, n.Children.Count - 1) * 10;
        double y = centerY - total / 2;
        foreach (var c in n.Children)
        {
            double h = Height(c);
            PlaceSub(c, x + side * (n.W + 40), side, y + h / 2);
            y += h + 10;
        }
    }
}

/// <summary>Timelines: periods with their events (several on a line, or on following lines starting with a colon),
/// grouped in sections.</summary>
internal static class Timeline
{
    public static string? Render(DiagramInput input)
    {
        var periods = new List<(string Name, List<string> Events, int Section)>();
        var sections = new List<string>();
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^section\s+(?<name>.*)$")).Success) { sections.Add(Txt.Label(m.Groups["name"].Value)); continue; }
            if (s.Text.StartsWith(':'))
            {
                if (periods.Count == 0) { input.Unknown(s); continue; }
                periods[^1].Events.AddRange(Events(s.Text[1..]));
                continue;
            }
            int colon = s.Text.IndexOf(':');
            if (periods.Count >= 300) { input.TooLarge(s, 300); break; }
            if (colon < 0) { periods.Add((Txt.Label(s.Text), [], sections.Count - 1)); continue; }
            periods.Add((Txt.Label(s.Text[..colon]), Events(s.Text[(colon + 1)..]), sections.Count - 1));
        }
        if (periods.Count == 0) return null;
        var svg = new Svg();
        const double W = 150, Gap = 14, Top = 40;
        bool hasSections = sections.Count > 0;
        double periodTop = hasSections ? Top + 44 : Top;
        double eventsTop = periodTop + 90;
        // Section headers.
        for (int sec = 0; sec < sections.Count; sec++)
        {
            var members = periods.Select((p, i) => (p, i)).Where(x => x.p.Section == sec).ToList();
            if (members.Count == 0) continue;
            double l = members[0].i * (W + Gap), r = members[^1].i * (W + Gap) + W;
            svg.Rect(l, Top, r - l, 34, Pal.Soft(sec, 0.45), Pal.Cat(sec), 1, 4);
            svg.Text((l + r) / 2, Top + 22, Txt.Fit(sections[sec], r - l - 10, 13, true), bold: true);
        }
        double lineY = periodTop + 70;
        svg.Line(-10, lineY, periods.Count * (W + Gap) + 10, lineY, Pal.Dim, 2);
        svg.Marker(Marker.Arrow, new(periods.Count * (W + Gap) + 18, lineY), new(periods.Count * (W + Gap) + 10, lineY), Pal.Dim);
        for (int i = 0; i < periods.Count; i++)
        {
            var (name, events, section) = periods[i];
            int colour = hasSections ? Math.Max(0, section) : i;
            double x = i * (W + Gap), cx = x + W / 2;
            var title = Txt.Wrap(name, W - 12, 13, true);
            svg.Rect(x, periodTop, W, 52, Pal.Soft(colour, 0.6), Pal.Cat(colour), 1.2, 6);
            svg.Lines(cx, periodTop + 26, title.Take(3).ToList(), bold: true);
            svg.Line(cx, periodTop + 52, cx, eventsTop + Math.Max(0, events.Count) * 0, Pal.Cat(colour), 1.5, "3 3");
            svg.Circle(cx, lineY, 5, Pal.Cat(colour), Pal.Bg, 1.5);
            double y = eventsTop;
            foreach (var ev in events.Take(50))
            {
                var lines = Txt.Wrap(ev, W - 16, 12);
                double h = Svg.LinesHeight(lines.Count, 12) + 12;
                svg.Rect(x + 4, y, W - 8, h, Pal.Soft(colour, 0.85), Pal.Cat(colour), 1, 4);
                svg.Lines(cx, y + h / 2, lines, size: 12);
                y += h + 8;
            }
        }
        svg.Title(input.Title);
        return svg.Finish("timeline", input.Label, input.AccDescr);
    }

    private static List<string> Events(string text) =>
        text.Split(':').Select(e => Txt.Label(e.Trim())).Where(e => e.Length > 0).ToList();
}

/// <summary>Kanban boards: columns, and the cards in them with their ticket, assignee and priority.</summary>
internal static class Kanban
{
    public static string? Render(DiagramInput input)
    {
        var roots = TreeNode.Build(input.Lines.Select(s => (s, Card(s.Text))), input);
        if (roots.Count == 0) return null;
        var svg = new Svg();
        const double W = 210, Gap = 14;
        double x = 0;
        foreach (var column in roots)
        {
            var cards = column.Children.SelectMany(c => c.All()).ToList();
            double y = 44;
            var layouts = new List<(TreeNode Card, List<string> Lines, double H)>();
            foreach (var card in cards)
            {
                var lines = Txt.Wrap(card.Text, W - 30, 13);
                double h = Svg.LinesHeight(lines.Count) + 16 + (card.Extra.Length > 0 ? 18 : 0);
                layouts.Add((card, lines, h));
            }
            double height = Math.Max(120, 44 + layouts.Sum(l => l.H + 10) + 4);
            svg.Rect(x, 0, W, height, Pal.ClusterFill, Pal.Grid, 1, 6);
            svg.Text(x + W / 2, 26, Txt.Fit(column.Text, W - 16, 14, true), size: 14, bold: true);
            foreach (var (card, lines, h) in layouts)
            {
                svg.Rect(x + 8, y, W - 16, h, Pal.Bg, Pal.Grid, 1, 4);
                string? priority = Regex.Match(card.Extra, @"priority:([^|]*)") is { Success: true } p ? p.Groups[1].Value.Trim().ToLowerInvariant() : null;
                string? mark = priority switch { "very high" => Pal.Red, "high" => "#e8833a", "low" => Pal.Accent, "very low" => Pal.Faint, _ => null };
                if (mark is not null) svg.Rect(x + 8, y, 4, h, mark, null, 0);
                svg.Lines(x + W / 2, y + 8 + Svg.LinesHeight(lines.Count) / 2, lines);
                if (card.Extra.Length > 0)
                {
                    var parts = card.Extra.Split('|').Where(e => !e.StartsWith("priority:", StringComparison.Ordinal)).Select(e => e[(e.IndexOf(':') + 1)..]).ToList();
                    if (parts.Count > 0) svg.Text(x + 18, y + h - 8, Txt.Fit(string.Join(" · ", parts), W - 40, 11), "start", Pal.Dim, 11);
                }
                y += h + 10;
            }
            x += W + Gap;
        }
        svg.Title(input.Title);
        return svg.Finish("kanban", input.Label, input.AccDescr);
    }

    private static TreeNode Card(string text)
    {
        string extra = "";
        var meta = Regex.Match(text, @"@\{(?<meta>[^}]*)\}\s*$");
        if (meta.Success)
        {
            var props = Flowchart.Meta(meta.Groups["meta"].Value);
            extra = string.Join("|", new[] { "ticket", "assigned", "priority" }.Where(props.ContainsKey).Select(k => k + ":" + props[k]));
            text = text[..meta.Index].Trim();
        }
        var node = Mindmap.Parse(text);
        node.Extra = extra;
        return node;
    }
}

/// <summary>Treemaps: sections and leaves with values, as nested rectangles in proportion to their values.</summary>
internal static class Treemap
{
    public static string? Render(DiagramInput input)
    {
        var parsed = new List<(Stmt, TreeNode)>();
        var values = new Dictionary<TreeNode, double>();
        foreach (var s in input.Lines)
        {
            var m = Regex.Match(s.Text, @"^(?<name>""[^""]*""|'[^']*'|[^:]+?)\s*(?::\s*(?<value>[^\s:]+))?\s*(?::::\S+)?$");
            if (!m.Success) { input.Unknown(s); continue; }
            if (Regex.IsMatch(s.Text, @"^(classDef)\s")) continue;
            var node = new TreeNode { Text = Txt.Label(m.Groups["name"].Value.Trim('\'')) };
            if (m.Groups["value"].Success)
            {
                if (Num.TryParse(m.Groups["value"].Value, out double v) && v >= 0) values[node] = v;
                else input.Bad(s, m.Groups["value"].Value);
            }
            parsed.Add((s, node));
        }
        var roots = TreeNode.Build(parsed, input);
        if (roots.Count == 0) return null;
        double Value(TreeNode n) => n.Children.Count == 0 ? values.GetValueOrDefault(n) : n.Children.Sum(Value);
        var svg = new Svg();
        const double W = 860, H = 500;
        void Layout(List<TreeNode> items, double x, double y, double w, double h, int depth, int colour)
        {
            var list = items.Where(n => Value(n) > 0).OrderByDescending(Value).ToList();
            double total = list.Sum(Value);
            if (total <= 0 || w < 2 || h < 2) return;
            foreach (var (n, rect) in Squarify(list, Value, total, x, y, w, h))
            {
                int c = depth == 0 ? list.IndexOf(n) : colour;
                var (rx, ry, rw, rh) = rect;
                if (n.Children.Count > 0)
                {
                    svg.Rect(rx, ry, rw, rh, Pal.Soft(c, 0.85 - depth * 0.1), Pal.Bg, 2);
                    double head = rh > 40 ? 20 : 0;
                    if (head > 0) svg.Text(rx + 6, ry + 15, Txt.Fit(n.Text, rw - 10, 12, true), "start", size: 12, bold: true);
                    if (depth < 8) Layout(n.Children, rx + 3, ry + head + 2, rw - 6, rh - head - 5, depth + 1, c);
                }
                else
                {
                    svg.Rect(rx, ry, rw, rh, Pal.Soft(c, 0.35 + Math.Min(0.4, depth * 0.1)), Pal.Bg, 2, title: $"{n.Text}: {Num.Short(Value(n))}");
                    if (rw > 30 && rh > 18) svg.Text(rx + rw / 2, ry + rh / 2 + (rh > 36 ? -2 : 4), Txt.Fit(n.Text, rw - 8, 12), size: 12, bold: true);
                    if (rw > 30 && rh > 36) svg.Text(rx + rw / 2, ry + rh / 2 + 14, Num.Short(Value(n)), size: 11);
                }
            }
        }
        Layout(roots, 0, 0, W, H, 0, 0);
        svg.Title(input.Title);
        return svg.Finish("treemap", input.Label, input.AccDescr);
    }

    /// <summary>Rectangles for the items, as near to squares as the order allows (Bruls, Huizing, van Wijk).</summary>
    private static IEnumerable<(TreeNode, (double X, double Y, double W, double H))> Squarify(List<TreeNode> items, Func<TreeNode, double> value,
        double total, double x, double y, double w, double h)
    {
        var result = new List<(TreeNode, (double, double, double, double))>();
        double scale = w * h / total;
        int i = 0;
        while (i < items.Count)
        {
            double side = Math.Min(w, h);
            var row = new List<TreeNode> { items[i] };
            double Worst(List<TreeNode> r)
            {
                double sum = r.Sum(value) * scale, max = r.Max(value) * scale, min = r.Min(value) * scale;
                return Math.Max(side * side * max / (sum * sum), sum * sum / (side * side * min));
            }
            int j = i + 1;
            while (j < items.Count && Worst([.. row, items[j]]) <= Worst(row)) row.Add(items[j++]);
            double area = row.Sum(value) * scale;
            double thickness = area / side;
            double offset = 0;
            foreach (var n in row)
            {
                double length = value(n) * scale / thickness;
                result.Add(w >= h ? (n, (x, y + offset, thickness, length)) : (n, (x + offset, y, length, thickness)));
                offset += length;
            }
            if (w >= h) { x += thickness; w -= thickness; } else { y += thickness; h -= thickness; }
            i = j;
        }
        return result;
    }
}

/// <summary>Tree views: files and folders by indentation (or the lines of <c>tree</c>'s output), folders ending in
/// <c>/</c>, descriptions after <c>##</c>.</summary>
internal static class TreeView
{
    public static string? Render(DiagramInput input)
    {
        var parsed = new List<(Stmt, TreeNode)>();
        foreach (var s in input.Lines)
        {
            // "├── name": the drawing characters give the depth.
            string text = s.Text;
            int indent = s.Indent;
            var drawn = Regex.Match(text, @"^(?<lead>(?:[│|]\s*|\s)*)(?:[├└`]──\s*)");
            if (drawn.Success && drawn.Length > 0) { indent += drawn.Length; text = text[drawn.Length..]; }
            string description = "";
            int hash = text.IndexOf("##", StringComparison.Ordinal);
            if (hash >= 0) { description = text[(hash + 2)..].Trim(); text = text[..hash].Trim(); }
            text = Regex.Replace(text, @"\s*(:::\S+|icon\([^)]*\))", "").Trim();
            parsed.Add((s with { Indent = indent }, new TreeNode { Text = text, Extra = description }));
        }
        var roots = TreeNode.Build(parsed, input);
        if (roots.Count == 0) return null;
        var svg = new Svg();
        double y = 0;
        void Draw(TreeNode n, int depth)
        {
            double x = depth * 22;
            n.X = x; n.Y = y;
            bool folder = n.Text.EndsWith('/') || n.Children.Count > 0;
            if (folder)
            {
                svg.Path($"M{Txt.F(x)},{Txt.F(y - 9)} h6 l2,2 h8 v10 h-16 Z", "#f0c75e", "#bf8700", 1, extent: [new(x, y - 9), new(x + 16, y + 3)]);
            }
            else
            {
                svg.Path($"M{Txt.F(x + 2)},{Txt.F(y - 10)} h8 l4,4 v10 h-12 Z", Pal.Bg, Pal.Dim, 1, extent: [new(x + 2, y - 10), new(x + 14, y + 4)]);
            }
            svg.Text(x + 22, y, n.Text, "start", bold: folder);
            if (n.Extra.Length > 0) svg.Text(x + 34 + Txt.Width(n.Text, 13, folder), y, n.Extra, "start", Pal.Dim, 12, italic: true);
            y += 24;
            foreach (var c in n.Children)
            {
                double fromY = n.Y + 5;
                Draw(c, depth + 1);
                svg.Path($"M{Txt.F(x + 8)},{Txt.F(fromY)} V{Txt.F(c.Y - 4)} H{Txt.F(c.X - 3)}", null, Pal.Faint, 1);
            }
        }
        foreach (var r in roots) Draw(r, 0);
        svg.Title(input.Title);
        return svg.Finish("treeview", input.Label, input.AccDescr);
    }
}

/// <summary>Ishikawa (fishbone) diagrams: the problem at the head, the categories as bones above and below the spine,
/// their causes, and the causes' own causes.</summary>
internal static class Ishikawa
{
    public static string? Render(DiagramInput input)
    {
        var roots = TreeNode.Build(input.Lines.Select(s => (s, new TreeNode { Text = Txt.Label(s.Text) })), input);
        if (roots.Count == 0) return null;
        var head = roots[0];
        var categories = head.Children.Concat(roots.Skip(1)).ToList();
        var svg = new Svg();
        // Each bone as wide as its causes' texts; bones in pairs above and below.
        double CauseWidth(TreeNode c) => Math.Max(Txt.Width(c.Text, 12), c.Children.Count == 0 ? 0 : c.Children.Max(d => Txt.Width(d.Text, 11)) + 14) + 10;
        double BoneHeight(TreeNode cat) => Math.Max(90, 30 + cat.Children.Sum(c => 20 + c.Children.Count * 15));
        int pairs = (categories.Count + 1) / 2;
        var pairWidth = new double[pairs];
        for (int k = 0; k < categories.Count; k++)
        {
            var cat = categories[k];
            double w = Math.Max(Txt.Width(cat.Text, 13, true) + 20, cat.Children.Count == 0 ? 0 : cat.Children.Max(CauseWidth) + BoneHeight(cat) * 0.45);
            pairWidth[k / 2] = Math.Max(pairWidth[k / 2], w + 30);
        }
        double spineLength = pairWidth.Sum() + 40;
        double up = categories.Where((_, k) => k % 2 == 0).Select(BoneHeight).DefaultIfEmpty(60).Max();
        double down = categories.Where((_, k) => k % 2 == 1).Select(BoneHeight).DefaultIfEmpty(60).Max();
        svg.Line(0, 0, spineLength, 0, Pal.Ink, 3);
        var headLines = Txt.Wrap(head.Text, 160, 14, true);
        double hw = Txt.Width(headLines, 14, true) + 30, hh = Svg.LinesHeight(headLines.Count, 14) + 20;
        svg.Polygon([new(spineLength, -hh / 2), new(spineLength + hw, -hh / 2), new(spineLength + hw + 16, 0), new(spineLength + hw, hh / 2), new(spineLength, hh / 2)],
            Pal.RedSoft, Pal.Red, 1.5);
        svg.Lines(spineLength + hw / 2 + 4, 0, headLines, size: 14, bold: true);
        double x = 20;
        for (int p = 0; p < pairs; p++)
        {
            double joint = x + pairWidth[p];
            for (int side = 0; side < 2; side++)
            {
                int k = p * 2 + side;
                if (k >= categories.Count) break;
                var cat = categories[k];
                double dir = side == 0 ? -1 : 1, height = side == 0 ? up : down;
                double slant = height * 0.45;
                Pt top = new(joint - slant, dir * height), bottom = new(joint, 0);
                svg.Line(top.X, top.Y, bottom.X, bottom.Y, Pal.Cat(k), 2.5);
                double tw = Txt.Width(cat.Text, 13, true) + 16;
                svg.Rect(top.X - tw / 2, top.Y + (dir < 0 ? -26 : 2), tw, 24, Pal.Soft(k, 0.7), Pal.Cat(k), 1, 4);
                svg.Text(top.X, top.Y + (dir < 0 ? -9 : 19), cat.Text, bold: true);
                // Causes along the bone, from its far end toward the spine.
                double along = 24;
                foreach (var cause in cat.Children)
                {
                    double fy = dir * (height - along), fx = joint - slant * (height - along) / height;
                    double len = CauseWidth(cause);
                    svg.Line(fx - len, fy, fx, fy, Pal.Cat(k), 1.2);
                    svg.Text(fx - len, fy - 4, cause.Text, "start", size: 12);
                    double sub = fy + 13;
                    foreach (var detail in cause.Children)
                    {
                        svg.Text(fx - len + 12, sub, "– " + detail.Text, "start", Pal.Dim, 11);
                        sub += 15;
                    }
                    along += 20 + cause.Children.Count * 15;
                }
            }
            x = joint;
        }
        svg.Title(input.Title);
        return svg.Finish("ishikawa", input.Label, input.AccDescr);
    }
}
