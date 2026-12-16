using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>Git graphs: commits (with id, tag and type), branches (with order), checkout/switch, merges and cherry-picks,
/// left to right or top to bottom (<c>gitGraph TB:</c>).</summary>
internal static class GitGraph
{
    private sealed class Commit
    {
        public required string Id;
        public required int Branch;
        public string? Tag;
        public string Type = "NORMAL";
        public List<Commit> Parents = [];
        public bool Merge, CherryPick, CustomId;
        public int Seq;
    }

    private const int MaxCommits = 2000;

    public static string? Render(DiagramInput input)
    {
        string orientation = Regex.Match(input.Header, @"^(LR|TB|BT)").Value is { Length: > 0 } o ? o : "LR";
        var branches = new List<(string Name, double Order)> { ("main", 0) };
        var heads = new Dictionary<string, Commit?> { ["main"] = null };
        var commits = new List<Commit>();
        var byId = new Dictionary<string, Commit>(StringComparer.Ordinal);
        string current = "main";

        Dictionary<string, string> Options(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(text, @"(?<k>id|tag|type|order|parent|msg)\s*:\s*(?<v>""[^""]*""|\S+)"))
                result[m.Groups["k"].Value] = m.Groups["v"].Value.Trim('"');
            return result;
        }
        Commit? Add(Stmt s, Dictionary<string, string> opts, List<Commit> parents)
        {
            if (commits.Count >= MaxCommits) { input.TooLarge(s, MaxCommits); return null; }
            string id = opts.TryGetValue("id", out var given) ? given : commits.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (byId.ContainsKey(id)) { input.Bad(s, id); id += "'" + commits.Count; }
            var c = new Commit { Id = id, Branch = branches.FindIndex(b => b.Name == current), Seq = commits.Count, Parents = parents, CustomId = given is not null };
            if (opts.TryGetValue("tag", out var tag)) c.Tag = tag;
            if (opts.TryGetValue("type", out var type)) c.Type = type.ToUpperInvariant();
            commits.Add(c);
            byId[id] = c;
            heads[current] = c;
            return c;
        }

        foreach (var s in input.Lines)
        {
            string t = s.Text;
            Match m;
            if ((m = Regex.Match(t, @"^commit\b(?<opts>.*)$")).Success)
            {
                Add(s, Options(m.Groups["opts"].Value), heads[current] is { } h ? [h] : []);
                continue;
            }
            if ((m = Regex.Match(t, @"^branch\s+(?<name>""[^""]*""|[^\s]+)(?<opts>.*)$")).Success)
            {
                string name = m.Groups["name"].Value.Trim('"');
                if (heads.ContainsKey(name)) { input.Bad(s, name); continue; }
                if (branches.Count >= 100) { input.TooLarge(s, 100); continue; }
                var opts = Options(m.Groups["opts"].Value);
                double order = opts.TryGetValue("order", out var o2) && Num.TryParse(o2, out double v) ? v : branches.Count;
                branches.Add((name, order));
                heads[name] = heads[current];
                current = name;
                continue;
            }
            if ((m = Regex.Match(t, @"^(checkout|switch)\s+(?<name>""[^""]*""|\S+)$")).Success)
            {
                string name = m.Groups["name"].Value.Trim('"');
                if (!heads.ContainsKey(name)) { input.Undefined(s, name); continue; }
                current = name;
                continue;
            }
            if ((m = Regex.Match(t, @"^merge\s+(?<name>""[^""]*""|[^\s]+)(?<opts>.*)$")).Success)
            {
                string name = m.Groups["name"].Value.Trim('"');
                if (!heads.TryGetValue(name, out var other) || other is null) { input.Undefined(s, name); continue; }
                if (name == current) { input.Bad(s, name); continue; }
                var parents = new List<Commit>();
                if (heads[current] is { } mine) parents.Add(mine);
                parents.Add(other);
                if (Add(s, Options(m.Groups["opts"].Value), parents) is { } merge) merge.Merge = true;
                continue;
            }
            if ((m = Regex.Match(t, @"^cherry-pick\b(?<opts>.*)$")).Success)
            {
                var opts = Options(m.Groups["opts"].Value);
                if (!opts.TryGetValue("id", out var picked) || !byId.TryGetValue(picked, out var source)) { input.Undefined(s, picked ?? ""); continue; }
                opts.Remove("id");
                opts.TryAdd("tag", "cherry-pick: " + source.Id);
                var parents = new List<Commit>();
                if (heads[current] is { } mine) parents.Add(mine);
                if (Add(s, opts, parents) is { } pick) pick.CherryPick = true;
                continue;
            }
            input.Unknown(s);
        }
        if (commits.Count == 0) return null;

