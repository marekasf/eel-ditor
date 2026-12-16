using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// Sequence diagrams: participants and actors (with aliases, <c>create</c>/<c>destroy</c>, <c>box</c> groups), messages
/// with every arrow (solid, dotted, open, cross, async, both ways), activations (<c>+</c>/<c>-</c>, <c>activate</c>),
/// notes, <c>autonumber</c>, and the blocks <c>loop</c>, <c>alt</c>/<c>else</c>, <c>opt</c>, <c>par</c>/<c>and</c>,
/// <c>critical</c>/<c>option</c>, <c>break</c> and <c>rect</c>.
/// </summary>
internal static class Sequence
{
    private sealed class Participant
    {
        public required string Id;
        public string Label = "";
        public bool Actor;
        public string Kind = "participant";
        public int Box = -1;
        public double X, Width;
        public double CreatedAt = double.NaN, DestroyedAt = double.NaN;
        public bool CreatePending, DestroyPending;
    }

    private abstract record Item(int Line);
    private sealed record Message(int Line, string From, string To, string Text, bool Dotted, Marker End, bool Both, bool Activate, bool Deactivate, int Number) : Item(Line);
    private sealed record Note(int Line, string Place, string A, string? B, string Text) : Item(Line);
    private sealed record BlockStart(int Line, string Kind, string Text) : Item(Line);
    private sealed record BlockElse(int Line, string Kind, string Text) : Item(Line);
    private sealed record BlockEnd(int Line) : Item(Line);
    private sealed record Activation(int Line, string Id, bool On) : Item(Line);
    private sealed record Lifetime(int Line, string Id, bool Create) : Item(Line);

    private const int MaxItems = 3000, MaxParticipants = 200;

    private static readonly Regex MessageRx = new(@"^(?<from>[^\s:+\-<>()]+?(?:\s+[^\s:+\-<>()]+?)*)\s*(?<arrow><<-->>|<<->>|-->>|->>|-->|->|--x|-x|--\)|-\))\s*(?<act>[+-]?)\s*(?<to>[^:]+?)\s*(?::(?<text>.*))?$", RegexOptions.Compiled);

