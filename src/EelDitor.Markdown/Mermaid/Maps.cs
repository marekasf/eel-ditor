using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>Architecture diagrams: services and junctions on a grid placed by the sides their edges leave from
/// (<c>a:R -- L:b</c> puts b right of a), groups (nested) around their members, edges with arrows; the icons as simple
/// pictures (cloud, database, disk, internet, server).</summary>
internal static class Architecture
{
    private sealed class Service
    {
        public required string Id;
        public string Label = "", Icon = "";
        public int Group = -1;
        public bool Junction;
        public int Gx = int.MinValue, Gy;
    }

    public static string? Render(DiagramInput input)
    {
        var services = new List<Service>();
        var byId = new Dictionary<string, Service>(StringComparer.Ordinal);
        var groups = new List<(string Id, string Label, string Icon, int Parent)>();
        var edges = new List<(string A, char SideA, string B, char SideB, bool ArrowA, bool ArrowB, string Label)>();
        int GroupIndex(string id) => groups.FindIndex(g => g.Id == id);
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^(?<kind>group|service)\s+(?<id>[^\s(\[]+)\s*(?:\((?<icon>[^)]*)\))?\s*(?:\[(?<label>[^\]]*)\])?\s*(?:in\s+(?<parent>\S+))?$")).Success)
            {
                string id = m.Groups["id"].Value;
                int parent = m.Groups["parent"].Success ? GroupIndex(m.Groups["parent"].Value) : -1;
                if (m.Groups["parent"].Success && parent < 0) input.Undefined(s, m.Groups["parent"].Value);
                if (m.Groups["kind"].Value == "group") { groups.Add((id, Txt.Label(m.Groups["label"].Value), m.Groups["icon"].Value, parent)); continue; }
                if (services.Count >= 500) { input.TooLarge(s, 500); continue; }
                var sv = new Service { Id = id, Label = m.Groups["label"].Success ? Txt.Label(m.Groups["label"].Value) : id, Icon = m.Groups["icon"].Value.ToLowerInvariant(), Group = parent };
                services.Add(sv); byId[id] = sv;
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^junction\s+(?<id>\S+)\s*(?:in\s+(?<parent>\S+))?$")).Success)
            {
                var sv = new Service { Id = m.Groups["id"].Value, Junction = true, Group = m.Groups["parent"].Success ? GroupIndex(m.Groups["parent"].Value) : -1 };
                services.Add(sv); byId[sv.Id] = sv;
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^(?<a>[^\s:{]+)(?:\{group\})?\s*:\s*(?<sa>[LRTB])\s*(?<la><)?-(?:-|\[(?<label>[^\]]*)\]-?)-?(?<lb>>)?\s*(?<sb>[LRTB])\s*:\s*(?<b>[^\s{]+)(?:\{group\})?$")).Success)
            {
                string a = m.Groups["a"].Value, b = m.Groups["b"].Value;
                if (!byId.ContainsKey(a)) { input.Undefined(s, a); continue; }
                if (!byId.ContainsKey(b)) { input.Undefined(s, b); continue; }
                edges.Add((a, m.Groups["sa"].Value[0], b, m.Groups["sb"].Value[0], m.Groups["la"].Success, m.Groups["lb"].Success, Txt.Label(m.Groups["label"].Value)));
                continue;
            }
            input.Unknown(s);
        }
        if (services.Count == 0) return null;

        // Grid places: along the edges, each in the direction its side says.
        var taken = new HashSet<(int, int)>();
        (int, int) Free(int x, int y, int dx, int dy)
        {
            if (dx == 0 && dy == 0) dy = 1;
            while (taken.Contains((x, y))) { x += dx; y += dy; }
            return (x, y);
        }
        int nextRow = 0;
        foreach (var start in services)
        {
            if (start.Gx != int.MinValue) continue;
            (start.Gx, start.Gy) = Free(0, nextRow, 1, 0);
            taken.Add((start.Gx, start.Gy));
            var queue = new Queue<Service>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                foreach (var (a, sa, b, sb, _, _, _) in edges)
                {
                    Service? other = null;
                    char side = ' ';
                    if (a == v.Id && byId[b].Gx == int.MinValue) { other = byId[b]; side = sa; }
                    else if (b == v.Id && byId[a].Gx == int.MinValue) { other = byId[a]; side = sb; }
                    if (other is null) continue;
                    var (dx, dy) = side switch { 'R' => (1, 0), 'L' => (-1, 0), 'T' => (0, -1), _ => (0, 1) };
                    (other.Gx, other.Gy) = Free(v.Gx + dx, v.Gy + dy, dx, dy);
                    taken.Add((other.Gx, other.Gy));
                    queue.Enqueue(other);
                }
            }
            nextRow = taken.Max(t => t.Item2) + 1;
        }
        int minX = services.Min(s => s.Gx), minY = services.Min(s => s.Gy);
        const double CellW = 170, CellH = 140, Icon = 52;
        Pt Center(Service s) => new((s.Gx - minX) * CellW, (s.Gy - minY) * CellH);

        var svg = new Svg();
        // Groups: around their members and their subgroups, deepest first.
        var depth = groups.Select(g => { int d = 0; for (int p = g.Parent; p >= 0 && d < 50; p = groups[p].Parent) d++; return d; }).ToList();
        var boxes = new (double X0, double Y0, double X1, double Y1)[groups.Count];
        for (int g = 0; g < groups.Count; g++) boxes[g] = (double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        foreach (int g in Enumerable.Range(0, groups.Count).OrderByDescending(g => depth[g]))
        {
            var box = boxes[g];
            foreach (var sv in services.Where(sv => sv.Group == g))
            {
                var c = Center(sv);
                box = (Math.Min(box.X0, c.X - 60), Math.Min(box.Y0, c.Y - Icon / 2 - 34), Math.Max(box.X1, c.X + 60), Math.Max(box.Y1, c.Y + Icon / 2 + 30));
            }
            for (int k = 0; k < groups.Count; k++)
                if (groups[k].Parent == g && double.IsFinite(boxes[k].X0))
                    box = (Math.Min(box.X0, boxes[k].X0 - 12), Math.Min(box.Y0, boxes[k].Y0 - 30), Math.Max(box.X1, boxes[k].X1 + 12), Math.Max(box.Y1, boxes[k].Y1 + 12));
            boxes[g] = box;
        }
        foreach (int g in Enumerable.Range(0, groups.Count).OrderBy(g => depth[g]))
        {
            var (x0, y0, x1, y1) = boxes[g];
            if (!double.IsFinite(x0)) continue;
            svg.Rect(x0, y0, x1 - x0, y1 - y0, Pal.ClusterFill, Pal.Faint, 1.2, 6, "6 4");
            if (groups[g].Icon.Length > 0) DrawIcon(svg, groups[g].Icon, x0 + 16, y0 + 14, 18);
            svg.Text(x0 + (groups[g].Icon.Length > 0 ? 30 : 10), y0 + 19, groups[g].Label, "start", bold: true);
        }
        foreach (var (a, sa, b, sb, arrowA, arrowB, label) in edges)
        {
            Pt pa = Side(Center(byId[a]), sa, byId[a].Junction ? 4 : Icon / 2), pb = Side(Center(byId[b]), sb, byId[b].Junction ? 4 : Icon / 2);
            var points = new List<Pt> { pa };
            // Out of each side straight, then across.
            Pt oa = Out(pa, sa, 16), ob = Out(pb, sb, 16);
            points.Add(oa);
            if (Math.Abs(oa.X - ob.X) > 0.5 && Math.Abs(oa.Y - ob.Y) > 0.5)
                points.Add(sa is 'L' or 'R' ? new(ob.X, oa.Y) : new(oa.X, ob.Y));
            points.Add(ob);
            points.Add(pb);
            var unique = points.Where((p, i) => i == 0 || (p - points[i - 1]).Length > 0.5).ToList();
            var at = Shapes.Middle(unique);
            Shapes.Edge(svg, unique, Pal.Dim, 1.5, null, arrowA ? Marker.Arrow : Marker.None, arrowB ? Marker.Arrow : Marker.None,
                label.Length > 0 ? Txt.Wrap(label, 140, 12) : null, at, curved: false);
        }
        foreach (var sv in services)
        {
            var c = Center(sv);
            if (sv.Junction) { svg.Circle(c.X, c.Y, 4, Pal.Dim, null); continue; }
            svg.Rect(c.X - Icon / 2, c.Y - Icon / 2, Icon, Icon, Pal.AccentSoft, Pal.Accent, 1.3, 8);
            DrawIcon(svg, sv.Icon, c.X, c.Y, Icon * 0.6);
            svg.Lines(c.X, c.Y + Icon / 2 + 8 + Svg.LinesHeight(Txt.Wrap(sv.Label, CellW - 20, 12).Count, 12) / 2, Txt.Wrap(sv.Label, CellW - 20, 12), size: 12);
        }
        svg.Title(input.Title);
        return svg.Finish("architecture", input.Label, input.AccDescr);
    }

    private static Pt Side(Pt c, char side, double r) => side switch
    {
        'L' => new(c.X - r, c.Y), 'R' => new(c.X + r, c.Y), 'T' => new(c.X, c.Y - r), _ => new(c.X, c.Y + r),
    };

    private static Pt Out(Pt p, char side, double by) => side switch
    {
        'L' => new(p.X - by, p.Y), 'R' => new(p.X + by, p.Y), 'T' => new(p.X, p.Y - by), _ => new(p.X, p.Y + by),
    };

    /// <summary>A small picture for an icon's name, centred at (x, y).</summary>
    private static void DrawIcon(Svg svg, string icon, double x, double y, double size)
    {
        double h = size / 2;
        switch (icon)
        {
            case "database":
                Shapes.Draw(svg, NodeShape.Cylinder, x, y, size * 0.8, size, Pal.Bg, Pal.Accent, 1.3);
                break;
            case "disk":
                svg.Rect(x - h, y - h * 0.7, size, size * 0.7, Pal.Bg, Pal.Accent, 1.3, 3);
                svg.Circle(x + h * 0.6, y, 2, Pal.Accent, null);
                break;
            case "internet":
                svg.Circle(x, y, h, Pal.Bg, Pal.Accent, 1.3);
                svg.Ellipse(x, y, h * 0.45, h, null, Pal.Accent, 1);
                svg.Line(x - h, y, x + h, y, Pal.Accent, 1);
                break;
            case "server":
                for (int k = 0; k < 3; k++)
                {
                    double top = y - h + k * size / 3;
                    svg.Rect(x - h, top, size, size / 3 - 2, Pal.Bg, Pal.Accent, 1.2, 2);
                    svg.Circle(x + h * 0.6, top + size / 6 - 1, 1.6, Pal.Accent, null);
                }
                break;
            case "cloud":
                Shapes.Draw(svg, NodeShape.Cloud, x, y, size, size * 0.65, Pal.Bg, Pal.Accent, 1.2);
                break;
            default:
                if (icon.Length > 0) svg.Text(x, y + 4, Txt.Fit(icon, size * 1.6, 10), size: 10, fill: Pal.Accent, bold: true);
                break;
        }
    }
}

/// <summary>Venn diagrams: sets as overlapping circles (one to five, more around a ring), with the names of their
/// unions in the overlaps.</summary>
internal static class Venn
{
    public static string? Render(DiagramInput input)
    {
        var sets = new List<(string Id, string Label)>();
        var unions = new List<(List<int> Sets, string Label)>();
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^set\s+(?<id>[^\s\[]+)\s*(?:\[(?<label>[^\]]*)\])?.*$")).Success)
            {
                if (sets.Count >= 12) { input.TooLarge(s, 12); continue; }
                sets.Add((m.Groups["id"].Value, m.Groups["label"].Success ? Txt.Label(m.Groups["label"].Value) : Txt.Label(m.Groups["id"].Value)));
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^union\s+(?<ids>[^\[]+?)\s*(?:\[(?<label>[^\]]*)\])?\s*$")).Success)
            {
                var ids = m.Groups["ids"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var members = new List<int>();
                foreach (var id in ids)
                {
                    int k = sets.FindIndex(x => x.Id == id);
                    if (k < 0) input.Undefined(s, id); else members.Add(k);
                }
                if (members.Count >= 2) unions.Add((members, m.Groups["label"].Success ? Txt.Label(m.Groups["label"].Value) : ""));
                continue;
            }
            input.Unknown(s);
        }
        if (sets.Count == 0) return null;
        var svg = new Svg();
        int n = sets.Count;
        double r = n == 1 ? 120 : n <= 3 ? 110 : 95;
        double ring = n == 1 ? 0 : n == 2 ? r * 0.6 : n == 3 ? r * 0.68 : r * 0.9;
        var centers = Enumerable.Range(0, n).Select(k =>
        {
            double a = n == 2 ? Math.PI * k : -Math.PI / 2 + k * 2 * Math.PI / n;
            return new Pt(ring * Math.Cos(a), ring * Math.Sin(a));
        }).ToList();
        for (int k = 0; k < n; k++) svg.Circle(centers[k].X, centers[k].Y, r, null, Pal.Cat(k), 2);
        for (int k = 0; k < n; k++)
            svg.Path($"M{Txt.F(centers[k].X - r)},{Txt.F(centers[k].Y)} a{Txt.F(r)},{Txt.F(r)} 0 1 0 {Txt.F(2 * r)},0 a{Txt.F(r)},{Txt.F(r)} 0 1 0 {Txt.F(-2 * r)},0 Z",
                Pal.Cat(k), null, 0, extent: [centers[k] - new Pt(r, r), centers[k] + new Pt(r, r)], title: sets[k].Label, opacity: 0.18);
        for (int k = 0; k < n; k++)
        {
            var dir = n == 1 ? new Pt(0, 0) : centers[k].Unit;
            var at = centers[k] + dir * (r * 0.5);
            svg.Text(at.X, at.Y + 5, sets[k].Label, bold: true, fill: Pal.Ink);
        }
        foreach (var (members, label) in unions)
        {
            if (label.Length == 0) continue;
            var c = members.Aggregate(new Pt(0, 0), (sum, k) => sum + centers[k]) * (1.0 / members.Count);
            svg.Lines(c.X, c.Y, Txt.Wrap(label, 100, 12), size: 12, italic: true);
        }
        svg.Title(input.Title);
        return svg.Finish("venn", input.Label, input.AccDescr);
    }
}

/// <summary>Wardley maps: anchors and components placed by visibility and evolution, the links between them, their
/// evolution (<c>evolve</c>), notes, and the four stages of evolution under the map.</summary>
internal static class Wardley
{
    public static string? Render(DiagramInput input)
    {
        var items = new Dictionary<string, (double Vis, double Evo, bool Anchor)>(StringComparer.Ordinal);
        var order = new List<string>();
        var links = new List<(string A, string B, bool Dashed)>();
        var evolve = new List<(string Name, double Evo)>();
        var notes = new List<(string Text, double Vis, double Evo)>();
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^(?<kind>component|anchor)\s+(?<name>.+?)\s*\[\s*(?<v>[\d.]+)\s*,\s*(?<e>[\d.]+)\s*\].*$")).Success)
            {
                if (!Num.TryParse(m.Groups["v"].Value, out double v) || !Num.TryParse(m.Groups["e"].Value, out double e) || v is < 0 or > 1 || e is < 0 or > 1)
                {
                    input.Bad(s, $"[{m.Groups["v"].Value}, {m.Groups["e"].Value}]");
                    continue;
                }
                string name = Txt.Label(m.Groups["name"].Value);
                if (!items.ContainsKey(name)) order.Add(name);
                items[name] = (v, e, m.Groups["kind"].Value == "anchor");
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^evolve\s+(?<name>.+?)\s+(?<e>[\d.]+)$")).Success && Num.TryParse(m.Groups["e"].Value, out double evo))
            {
                evolve.Add((Txt.Label(m.Groups["name"].Value), Math.Clamp(evo, 0, 1)));
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^note\s+(?<text>""[^""]*""|.+?)\s*\[\s*(?<v>[\d.]+)\s*,\s*(?<e>[\d.]+)\s*\]$")).Success
                && Num.TryParse(m.Groups["v"].Value, out double nv) && Num.TryParse(m.Groups["e"].Value, out double ne))
            {
                notes.Add((Txt.Label(m.Groups["text"].Value), nv, ne));
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^(?<a>.+?)\s*(?<op>->|-->|\+>|\+<>|\+<)\s*(?<b>.+?)(?:\s*;.*)?$")).Success)
            {
                links.Add((Txt.Label(m.Groups["a"].Value), Txt.Label(m.Groups["b"].Value), m.Groups["op"].Value == "-->"));
                continue;
            }
            if (Regex.IsMatch(s.Text, @"^(size|style|pipeline|market|ecosystem|build|buy|outsource|submap|annotation|annotations|accelerator|deaccelerator|evolution|label|inertia)\b")) continue;
            input.Unknown(s);
        }
        if (items.Count == 0) return null;
        var svg = new Svg();
        const double W = 760, H = 460;
        Pt At(double vis, double evo) => new(evo * W, (1 - vis) * H);
        svg.Rect(0, 0, W, H, Pal.Bg, Pal.Dim, 1);
        string[] stages = ["Genesis", "Custom-Built", "Product (+rental)", "Commodity (+utility)"];
        for (int k = 0; k < 4; k++)
        {
            if (k > 0) svg.Line(k * W / 4, 0, k * W / 4, H, Pal.Grid, 1, "5 4");
            svg.Text(k * W / 4 + W / 8, H + 18, stages[k], size: 12, fill: Pal.Dim);
        }
        svg.Text(W / 2, H + 38, "Evolution →", size: 12, bold: true, fill: Pal.Dim);
        svg.Text(-14, H / 2, "Value chain (visibility) →", size: 12, bold: true, fill: Pal.Dim, rotate: -90);
        foreach (var (a, b, dashed) in links)
        {
            if (!items.TryGetValue(a, out var ia) || !items.TryGetValue(b, out var ib)) continue;
            Pt pa = At(ia.Vis, ia.Evo), pb = At(ib.Vis, ib.Evo);
            svg.Line(pa.X, pa.Y, pb.X, pb.Y, Pal.Faint, 1.2, dashed ? "4 3" : null);
        }
        foreach (var (name, e) in evolve)
        {
            if (!items.TryGetValue(name, out var it)) continue;
            Pt from = At(it.Vis, it.Evo), to = At(it.Vis, e);
            Shapes.Edge(svg, [from + new Pt(Math.Sign(to.X - from.X) * 7, 0), to - new Pt(Math.Sign(to.X - from.X) * 7, 0)], Pal.Red, 1.3, "5 4", Marker.None, Marker.Arrow, null, default);
            svg.Circle(to.X, to.Y, 6, Pal.Bg, Pal.Red, 1.5);
            svg.Text(to.X + 10, to.Y - 8, name, "start", Pal.Red, 12);
        }
        foreach (var name in order)
        {
            var (vis, evo, anchor) = items[name];
            Pt p = At(vis, evo);
            if (anchor) { svg.Text(p.X, p.Y + 4, name, bold: true); continue; }
            svg.Circle(p.X, p.Y, 6, Pal.Bg, Pal.Ink, 1.5, title: $"{name} [{Num.Short(vis)}, {Num.Short(evo)}]");
            svg.Text(p.X + 10, p.Y - 8, name, "start", size: 12);
        }
        foreach (var (text, vis, evo) in notes)
        {
            Pt p = At(Math.Clamp(vis, 0, 1), Math.Clamp(evo, 0, 1));
            svg.Text(p.X, p.Y, text, "start", Pal.Dim, 12, italic: true);
        }
        svg.Title(input.Title);
        return svg.Finish("wardley", input.Label, input.AccDescr);
    }
}

/// <summary>Cynefin diagrams: the five domains (complex, complicated, chaotic, clear, and confusion in the middle) with
/// their items, and the transitions between domains.</summary>
internal static class Cynefin
{
    private static readonly string[] Domains = ["complex", "complicated", "chaotic", "clear", "confusion"];

    public static string? Render(DiagramInput input)
    {
        var items = Domains.ToDictionary(d => d, _ => new List<string>());
        var moves = new List<(string From, string To, string Label)>();
        string? current = null;
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^(?<a>\w+)\s*-->\s*(?<b>\w+)\s*(?::\s*(?<label>.*))?$")).Success)
            {
                string a = m.Groups["a"].Value.ToLowerInvariant(), b = m.Groups["b"].Value.ToLowerInvariant();
                if (!items.ContainsKey(a)) { input.Undefined(s, a); continue; }
                if (!items.ContainsKey(b)) { input.Undefined(s, b); continue; }
                moves.Add((a, b, Txt.Label(m.Groups["label"].Value)));
                continue;
            }
            string word = s.Text.ToLowerInvariant();
            if (items.ContainsKey(word)) { current = word; continue; }
            if (current is not null && (s.Text.StartsWith('"') || s.Text.StartsWith('\'') || s.Text.StartsWith('-')))
            {
                if (items[current].Count < 50) items[current].Add(Txt.Label(s.Text.TrimStart('-', ' ').Trim('\'')));
                continue;
            }
            input.Unknown(s);
        }
        var svg = new Svg();
        const double S = 260;
        // complex top left, complicated top right, chaotic bottom left, clear bottom right.
        var place = new Dictionary<string, Pt> { ["complex"] = new(0, 0), ["complicated"] = new(S, 0), ["chaotic"] = new(0, S), ["clear"] = new(S, S) };
        string[] fills = ["#e3ecfa", "#edf6f0", "#fde9e7", "#fff8db"];
        int k = 0;
        foreach (var (domain, at) in place)
        {
            svg.Rect(at.X, at.Y, S, S, fills[k++], Pal.Bg, 3);
            svg.Text(at.X + S / 2, at.Y + 24, char.ToUpperInvariant(domain[0]) + domain[1..], size: 15, bold: true);
            double y = at.Y + 50;
            foreach (var item in items[domain])
            {
                foreach (var line in Txt.Wrap("• " + item, S - 30, 12)) { svg.Text(at.X + 16, y, line, "start", size: 12); y += 15; }
                y += 3;
            }
        }
        svg.Ellipse(S, S, 62, 46, "#f6f8fa", Pal.Dim, 1.2);
        svg.Text(S, S - (items["confusion"].Count > 0 ? 10 : -4), "Confusion", size: 13, bold: true);
        double cy = S + 6;
        foreach (var item in items["confusion"].Take(2)) { svg.Text(S, cy, Txt.Fit(item, 110, 11), size: 11); cy += 13; }
        Pt Center(string d) => d == "confusion" ? new(S, S) : place[d] + new Pt(S / 2, S / 2);
        foreach (var (from, to, label) in moves)
        {
            Pt a = Center(from), b = Center(to);
            if (from == to) continue;
            // Bent away from the middle, around Confusion.
            Pt normal = new Pt(-(b - a).Y, (b - a).X).Unit, half = (a + b) * 0.5;
            Pt mid = ((half + normal * 70) - new Pt(S, S)).Length >= ((half - normal * 70) - new Pt(S, S)).Length ? half + normal * 70 : half - normal * 70;
            var points = new List<Pt> { a + (mid - a).Unit * 50, mid, b + (mid - b).Unit * 50 };
            Shapes.Edge(svg, points, Pal.Ink, 1.6, null, Marker.None, Marker.Arrow, label.Length > 0 ? Txt.Wrap(label, 140, 12) : null, mid);
        }
        svg.Title(input.Title);
        return svg.Finish("cynefin", input.Label, input.AccDescr);
    }
}

/// <summary>Event models: time frames in order, in lanes by kind (screens and processors, commands and read models,
/// events, a lane for each namespace), joined in order and by explicit relations.</summary>
internal static class EventModeling
{
    public static string? Render(DiagramInput input)
    {
        var frames = new List<(string Number, string Kind, string Lane, string Name, List<string> Targets)>();
        int skipDepth = 0;
        foreach (var s in input.Lines)
        {
            string t = s.Text;
            if (skipDepth > 0)
            {
                skipDepth += t.Count(c => c == '{') - t.Count(c => c == '}');
                continue;
            }
            Match m;
            if ((m = Regex.Match(t, @"^data\s+\S+\s*\{")).Success)
            {
                skipDepth = t.Count(c => c == '{') - t.Count(c => c == '}');
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<f>tf|timeframe|rf|resetframe)\s+(?<n>\d+)\s+(?<kind>\w+)\s+(?<name>[^\s{\[`]+)(?<rest>.*)$")).Success)
            {
                string kind = m.Groups["kind"].Value.ToLowerInvariant() switch
                {
                    "ui" => "ui", "pcr" or "processor" => "processor", "cmd" or "command" => "command", "rmo" or "readmodel" => "readmodel",
                    "evt" or "event" => "event", _ => "",
                };
                if (kind.Length == 0) { input.Bad(s, m.Groups["kind"].Value); continue; }
                if (frames.Count >= 500) { input.TooLarge(s, 500); break; }
                string name = m.Groups["name"].Value;
                string ns = name.Contains('.') ? name[..name.LastIndexOf('.')] : "";
                if (name.Contains('.')) name = name[(name.LastIndexOf('.') + 1)..];
                var targets = Regex.Matches(m.Groups["rest"].Value, @"->>\s*(\d+)").Select(x => x.Groups[1].Value).ToList();
                string rest = m.Groups["rest"].Value;
                skipDepth = Math.Max(0, rest.Count(c => c == '{') - rest.Count(c => c == '}'));
                frames.Add((m.Groups["n"].Value, kind, (kind is "ui" or "processor" ? "0" : kind is "event" ? "2" : "1") + ns, name, targets));
                continue;
            }
            input.Unknown(s);
        }
        if (frames.Count == 0) return null;
        var lanes = frames.Select(f => f.Lane).Distinct().OrderBy(l => l[0]).ThenBy(l => l, StringComparer.Ordinal).ToList();
        const double ColW = 150, LaneH = 90, BoxW = 130, BoxH = 56, Left = 130;
        var svg = new Svg();
        for (int l = 0; l < lanes.Count; l++)
        {
            string name = (lanes[l][0] switch { '0' => "UI / Automation", '1' => "Commands / Read models", _ => "Events" })
                + (lanes[l].Length > 1 ? " · " + lanes[l][1..] : "");
            svg.Rect(0, l * LaneH, Left + frames.Count * ColW, LaneH, l % 2 == 0 ? Pal.Band : Pal.Bg, Pal.Grid, 1);
            foreach (var (line, k) in Txt.Wrap(name, Left - 14, 11).Select((x, i) => (x, i)))
                svg.Text(8, l * LaneH + 20 + k * 14, line, "start", Pal.Dim, 11, bold: true);
        }
        Pt Box(int i) => new(Left + i * ColW + (ColW - BoxW) / 2, lanes.IndexOf(frames[i].Lane) * LaneH + (LaneH - BoxH) / 2);
        var byNumber = frames.Select((f, i) => (f.Number, i)).GroupBy(x => x.Number).ToDictionary(g => g.Key, g => g.First().i);
        void Connect(int a, int b)
        {
            Pt pa = Box(a) + new Pt(BoxW / 2, BoxH / 2), pb = Box(b) + new Pt(BoxW / 2, BoxH / 2);
            var na = new GraphLayout.Node { X = pa.X, Y = pa.Y, W = BoxW, H = BoxH };
            var nb = new GraphLayout.Node { X = pb.X, Y = pb.Y, W = BoxW, H = BoxH };
            Shapes.Edge(svg, [GraphLayout.Clip(na, pb), GraphLayout.Clip(nb, pa)], Pal.Dim, 1.3, null, Marker.None, Marker.Arrow, null, default);
        }
        for (int i = 0; i + 1 < frames.Count; i++) Connect(i, i + 1);
        for (int i = 0; i < frames.Count; i++)
            foreach (var target in frames[i].Targets)
                if (byNumber.TryGetValue(target, out int j) && j != i + 1 && j != i) Connect(i, j);
        for (int i = 0; i < frames.Count; i++)
        {
            var (number, kind, _, name, _) = frames[i];
            Pt p = Box(i);
            var (fill, stroke) = kind switch
            {
                "command" => ("#cfe2ff", "#3b7ddd"),
                "readmodel" => ("#d3f5d0", "#2da44e"),
                "event" => ("#ffe0b8", "#d4782a"),
                "processor" => ("#eaeef2", "#6e7781"),
                _ => (Pal.Bg, "#6e7781"),
            };
            svg.Rect(p.X, p.Y, BoxW, BoxH, fill, stroke, 1.3, kind == "ui" ? 2 : 4, title: $"{number} {kind} {name}");
            svg.Text(p.X + 6, p.Y + 13, number + " · " + kind, "start", Pal.Dim, 10);
            svg.Lines(p.X + BoxW / 2, p.Y + BoxH / 2 + 7, Txt.Wrap(name, BoxW - 12, 12).Take(2).ToList(), size: 12, bold: true);
        }
        svg.Title(input.Title);
        return svg.Finish("eventmodeling", input.Label, input.AccDescr);
    }
}
