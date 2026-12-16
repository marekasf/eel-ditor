using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// Entity-relationship diagrams: entities (with aliases, <c>e[Label]</c>) and their attributes (type, name, PK/FK/UK,
/// comment), relationships with crow's-foot cardinalities (as symbols or words), identifying (<c>--</c>) or not
/// (<c>..</c>), labels, and <c>direction</c>.
/// </summary>
internal static class ErDiagram
{
    private enum Card { One, ZeroOrOne, OneOrMore, ZeroOrMore }

    private sealed class Entity
    {
        public required string Id;
        public string Label = "";
        public List<(string Type, string Name, string Keys, string Comment)> Attributes = [];
    }

    private const string CardLeft = @"\|o|\|\||\}o|\}\||one or zero|zero or one|one or more|one or many|many\(1\)|1\+|zero or more|zero or many|many\(0\)|0\+|only one|1";
    private const string CardRight = @"o\||\|\||o\{|\|\{|one or zero|zero or one|one or more|one or many|many\(1\)|1\+|zero or more|zero or many|many\(0\)|0\+|only one|1";

    private static readonly Regex RelRx = new(
        $@"^(?<a>[^\s{{]+)\s*(?<ca>{CardLeft})\s*(?<line>--|\.\.|to|optionally to)\s*(?<cb>{CardRight})\s*(?<b>[^\s:]+)\s*(?::\s*(?<label>.*))?$",
        RegexOptions.Compiled);

    public static string? Render(DiagramInput input)
    {
        var entities = new List<Entity>();
        var byId = new Dictionary<string, Entity>(StringComparer.Ordinal);
        var rels = new List<(string A, string B, Card CA, Card CB, bool Dashed, string Label)>();
        string direction = "TB";
        Entity? open = null;

        Entity? Get(string raw, Stmt s)
        {
            string id = raw.Trim().Trim('"');
            string? label = null;
            var alias = Regex.Match(id, @"^(?<id>[^\[]+)\[(?<label>.*)\]$");
            if (alias.Success) { id = alias.Groups["id"].Value.Trim(); label = Txt.Label(alias.Groups["label"].Value); }
            if (!byId.TryGetValue(id, out var e))
            {
                if (entities.Count >= GraphLayout.MaxNodes) { input.TooLarge(s, GraphLayout.MaxNodes); return null; }
                e = new Entity { Id = id, Label = id };
                entities.Add(e);
                byId[id] = e;
            }
            if (label is not null) e.Label = label;
            return e;
        }

        foreach (var s in input.Lines)
        {
            string t = s.Text;
            Match m;
            if (open is not null)
            {
                if (t.StartsWith('}')) { open = null; continue; }
                var attr = Regex.Match(t, @"^(?<type>[^\s]+)\s+(?<name>[^\s""]+)(?:\s+(?<keys>(?:PK|FK|UK)(?:\s*,\s*(?:PK|FK|UK))*))?(?:\s+""(?<comment>[^""]*)"")?$");
                if (attr.Success && open.Attributes.Count < 200)
                    open.Attributes.Add((Regex.Replace(attr.Groups["type"].Value, "~([^~]*)~", "<$1>"), attr.Groups["name"].Value,
                        Regex.Replace(attr.Groups["keys"].Value, @"\s+", ""), attr.Groups["comment"].Value));
                else if (!attr.Success) input.Unknown(s);
                continue;
            }
            if ((m = Regex.Match(t, @"^direction\s+(TB|TD|BT|LR|RL)$")).Success) { direction = Flowchart.Direction(m.Groups[1].Value); continue; }
            if ((m = Regex.Match(t, @"^(?<id>[^\s{]+(?:\[[^\]]*\])?)\s*\{\s*(?<close>\})?$")).Success)
            {
                var e = Get(m.Groups["id"].Value, s);
                if (e is not null && !m.Groups["close"].Success) open = e;
                continue;
            }
            if ((m = RelRx.Match(t)).Success)
            {
                var a = Get(m.Groups["a"].Value, s);
                var b = Get(m.Groups["b"].Value, s);
                if (a is null || b is null) continue;
                if (rels.Count >= GraphLayout.MaxEdges) { input.TooLarge(s, GraphLayout.MaxEdges); continue; }
                string line = m.Groups["line"].Value;
                rels.Add((a.Id, b.Id, Cardinality(m.Groups["ca"].Value), Cardinality(m.Groups["cb"].Value), line is ".." or "optionally to",
                    Txt.Label(m.Groups["label"].Value)));
                continue;
            }
            if (Regex.IsMatch(t, @"^(classDef|class|style)\s")) continue;
            if (Regex.IsMatch(t, @"^[^\s{}:]+(\[[^\]]*\])?$")) { Get(t, s); continue; }
            input.Unknown(s);
        }
        if (entities.Count == 0) return null;

        var layout = new GraphLayout { Direction = direction, RankSep = 60, NodeSep = 50 };
        var index = entities.Select((e, k) => (e.Id, k)).ToDictionary(x => x.Id, x => x.k);
        var columns = new List<double[]>();
        foreach (var e in entities)
        {
            var widths = new double[4];
            foreach (var a in e.Attributes)
            {
                widths[0] = Math.Max(widths[0], Txt.Width(a.Type, 12));
                widths[1] = Math.Max(widths[1], Txt.Width(a.Name, 12));
                widths[2] = Math.Max(widths[2], Txt.Width(a.Keys, 12, true));
                widths[3] = Math.Max(widths[3], Txt.Width(Txt.Fit(a.Comment, 220, 12), 12));
            }
            columns.Add(widths);
            double tableW = widths.Where(w => w > 0).Sum(w => w + 16);
            double w = Math.Max(Txt.Width(e.Label, 13, true) + 30, tableW);
            layout.Nodes.Add(new GraphLayout.Node { W = Math.Max(90, w), H = 30 + e.Attributes.Count * 22 });
        }
        foreach (var r in rels)
        {
            var lines = r.Label.Length > 0 ? Txt.Wrap(r.Label, 160, 12) : [];
            layout.Edges.Add(new GraphLayout.Edge
            {
                From = index[r.A], To = index[r.B],
                LabelW = lines.Count > 0 ? Txt.Width(lines, 12) + 10 : 0, LabelH = lines.Count > 0 ? Svg.LinesHeight(lines.Count, 12) + 6 : 0,
            });
        }
        layout.Run();

        var svg = new Svg();
        for (int k = 0; k < rels.Count; k++)
        {
            var e = layout.Edges[k];
            if (e.Points.Count < 2) continue;
            var r = rels[k];
            Shapes.Edge(svg, e.Points, Pal.Dim, 1.3, r.Dashed ? "5 4" : null, Marker.None, Marker.None,
                r.Label.Length > 0 ? Txt.Wrap(r.Label, 160, 12) : null, e.LabelW > 0 && e.Label != default ? e.Label : Shapes.Middle(e.Points));
            Foot(svg, r.CA, e.Points[0], e.Points[1]);
            Foot(svg, r.CB, e.Points[^1], e.Points[^2]);
        }
        for (int k = 0; k < entities.Count; k++)
        {
            var en = entities[k];
            var n = layout.Nodes[k];
            double x = n.X - n.W / 2, y = n.Y - n.H / 2;
            svg.Rect(x, y, n.W, n.H, Pal.Bg, Pal.Accent, 1.3);
            svg.Rect(x, y, n.W, 30, Pal.AccentSoft, Pal.Accent, 1.3);
            svg.Text(n.X, y + 19, en.Label, bold: true);
            var widths = columns[k];
            for (int a = 0; a < en.Attributes.Count; a++)
            {
                double ry = y + 30 + a * 22;
                if (a % 2 == 1) svg.Rect(x + 0.7, ry, n.W - 1.4, 22, Pal.Band, null, 0);
                var (type, name, keys, comment) = en.Attributes[a];
                double cx = x + 8;
                string[] cells = [type, name, keys, Txt.Fit(comment, 220, 12)];
                for (int c = 0; c < 4; c++)
                {
                    if (widths[c] <= 0) continue;
                    svg.Text(cx, ry + 15, cells[c], "start", c == 3 ? Pal.Dim : Pal.Ink, 12, bold: c == 2);
                    cx += widths[c] + 16;
                }
            }
        }
        svg.Title(input.Title);
        return svg.Finish("er", input.Label, input.AccDescr);
    }

