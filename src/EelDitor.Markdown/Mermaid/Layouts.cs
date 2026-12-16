using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>Packet diagrams: fields of bits (<c>0-15: "…"</c>, <c>+16: "…"</c>), 32 bits a row.</summary>
internal static class Packet
{
    public static string? Render(DiagramInput input)
    {
        var fields = new List<(int From, int To, string Label)>();
        int next = 0;
        foreach (var s in input.Lines)
        {
            var m = Regex.Match(s.Text, @"^(?:(?<from>\d+)(?:-(?<to>\d+))?|\+(?<count>\d+))\s*:\s*(?<label>""[^""]*""|.+)$");
            if (!m.Success) { input.Unknown(s); continue; }
            int from, to;
            if (m.Groups["count"].Success)
            {
                if (!int.TryParse(m.Groups["count"].Value, out int count) || count < 1 || count > 100_000) { input.Bad(s, m.Groups["count"].Value); continue; }
                from = next; to = next + count - 1;
            }
            else
            {
                if (!int.TryParse(m.Groups["from"].Value, out from) || from > 1_000_000) { input.Bad(s, m.Groups["from"].Value); continue; }
                to = from;
                if (m.Groups["to"].Success && (!int.TryParse(m.Groups["to"].Value, out to) || to < from || to > 1_000_000)) { input.Bad(s, m.Groups["to"].Value); continue; }
            }
            if (to - from > 100_000 || fields.Count >= 500) { input.TooLarge(s, 500); break; }
            fields.Add((from, to, Txt.Label(m.Groups["label"].Value)));
            next = to + 1;
        }
        if (fields.Count == 0) return null;
        var svg = new Svg();
        const int Bits = 32;
        const double BitW = 26, RowH = 40, RowGap = 18;
        int rows = 0;
        foreach (var (from, to, label) in fields)
        {
            for (int start = from; start <= to && rows < 400;)
            {
                int row = start / Bits;
                int end = Math.Min(to, (row + 1) * Bits - 1);
                double x = start % Bits * BitW, y = row * (RowH + RowGap), w = (end - start + 1) * BitW;
                svg.Rect(x, y, w, RowH, Pal.AccentSoft, Pal.Accent, 1.2, title: $"{label}: {from}–{to}");
                svg.Text(x + w / 2, y + RowH / 2 + 4, Txt.Fit(label, w - 6, 12), size: 12);
                svg.Text(x + 2, y - 3, start.ToString(System.Globalization.CultureInfo.InvariantCulture), "start", Pal.Dim, 9);
                if (end > start) svg.Text(x + w - 2, y - 3, end.ToString(System.Globalization.CultureInfo.InvariantCulture), "end", Pal.Dim, 9);
                rows = Math.Max(rows, row + 1);
                start = end + 1;
            }
        }
        svg.Title(input.Title);
        return svg.Finish("packet", input.Label, input.AccDescr);
    }
}