    public static string? Render(DiagramInput input)
    {
        var participants = new List<Participant>();
        var byId = new Dictionary<string, Participant>(StringComparer.Ordinal);
        var boxes = new List<(string Label, string? Color)>();
        var items = new List<Item>();
        int depth = 0, number = 0, step = 1;
        bool autonumber = false, inBox = false;

        Participant? Get(string id, Stmt s)
        {
            id = id.Trim();
            if (byId.TryGetValue(id, out var p)) return p;
            if (participants.Count >= MaxParticipants) { input.TooLarge(s, MaxParticipants); return null; }
            p = new Participant { Id = id, Label = id, Box = inBox ? boxes.Count - 1 : -1 };
            participants.Add(p);
            byId[id] = p;
            return p;
        }

        foreach (var s in DiagramInput.SplitSemicolons(input.Lines))
        {
            if (items.Count >= MaxItems) { input.TooLarge(s, MaxItems); break; }
            string t = s.Text;
            Match m;
            if ((m = Regex.Match(t, @"^(?<create>create\s+)?(?<kind>participant|actor)\s+(?<id>[^\s@]+?)(?:@\{(?<meta>[^}]*)\})?(?:\s+as\s+(?<alias>.+))?$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is not { } p) continue;
                p.Actor = m.Groups["kind"].Value == "actor";
                if (m.Groups["alias"].Success) p.Label = Txt.Label(m.Groups["alias"].Value);
                if (m.Groups["meta"].Success && Flowchart.Meta(m.Groups["meta"].Value).TryGetValue("type", out var type))
                {
                    p.Kind = type.ToLowerInvariant();
                    p.Actor = p.Kind == "actor";
                }
                if (m.Groups["create"].Success) items.Add(new Lifetime(s.Line, p.Id, true));
                continue;
            }
            if ((m = Regex.Match(t, @"^destroy\s+(?<id>.+)$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is { } p) items.Add(new Lifetime(s.Line, p.Id, false));
                continue;
            }
            if ((m = Regex.Match(t, @"^box(?:\s+(?<rest>.*))?$")).Success)
            {
                string rest = m.Groups["rest"].Value.Trim();
                var color = Regex.Match(rest, @"^(rgba?\([^)]*\)|#[0-9a-fA-F]{3,8}|transparent|aqua|[a-z]+(?=\s))\s*");
                string? c = null;
                if (color.Success && Pal.User(color.Groups[1].Value) is { } user) { c = user; rest = rest[color.Length..]; }
                boxes.Add((Txt.Label(rest), c));
                inBox = true;
                continue;
            }
            if (t == "end" && inBox && depth == 0) { inBox = false; continue; }
            if ((m = Regex.Match(t, @"^autonumber(?:\s+(?<start>\d+)(?:\s+(?<step>\d+))?)?(?:\s+off)?$")).Success)
            {
                autonumber = !t.EndsWith("off", StringComparison.Ordinal);
                if (m.Groups["start"].Success) number = Num.Int(m.Groups["start"].Value, 0, 1_000_000) - 1;
                if (m.Groups["step"].Success) step = Num.Int(m.Groups["step"].Value, 1, 1000);
                if (number < 0) number = 0;
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<on>activate|deactivate)\s+(?<id>.+)$")).Success)
            {
                if (Get(m.Groups["id"].Value, s) is { } p) items.Add(new Activation(s.Line, p.Id, m.Groups["on"].Value == "activate"));
                continue;
            }
            if ((m = Regex.Match(t, @"^note\s+(?<place>left of|right of|over)\s+(?<a>[^,:]+?)\s*(?:,\s*(?<b>[^:]+?))?\s*:(?<text>.*)$", RegexOptions.IgnoreCase)).Success)
            {
                var a = Get(m.Groups["a"].Value, s);
                var b = m.Groups["b"].Success ? Get(m.Groups["b"].Value, s) : null;
                if (a is null) continue;
                items.Add(new Note(s.Line, m.Groups["place"].Value.ToLowerInvariant(), a.Id, b?.Id, Txt.Label(m.Groups["text"].Value)));
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<kind>loop|alt|opt|par|par_over|critical|break|rect)\b\s*(?<text>.*)$")).Success)
            {
                depth++;
                items.Add(new BlockStart(s.Line, m.Groups["kind"].Value, Txt.Label(m.Groups["text"].Value)));
                continue;
            }
            if ((m = Regex.Match(t, @"^(?<kind>else|and|option)\b\s*(?<text>.*)$")).Success && depth > 0)
            {
                items.Add(new BlockElse(s.Line, m.Groups["kind"].Value, Txt.Label(m.Groups["text"].Value)));
                continue;
            }
            if (t == "end")
            {
                if (depth > 0) { depth--; items.Add(new BlockEnd(s.Line)); }
                else input.Unknown(s);
                continue;
            }
            if (Regex.IsMatch(t, @"^(links?|properties|details)\s")) continue;
            if ((m = MessageRx.Match(t)).Success)
            {
                var from = Get(m.Groups["from"].Value, s);
                var to = Get(m.Groups["to"].Value, s);
                if (from is null || to is null) continue;
                string arrow = m.Groups["arrow"].Value;
                Marker end = arrow switch
                {
                    "->>" or "-->>" or "<<->>" or "<<-->>" => Marker.Arrow,
                    "-x" or "--x" => Marker.Cross,
                    "-)" or "--)" => Marker.OpenArrow,
                    _ => Marker.None,
                };
                if (autonumber) number += step;
                items.Add(new Message(s.Line, from.Id, to.Id, Txt.Label(m.Groups["text"].Value), arrow.Contains("--"), end, arrow.StartsWith("<<"),
                    m.Groups["act"].Value == "+", m.Groups["act"].Value == "-", autonumber ? number : 0));
                continue;
            }
            input.Unknown(s);
        }
        while (depth-- > 0) items.Add(new BlockEnd(0));
        if (participants.Count == 0) return null;

        // Columns: wide enough for the names, and for the messages and notes between neighbours.
        const double Gap = 50, HeadH = 36;
        foreach (var p in participants) p.Width = Math.Max(90, Txt.Width(Txt.Wrap(p.Label, 160)) + 24);
        var index = participants.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var need = new double[participants.Count];
        foreach (var item in items)
        {
            if (item is Message msg && msg.From != msg.To)
            {
                int a = index[msg.From], b = index[msg.To];
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                double w = Txt.Width(Txt.Wrap(Label(msg), 300), 12) + 24;
                // Spread over the columns between.
                double per = w / (hi - lo);
                for (int k = lo; k < hi; k++) need[k] = Math.Max(need[k], per);
            }
            else if (item is Message self)
            {
                int a = index[self.From];
                need[a] = Math.Max(need[a], Txt.Width(Txt.Wrap(Label(self), 300), 12) + 40);
            }
            else if (item is Note { B: null } note && note.Place != "over")
            {
                int a = index[note.A];
                double w = Math.Min(200, Txt.Width(Txt.Wrap(note.Text, 180), 12)) + 30;
                int k = note.Place == "left of" ? a - 1 : a;
                if (k >= 0 && k < need.Length) need[k] = Math.Max(need[k], w + participants[a].Width / 2);
            }
        }
        double x = 0;
        for (int i = 0; i < participants.Count; i++)
        {
            var p = participants[i];
            if (i > 0) x += Math.Max(participants[i - 1].Width / 2 + p.Width / 2 + Gap, need[i - 1] + 10);
            p.X = x;
        }

        var svg = new Svg();
        var frames = new Stack<(BlockStart Start, double Top, List<(double Y, string Text)> Elses, int Line)>();
        var activations = new Dictionary<string, Stack<double>>();
        var bars = new List<(string Id, double Top, double Bottom, int Level)>();
        var deferred = new List<Action>();
        double y = HeadH + 26;
        double minX = participants[0].X - participants[0].Width / 2, maxX = participants[^1].X + participants[^1].Width / 2;

        void Activate(string id, double at)
        {
            if (!activations.TryGetValue(id, out var stack)) activations[id] = stack = new();
            if (stack.Count < 20) stack.Push(at);
        }
        void Deactivate(string id, double at)
        {
            if (activations.TryGetValue(id, out var stack) && stack.Count > 0)
            {
                double top = stack.Pop();
                bars.Add((id, top, at, stack.Count));
            }
        }
        double Edge(string id, bool right)
        {
            int level = activations.TryGetValue(id, out var st) ? st.Count : 0;
            double offset = level > 0 ? 5 + (level - 1) * 5 : 0;
            return byId[id].X + (right ? offset : -offset);
        }

        foreach (var item in items)
        {
            switch (item)
            {
                case Message msg:
                {
                    var from = byId[msg.From];
                    var to = byId[msg.To];
                    bool created = to.CreatePending && msg.From != msg.To;
                    if (created) { to.CreatePending = false; y += HeadH / 2; }
                    var lines = Txt.Wrap(Label(msg), 300, 12);
                    double textH = Svg.LinesHeight(lines.Count, 12);
                    y += textH + 4;
                    string dash = msg.Dotted ? "4 3" : "";
                    if (msg.From == msg.To)
                    {
                        double sx = Edge(msg.From, true);
                        var points = new List<Pt> { new(sx, y), new(sx + 34, y), new(sx + 34, y + 20), new(sx, y + 20) };
                        double captured = y;
                        deferred.Add(() =>
                        {
                            svg.Lines(sx + 6 + Txt.Width(lines, 12) / 2, captured - textH / 2 - 4, lines, size: 12);
                            Shapes.Edge(svg, points, Pal.Ink, 1.3, dash.Length > 0 ? dash : null, Marker.None, msg.End, null, default, curved: false);
                            if (msg.Number > 0) Number(svg, sx, captured, msg.Number);
                        });
                        y += 20;
                        if (msg.Activate) Activate(msg.To, y);
                        if (msg.Deactivate) Deactivate(msg.From, y);
                    }
                    else
                    {
                        if (msg.Activate) Activate(msg.To, y - 2);
                        bool right = to.X > from.X;
                        double x1 = Edge(msg.From, right), x2;
                        if (created) { to.CreatedAt = y; x2 = to.X + (right ? -to.Width / 2 : to.Width / 2); }
                        else x2 = Edge(msg.To, !right);
                        double captured = y;
                        var mid = (x1 + x2) / 2;
                        deferred.Add(() =>
                        {
                            svg.Lines(mid, captured - textH / 2 - 4, lines, size: 12);
                            Shapes.Edge(svg, [new(x1, captured), new(x2, captured)], Pal.Ink, 1.3, dash.Length > 0 ? dash : null,
                                msg.Both ? Marker.Arrow : Marker.None, msg.End, null, default);
                            if (msg.Number > 0) Number(svg, x1, captured, msg.Number);
                        });
                        if (msg.Deactivate) Deactivate(msg.From, y);
                    }
                    if (to.DestroyPending && msg.To != msg.From) { to.DestroyPending = false; to.DestroyedAt = y; }
                    else if (from.DestroyPending) { from.DestroyPending = false; from.DestroyedAt = y; }
                    y += created ? 14 + HeadH / 2 : 14;
                    break;
                }
                case Note note:
                {
                    var a = byId[note.A];
                    var b = note.B is null ? null : byId[note.B];
                    double left, right;
                    var lines = Txt.Wrap(note.Text, note.Place == "over" && b is not null ? Math.Max(180, Math.Abs(b.X - a.X) + 60) : 180, 12);
                    double w = Txt.Width(lines, 12) + 20, h = Svg.LinesHeight(lines.Count, 12) + 12;
                    if (note.Place == "over")
                    {
                        double l = b is null ? a.X : Math.Min(a.X, b.X), r = b is null ? a.X : Math.Max(a.X, b.X);
                        double width = Math.Max(w, r - l + 50);
                        left = (l + r) / 2 - width / 2; right = left + width;
                    }
                    else if (note.Place == "left of") { right = a.X - 12; left = right - w; }
                    else { left = a.X + 12; right = left + w; }
                    double top = y + 6;
                    deferred.Add(() =>
                    {
                        svg.Rect(left, top, right - left, h, Pal.NoteFill, Pal.NoteStroke, 1);
                        svg.Lines((left + right) / 2, top + h / 2, lines, size: 12);
                    });
                    minX = Math.Min(minX, left); maxX = Math.Max(maxX, right);
                    y = top + h + 10;
                    break;
                }
                case Lifetime life:
                    if (life.Create) byId[life.Id].CreatePending = true; else byId[life.Id].DestroyPending = true;
                    break;
                case Activation act:
                    if (act.On) Activate(act.Id, y); else Deactivate(act.Id, y);
                    break;
                case BlockStart start:
                    y += 8;
                    frames.Push((start, y, [], start.Line));
                    y += 28;
                    break;
                case BlockElse other when frames.Count > 0:
                    frames.Peek().Elses.Add((y + 4, other.Text));
                    y += 26;
                    break;
                case BlockEnd:
                {
                    if (frames.Count == 0) break;
                    var (start, top, elses, _) = frames.Pop();
                    double bottom = y + 6;
                    int level = frames.Count;
                    double fl = participants.Min(p => p.X) - participants[0].Width / 2 + 8 + level * 8 - 20;
                    double fr = participants.Max(p => p.X) + participants[^1].Width / 2 - 8 - level * 8 + 20;
                    if (start.Kind == "rect")
                    {
                        string fill = Pal.User(start.Text) ?? "#eef1f5";
                        svg.Rect(fl, top, fr - fl, bottom - top, fill, null, 0, 0, opacity: 0.6);
                    }
                    else
                    {
                        deferred.Add(() =>
                        {
                            svg.Rect(fl, top, fr - fl, bottom - top, null, Pal.Faint, 1);
                            double tagW = Txt.Width(start.Kind, 12, true) + 16;
                            svg.Polygon([new(fl, top), new(fl + tagW, top), new(fl + tagW, top + 14), new(fl + tagW - 6, top + 20), new(fl, top + 20)], Pal.Band, Pal.Faint, 1);
                            svg.Text(fl + tagW / 2, top + 14, start.Kind, size: 12, bold: true);
                            if (start.Text.Length > 0) svg.Text((fl + fr) / 2, top + 15, "[" + start.Text + "]", size: 12, italic: true);
                            foreach (var (ey, text) in elses)
                            {
                                svg.Line(fl, ey, fr, ey, Pal.Faint, 1, "4 3");
                                if (text.Length > 0) svg.Text((fl + fr) / 2, ey + 15, "[" + text + "]", size: 12, italic: true);
                            }
                        });
                    }
                    y = bottom + 10;
                    break;
                }
            }
        }
        foreach (var (id, stack) in activations) while (stack.Count > 0) { double top = stack.Pop(); bars.Add((id, top, y, stack.Count)); }
        double bottomY = y + 10;

        // Boxes around groups of participants.
        for (int b = 0; b < boxes.Count; b++)
        {
            var members = participants.Where(p => p.Box == b).ToList();
            if (members.Count == 0) continue;
            double l = members.Min(p => p.X - p.Width / 2) - 10, r = members.Max(p => p.X + p.Width / 2) + 10;
            svg.Rect(l, -24, r - l, bottomY + HeadH + 34, boxes[b].Color ?? Pal.ClusterFill, Pal.Grid, 1, opacity: boxes[b].Color is null ? 1 : 0.5);
            svg.Text((l + r) / 2, -8, boxes[b].Label, bold: true);
        }
        // Life lines, then heads at the top and bottom.
        foreach (var p in participants)
        {
            double top = double.IsNaN(p.CreatedAt) ? HeadH : p.CreatedAt + HeadH / 2;
            double bottom = double.IsNaN(p.DestroyedAt) ? bottomY : p.DestroyedAt;
            svg.Line(p.X, top, p.X, bottom, Pal.Faint, 1, "3 3");
        }
        foreach (var (id, top, bottom, level) in bars.OrderBy(b => b.Level))
        {
            double bx = byId[id].X - 5 + level * 5;
            svg.Rect(bx, top, 10, Math.Max(4, bottom - top), "#eaeef2", Pal.Dim, 1);
        }
        foreach (var p in participants)
        {
            double top = double.IsNaN(p.CreatedAt) ? 0 : p.CreatedAt - HeadH / 2;
            Head(svg, p, top, HeadH);
            if (double.IsNaN(p.DestroyedAt)) Head(svg, p, bottomY, HeadH);
            else
            {
                double d = p.DestroyedAt;
                svg.Line(p.X - 9, d - 9, p.X + 9, d + 9, Pal.Red, 2);
                svg.Line(p.X - 9, d + 9, p.X + 9, d - 9, Pal.Red, 2);
            }
        }
        foreach (var draw in deferred) draw();
        svg.Title(input.Title);
        return svg.Finish("sequence", input.Label, input.AccDescr);
    }

    private static string Label(Message m) => m.Text;

    private static void Number(Svg svg, double x, double y, int number)
    {
        string text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        double r = Math.Max(8, Txt.Width(text, 9, true) / 2 + 3);
        svg.Circle(x, y, r, Pal.Ink, null);
        svg.Text(x, y + 3.5, text, fill: Pal.Bg, size: 9, bold: true);
    }

    private static void Head(Svg svg, Participant p, double top, double h)
    {
        var lines = Txt.Wrap(p.Label, 160);
        if (p.Actor)
        {
            // A figure, the name under it.
            double cx = p.X, t = top - 4;
            svg.Circle(cx, t + 6, 6, Pal.AccentSoft, Pal.Accent, 1.3);
            svg.Line(cx, t + 12, cx, t + 26, Pal.Accent, 1.3);
            svg.Line(cx - 10, t + 17, cx + 10, t + 17, Pal.Accent, 1.3);
            svg.Line(cx, t + 26, cx - 8, t + 36, Pal.Accent, 1.3);
            svg.Line(cx, t + 26, cx + 8, t + 36, Pal.Accent, 1.3);
            svg.Lines(cx, t + 36 + Svg.LinesHeight(lines.Count) / 2 + 2, lines);
            return;
        }
        var shape = p.Kind switch
        {
            "database" => NodeShape.Cylinder,
            "queue" => NodeShape.Stadium,
            "boundary" or "control" or "entity" => NodeShape.Rounded,
            "collections" => NodeShape.Rect,
            _ => NodeShape.Rect,
        };
        double hh = Math.Max(h, Svg.LinesHeight(lines.Count) + 12);
        if (p.Kind == "collections") svg.Rect(p.X - p.Width / 2 + 4, top - 4, p.Width, hh, Pal.AccentSoft, Pal.Accent, 1.3, 3);
        Shapes.Draw(svg, shape, p.X, top + hh / 2, p.Width, hh, Pal.AccentSoft, Pal.Accent);
        svg.Lines(p.X, top + hh / 2 + (shape == NodeShape.Cylinder ? 3 : 0), lines);
    }
}