        // Lanes by order, the main branch first.
        var laneOf = branches.Select((b, i) => (b, i)).OrderBy(x => x.b.Order).ThenBy(x => x.i).Select((x, lane) => (x.i, lane)).ToDictionary(x => x.i, x => x.lane);
        bool vertical = orientation != "LR";
        const double Step = 52, LaneGap = 56;
        double labelW = branches.Max(b => Txt.Width(b.Name, 12, true)) + 24;
        Pt At(Commit c) => vertical ? new(laneOf[c.Branch] * LaneGap, (orientation == "BT" ? -1 : 1) * (c.Seq + 1) * Step)
            : new((c.Seq + 1) * Step, laneOf[c.Branch] * LaneGap);
        var svg = new Svg();
        double end = (commits.Count + 1) * Step;
        for (int b = 0; b < branches.Count; b++)
        {
            double lane = laneOf[b] * LaneGap;
            if (vertical)
            {
                svg.Line(lane, 0, lane, (orientation == "BT" ? -1 : 1) * end, Pal.Grid, 1, "3 4");
                double y = orientation == "BT" ? 18 : -10;
                svg.Rect(lane - labelW / 2, y - 14, labelW, 20, Pal.Soft(b, 0.75), Pal.Cat(b), 1, 4);
                svg.Text(lane, y, branches[b].Name, size: 12, bold: true);
            }
            else
            {
                svg.Line(0, lane, end, lane, Pal.Grid, 1, "3 4");
                svg.Rect(-labelW - 6, lane - 10, labelW, 20, Pal.Soft(b, 0.75), Pal.Cat(b), 1, 4);
                svg.Text(-labelW / 2 - 6, lane + 4, branches[b].Name, size: 12, bold: true);
            }
        }
        foreach (var c in commits)
            for (int k = 0; k < c.Parents.Count; k++)
            {
                var p = c.Parents[k];
                Pt a = At(p), b = At(c);
                bool sameLane = p.Branch == c.Branch;
                // A new branch bends near its parent; a merge near the merge commit.
                bool nearChild = c.Merge && k > 0;
                string colour = Pal.Cat(nearChild ? p.Branch : c.Branch);
                List<Pt> points = sameLane ? [a, b]
                    : vertical ? (nearChild ? [a, new(a.X, b.Y), b] : [a, new(b.X, a.Y), b])
                    : (nearChild ? [a, new(b.X, a.Y), b] : [a, new(a.X, b.Y), b]);
                svg.Path(Svg.Rounded(points, 16), null, colour, 2.5, extent: points);
            }
        double lastTagEnd = double.NegativeInfinity;
        int lift = 0;
        foreach (var c in commits)
        {
            Pt p = At(c);
            string colour = Pal.Cat(c.Branch);
            string title = c.Id + (c.Tag is null ? "" : " (" + c.Tag + ")");
            switch (c.Type)
            {
                case "HIGHLIGHT":
                    svg.Rect(p.X - 9, p.Y - 9, 18, 18, colour, Pal.Ink, 1.5, title: title);
                    break;
                case "REVERSE":
                    svg.Circle(p.X, p.Y, 9, colour, Pal.Ink, 1.5, title: title);
                    svg.Line(p.X - 5, p.Y - 5, p.X + 5, p.Y + 5, Pal.Bg, 2);
                    svg.Line(p.X - 5, p.Y + 5, p.X + 5, p.Y - 5, Pal.Bg, 2);
                    break;
                default:
                    svg.Circle(p.X, p.Y, 9, c.Merge || c.CherryPick ? Pal.Bg : colour, colour, c.Merge || c.CherryPick ? 3 : 1.5, title: title);
                    break;
            }
            if (c.CustomId)
            {
                if (vertical) svg.Text(p.X + 16, p.Y + 4, c.Id, "start", Pal.Dim, 11);
                else svg.Text(p.X - 4, p.Y + 20, c.Id, "end", Pal.Dim, 11, rotate: -35);
            }
            if (c.Tag is not null)
            {
                double w = Txt.Width(c.Tag, 11) + 12;
                if (vertical)
                {
                    svg.Rect(p.X - 16 - w, p.Y - 9, w, 18, Pal.NoteFill, Pal.NoteStroke, 1, 3);
                    svg.Text(p.X - 16 - w / 2, p.Y + 4, c.Tag, size: 11);
                }
                else
                {
                    // A tag that would cover the one before goes higher.
                    lift = p.X - w / 2 < lastTagEnd + 4 ? lift + 1 : 0;
                    double y = p.Y - 34 - lift * 22;
                    if (lift > 0) svg.Line(p.X, y + 18, p.X, p.Y - 10, Pal.NoteStroke, 1);
                    svg.Rect(p.X - w / 2, y, w, 18, Pal.NoteFill, Pal.NoteStroke, 1, 3);
                    svg.Text(p.X, y + 13, c.Tag, size: 11);
                    lastTagEnd = Math.Max(lift > 0 ? lastTagEnd : double.NegativeInfinity, p.X + w / 2);
                }
            }
        }
        svg.Title(input.Title);
        return svg.Finish("gitgraph", input.Label, input.AccDescr);
    }
}