/// <summary>Sankey diagrams: flows given as CSV lines (source, target, value), nodes in columns by their place in the
/// flow, bands as wide as their values.</summary>
internal static class Sankey
{
    public static string? Render(DiagramInput input)
    {
        var links = new List<(int A, int B, double Value)>();
        var names = new List<string>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        int Node(string name)
        {
            if (!index.TryGetValue(name, out int i)) { i = names.Count; names.Add(name); index[name] = i; }
            return i;
        }
        foreach (var s in input.Lines)
        {
            var cells = Csv(s.Text);
            if (cells.Count != 3 || !Num.TryParse(cells[2], out double value) || value < 0) { input.Unknown(s); continue; }
            if (links.Count >= 2000 || names.Count >= 500) { input.TooLarge(s, 2000); break; }
            links.Add((Node(cells[0]), Node(cells[1]), value));
        }
        if (links.Count == 0) return null;
        int n = names.Count;
        // Columns: the longest way from a source (cycles cut).
        var column = new int[n];
        for (int pass = 0; pass < n; pass++)
        {
            bool changed = false;
            foreach (var (a, b, _) in links)
                if (a != b && column[b] < column[a] + 1 && column[a] + 1 < n) { column[b] = column[a] + 1; changed = true; }
            if (!changed) break;
        }
        // Nodes with nothing going out sit in the last column.
        int last = column.Max();
        for (int i = 0; i < n; i++) if (!links.Any(l => l.A == i)) column[i] = last;
        var size = new double[n];
        for (int i = 0; i < n; i++)
            size[i] = Math.Max(links.Where(l => l.B == i).Sum(l => l.Value), links.Where(l => l.A == i).Sum(l => l.Value));
        const double H = 420, Gap = 14, NodeW = 14;
        double colW = Math.Max(160, names.Max(x => Txt.Width(x, 12)) + 60);
        double scale = double.PositiveInfinity;
        for (int c = 0; c <= last; c++)
        {
            var members = Enumerable.Range(0, n).Where(i => column[i] == c).ToList();
            double total = members.Sum(i => size[i]);
            if (total > 0) scale = Math.Min(scale, (H - Gap * (members.Count - 1)) / total);
        }
        if (!double.IsFinite(scale) || scale <= 0) scale = 1;
        var top = new double[n];
        for (int c = 0; c <= last; c++)
        {
            double y = 0;
            foreach (int i in Enumerable.Range(0, n).Where(i => column[i] == c))
            {
                top[i] = y;
                y += Math.Max(1, size[i] * scale) + Gap;
            }
        }
        var svg = new Svg();
        var outUsed = new double[n];
        var inUsed = new double[n];
        foreach (var (a, b, value) in links.OrderBy(l => top[l.A]).ThenBy(l => top[l.B]))
        {
            double w = value * scale;
            double x0 = column[a] * colW + NodeW, x1 = column[b] * colW;
            double y0 = top[a] + outUsed[a], y1 = top[b] + inUsed[b];
            outUsed[a] += w; inUsed[b] += w;
            if (a == b || x1 <= x0) continue;
            double mx = (x0 + x1) / 2;
            string F(double v) => Txt.F(v);
            string d = $"M{F(x0)},{F(y0)} C{F(mx)},{F(y0)} {F(mx)},{F(y1)} {F(x1)},{F(y1)} L{F(x1)},{F(y1 + w)} C{F(mx)},{F(y1 + w)} {F(mx)},{F(y0 + w)} {F(x0)},{F(y0 + w)} Z";
            svg.Path(d, Pal.Cat(a), null, 0, extent: [new(x0, y0), new(x1, y1 + w)], title: $"{names[a]} → {names[b]}: {Num.Short(value)}", opacity: 0.4);
        }
        for (int i = 0; i < n; i++)
        {
            double x = column[i] * colW, h = Math.Max(1, size[i] * scale);
            svg.Rect(x, top[i], NodeW, h, Pal.Cat(i), null, 0, title: $"{names[i]}: {Num.Short(size[i])}");
            svg.Text(x + NodeW + 6, top[i] + h / 2 + 4, $"{names[i]} {Num.Short(size[i])}", "start", size: 12);
        }
        svg.Title(input.Title);
        return svg.Finish("sankey", input.Label, input.AccDescr);
    }

    private static List<string> Csv(string line)
    {
        var cells = new List<string>();
        var cell = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else cell.Append(c);
        }
        cells.Add(cell.ToString().Trim());
        return cells;
    }
}

/// <summary>Block diagrams: blocks in rows of <c>columns</c>, wider ones (<c>a:2</c>), gaps (<c>space</c>), nested
/// blocks (<c>block:id … end</c>), the shapes of flowcharts, block arrows, and links between blocks.</summary>
internal static class Block
{
    private sealed class Item
    {
        public string Id = "";
        public string Text = "";
        public NodeShape Shape = NodeShape.Rect;
        public int Span = 1;
        public bool Space;
        public string? Arrow;
        public int Columns = -1;
        public List<Item> Children = [];
        public Item? Parent;
        public Dictionary<string, string> Style = [];
        public List<string> Classes = [];
        public double X, Y, W, H;
    }

    private static readonly Regex Token = new(@"\G\s*(?<id>[^\s\[\](){}<>:""@]+)(?<shape>\(\(\(.*?\)\)\)|\(\[.*?\]\)|\[\[.*?\]\]|\[\(.*?\)\]|\(\(.*?\)\)|\{\{.*?\}\}|\[/.*?[/\\]\]|\[\\.*?[/\\]\]|>.*?\]|\[.*?\]|\(.*?\)|\{.*?\}|<\[.*?\]>\s*\([^)]*\))?(?::(?<span>\d+))?", RegexOptions.Compiled);
    private static readonly Regex Link = new(@"^(?<a>[^\s-]+)\s*(?:--\s*""(?<label>[^""]*)""\s*)?(?<op>-->|---|==>|-\.->|--x|--o)\s*(?<b>[^\s]+)$", RegexOptions.Compiled);