    private static Card Cardinality(string text) => text switch
    {
        "|o" or "o|" or "one or zero" or "zero or one" => Card.ZeroOrOne,
        "}|" or "|{" or "one or more" or "one or many" or "many(1)" or "1+" => Card.OneOrMore,
        "}o" or "o{" or "zero or more" or "zero or many" or "many(0)" or "0+" => Card.ZeroOrMore,
        _ => Card.One,
    };

    /// <summary>The crow's-foot mark at the end of a line, at <paramref name="end"/> on the entity's outline.</summary>
    private static void Foot(Svg svg, Card card, Pt end, Pt toward)
    {
        var d = (toward - end).Unit;
        var n = new Pt(-d.Y, d.X);
        void Bar(double at) { var c = end + d * at; svg.Line(c.X + n.X * 7, c.Y + n.Y * 7, c.X - n.X * 7, c.Y - n.Y * 7, Pal.Dim, 1.4); }
        void Ring(double at) { var c = end + d * at; svg.Circle(c.X, c.Y, 4.5, Pal.Bg, Pal.Dim, 1.4); }
        void Crow()
        {
            var tip = end + d * 14;
            svg.Line(tip.X, tip.Y, end.X + n.X * 8, end.Y + n.Y * 8, Pal.Dim, 1.4);
            svg.Line(tip.X, tip.Y, end.X - n.X * 8, end.Y - n.Y * 8, Pal.Dim, 1.4);
        }
        switch (card)
        {
            case Card.One: Bar(8); Bar(14); break;
            case Card.ZeroOrOne: Bar(8); Ring(19); break;
            case Card.OneOrMore: Crow(); Bar(18); break;
            case Card.ZeroOrMore: Crow(); Ring(22); break;
        }
    }
}