    public static string? Render(DiagramInput input)
    {
        var root = new Item { Columns = -1 };
        var current = root;
        var byId = new Dictionary<string, Item>(StringComparer.Ordinal);
        var links = new List<(string A, string B, string Label, string Op, Stmt Line)>();
        var classDefs = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        int count = 0;
        foreach (var s in input.Lines)
        {
            string t = s.Text;
            Match m;
            if ((m = Regex.Match(t, @"^columns\s+(?<n>\d+|auto)$")).Success)
            {
                current.Columns = m.Groups["n"].Value == "auto" ? -1 : Num.Int(m.Groups["n"].Value, 1, 100);
                continue;
            }
            if ((m = Regex.Match(t, @"^block(?::(?<id>[^\s:\[]+))?(?<label>\[[^\]]*\])?(?::(?<span>\d+))?$")).Success)
            {
                var b = new Item { Id = m.Groups["id"].Value, Parent = current, Span = m.Groups["span"].Success ? Num.Int(m.Groups["span"].Value, 1, 100) : 1 };
                if (m.Groups["label"].Success) b.Text = Txt.Label(m.Groups["label"].Value[1..^1]);
                current.Children.Add(b);
                if (b.Id.Length > 0) byId[b.Id] = b;
                current = b;
                continue;
            }
            if (t == "end") { if (current.Parent is not null) current = current.Parent; else input.Unknown(s); continue; }
            if ((m = Regex.Match(t, @"^classDef\s+(?<name>\S+)\s+(?<props>.+)$")).Success) { classDefs[m.Groups["name"].Value] = Flowchart.Props(m.Groups["props"].Value); continue; }
            if ((m = Regex.Match(t, @"^class\s+(?<ids>\S+)\s+(?<name>\S+)$")).Success)
            {
                foreach (var id in m.Groups["ids"].Value.Split(',')) if (byId.TryGetValue(id, out var it)) it.Classes.Add(m.Groups["name"].Value);
                continue;
            }
            if ((m = Regex.Match(t, @"^style\s+(?<id>\S+)\s+(?<props>.+)$")).Success)
            {
                if (byId.TryGetValue(m.Groups["id"].Value, out var it)) foreach (var p in Flowchart.Props(m.Groups["props"].Value)) it.Style[p.Key] = p.Value;
                continue;
            }
            if ((m = Link.Match(t)).Success)
            {
                links.Add((m.Groups["a"].Value, m.Groups["b"].Value, Txt.Label(m.Groups["label"].Value), m.Groups["op"].Value, s));
                continue;
            }
            // Blocks on a line.
            int k = 0;
            var found = new List<Item>();
            while (k < t.Length)
            {
                var tok = Token.Match(t, k);
                if (!tok.Success || tok.Length == 0) break;
                k = tok.Index + tok.Length;
                string id = tok.Groups["id"].Value;
                var item = new Item { Id = id, Text = id, Parent = current };
                if (tok.Groups["span"].Success) item.Span = Num.Int(tok.Groups["span"].Value, 1, 100);
                if (id == "space") item.Space = true;
                if (tok.Groups["shape"].Success && tok.Groups["shape"].Value.Length > 0) Shape(item, tok.Groups["shape"].Value);
                found.Add(item);
            }
            while (k < t.Length && char.IsWhiteSpace(t[k])) k++;
            if (k < t.Length || found.Count == 0) { input.Unknown(s); continue; }
            foreach (var item in found)
            {
                if (++count > 1000) { input.TooLarge(s, 1000); break; }
                if (!item.Space && byId.TryGetValue(item.Id, out var existing) && item.Text == item.Id) { item.Text = existing.Text; item.Shape = existing.Shape; }
                current.Children.Add(item);
                if (!item.Space) byId[item.Id] = item;
            }
        }
        if (root.Children.Count == 0) return null;
        Measure(root);
        root.X = 0; root.Y = 0;
        Place(root);
        var svg = new Svg();
        Draw(svg, root, classDefs, true);
        foreach (var (a, b, label, op, line) in links)
        {
            if (!byId.TryGetValue(a, out var ia)) { input.Undefined(line, a); continue; }
            if (!byId.TryGetValue(b, out var ib)) { input.Undefined(line, b); continue; }
            var na = new GraphLayout.Node { X = ia.X + ia.W / 2, Y = ia.Y + ia.H / 2, W = ia.W, H = ia.H, Shape = Shapes.Outline(ia.Shape) };
            var nb = new GraphLayout.Node { X = ib.X + ib.W / 2, Y = ib.Y + ib.H / 2, W = ib.W, H = ib.H, Shape = Shapes.Outline(ib.Shape) };
            var p0 = GraphLayout.Clip(na, new(nb.X, nb.Y));
            var p1 = GraphLayout.Clip(nb, new(na.X, na.Y));
            var end = op switch { "--x" => Marker.Cross, "--o" => Marker.Circle, "---" => Marker.None, _ => Marker.Arrow };
            Shapes.Edge(svg, [p0, p1], Pal.Dim, op == "==>" ? 3 : 1.4, op == "-.->" ? "4 3" : null, Marker.None, end,
                label.Length > 0 ? Txt.Wrap(label, 140, 12) : null, Shapes.Middle([p0, p1]));
        }
        svg.Title(input.Title);
        return svg.Finish("block", input.Label, input.AccDescr);
    }

    private static void Shape(Item item, string shape)
    {
        var arrow = Regex.Match(shape, @"^<\[(?<text>.*?)\]>\s*\((?<dir>[^)]*)\)$");
        if (arrow.Success)
        {
            item.Text = Txt.Label(arrow.Groups["text"].Value);
            item.Arrow = arrow.Groups["dir"].Value.Trim().ToLowerInvariant();
            return;
        }
        (string Open, string Close, NodeShape Shape)[] brackets =
        [
            ("(((", ")))", NodeShape.DoubleCircle), ("([", "])", NodeShape.Stadium), ("[[", "]]", NodeShape.Subroutine), ("[(", ")]", NodeShape.Cylinder),
            ("((", "))", NodeShape.Circle), ("{{", "}}", NodeShape.Hexagon), ("[/", "/]", NodeShape.LeanRight), ("[\\", "\\]", NodeShape.LeanLeft),
            ("[/", "\\]", NodeShape.TrapBottom), ("[\\", "/]", NodeShape.TrapTop), (">", "]", NodeShape.Asymmetric), ("[", "]", NodeShape.Rect),
            ("(", ")", NodeShape.Rounded), ("{", "}", NodeShape.Diamond),
        ];
        foreach (var (open, close, s) in brackets)
        {
            if (!shape.StartsWith(open, StringComparison.Ordinal) || !shape.EndsWith(close, StringComparison.Ordinal) || shape.Length < open.Length + close.Length) continue;
            item.Text = Txt.Label(shape[open.Length..^close.Length]);
            item.Shape = s;
            return;
        }
    }

    private static void Measure(Item item)
    {
        if (item.Children.Count == 0 && item.Parent is not null)
        {
            if (item.Space) { (item.W, item.H) = (40, 40); return; }
            var lines = Txt.Wrap(item.Text, 200);
            var (w, h) = Shapes.Size(item.Shape, Txt.Width(lines), Svg.LinesHeight(lines.Count));
            (item.W, item.H) = item.Arrow is not null ? (Txt.Width(lines) + 60, Svg.LinesHeight(lines.Count) + 30) : (Math.Max(60, w), Math.Max(40, h));
            return;
        }
        foreach (var c in item.Children) Measure(c);
        int columns = item.Columns > 0 ? item.Columns : Math.Max(1, item.Children.Sum(c => Math.Min(c.Span, 100)));
        double cell = item.Children.Max(c => c.W / Math.Min(c.Span, columns));
        foreach (var c in item.Children) c.W = Math.Max(c.W, cell * Math.Min(c.Span, columns) + 10 * (Math.Min(c.Span, columns) - 1));
        // Rows of the grid.
        double width = 0, height = 0, rowH = 0, x = 0;
        int col = 0;
        foreach (var c in item.Children)
        {
            int span = Math.Min(c.Span, columns);
            if (col + span > columns) { height += rowH + 10; rowH = 0; x = 0; col = 0; }
            x += c.W + 10;
            col += span;
            rowH = Math.Max(rowH, c.H);
            width = Math.Max(width, x - 10);
        }
        height += rowH;
        double pad = item.Parent is null ? 0 : 10;
        item.W = width + 2 * pad;
        item.H = height + 2 * pad;
    }

    private static void Place(Item item)
    {
        int columns = item.Columns > 0 ? item.Columns : Math.Max(1, item.Children.Sum(c => Math.Min(c.Span, 100)));
        double pad = item.Parent is null ? 0 : 10;
        double x = item.X + pad, y = item.Y + pad, rowH = 0;
        int col = 0;
        foreach (var c in item.Children)
        {
            int span = Math.Min(c.Span, columns);
            if (col + span > columns) { y += rowH + 10; rowH = 0; x = item.X + pad; col = 0; }
            c.X = x; c.Y = y;
            rowH = Math.Max(rowH, c.H);
            x += c.W + 10;
            col += span;
        }
        // Each row's blocks as tall as the row.
        foreach (var c in item.Children)
        {
            double row = item.Children.Where(o => Math.Abs(o.Y - c.Y) < 0.5).Max(o => o.H);
            if (c.Children.Count == 0) { c.Y += (row - c.H) / 2; }
            else c.H = row;
            if (c.Children.Count > 0) Place(c);
        }
    }

    private static void Draw(Svg svg, Item item, Dictionary<string, Dictionary<string, string>> classDefs, bool root)
    {
        if (!root && item.Children.Count > 0)
            svg.Rect(item.X, item.Y, item.W, item.H, Pal.ClusterFill, Pal.Grid, 1, 4);
        foreach (var c in item.Children)
        {
            if (c.Children.Count > 0) { Draw(svg, c, classDefs, false); continue; }
            if (c.Space) continue;
            var style = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cls in c.Classes) if (classDefs.TryGetValue(cls, out var props)) foreach (var p in props) style[p.Key] = p.Value;
            foreach (var p in c.Style) style[p.Key] = p.Value;
            string fill = Pal.User(style.GetValueOrDefault("fill")) ?? Pal.AccentSoft, stroke = Pal.User(style.GetValueOrDefault("stroke")) ?? Pal.Accent;
            double cx = c.X + c.W / 2, cy = c.Y + c.H / 2;
            if (c.Arrow is { } dir) Arrow(svg, c, dir, fill, stroke);
            else Shapes.Draw(svg, c.Shape, cx, cy, c.W, c.H, fill, stroke, 1.3);
            svg.Lines(cx, cy, Txt.Wrap(c.Text, Math.Max(40, c.W - 20)), fill: Pal.User(style.GetValueOrDefault("color")) ?? Pal.Ink);
        }
    }

    private static void Arrow(Svg svg, Item c, string dir, string fill, string stroke)
    {
        double x = c.X, y = c.Y, w = c.W, h = c.H, t = h * 0.25, head = Math.Min(24, w / 3);
        List<Pt> pts = dir switch
        {
            "left" => [new(x, y + h / 2), new(x + head, y), new(x + head, y + t), new(x + w, y + t), new(x + w, y + h - t), new(x + head, y + h - t), new(x + head, y + h)],
            "up" => [new(x + w / 2, y), new(x + w, y + head), new(x + w - w * 0.25, y + head), new(x + w - w * 0.25, y + h), new(x + w * 0.25, y + h), new(x + w * 0.25, y + head), new(x, y + head)],
            "down" => [new(x + w / 2, y + h), new(x + w, y + h - head), new(x + w - w * 0.25, y + h - head), new(x + w - w * 0.25, y), new(x + w * 0.25, y), new(x + w * 0.25, y + h - head), new(x, y + h - head)],
            "x" or "y" => [new(x, y + h / 2), new(x + head, y), new(x + head, y + t), new(x + w - head, y + t), new(x + w - head, y), new(x + w, y + h / 2), new(x + w - head, y + h), new(x + w - head, y + h - t), new(x + head, y + h - t), new(x + head, y + h)],
            _ => [new(x + w, y + h / 2), new(x + w - head, y), new(x + w - head, y + t), new(x, y + t), new(x, y + h - t), new(x + w - head, y + h - t), new(x + w - head, y + h)],
        };
        svg.Polygon(pts, fill, stroke, 1.3);
    }
}
