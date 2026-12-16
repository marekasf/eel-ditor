using System.Globalization;
using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>Numbers of the charts: read in the invariant culture, written short.</summary>
internal static class Num
{
    public static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && Math.Abs(value) < 1e15;

    public static string Short(double v)
    {
        if (Math.Abs(v) >= 1e6 || (Math.Abs(v) < 1e-3 && v != 0)) return v.ToString("0.###E0", CultureInfo.InvariantCulture);
        return Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Round steps for an axis from <paramref name="min"/> to <paramref name="max"/>: the range widened to them.</summary>
    public static (double Min, double Max, double Step) Nice(double min, double max, int ticks = 5)
    {
        if (max <= min) { max = min + 1; }
        double raw = (max - min) / ticks;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double step = new[] { 1, 2, 2.5, 5, 10 }.Select(f => f * magnitude).First(s => s >= raw);
        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    /// <summary>A whole number written with digits, held within [min, max] (a longer one is max).</summary>
    public static int Int(string digits, int min, int max) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? Math.Clamp(v, min, max) : max;

    public static List<double> List(string text) =>
        text.Split(',').Select(p => TryParse(p, out double v) ? v : double.NaN).ToList();
}

/// <summary>Pie charts: slices with their shares, the legend (with the values when <c>showData</c>).</summary>
internal static class Pie
{
    public static string? Render(DiagramInput input)
    {
        bool showData = Regex.IsMatch(input.Header, @"\bshowData\b");
        var slices = new List<(string Label, double Value)>();
        foreach (var s in input.Lines)
        {
            if (s.Text == "showData") { showData = true; continue; }
            var m = Regex.Match(s.Text, @"^(?<label>""[^""]*""|'[^']*')\s*:\s*(?<value>[^\s]+)$");
            if (!m.Success) { input.Unknown(s); continue; }
            if (!Num.TryParse(m.Groups["value"].Value, out double v) || v < 0) { input.Bad(s, m.Groups["value"].Value); continue; }
            if (slices.Count >= 200) { input.TooLarge(s, 200); break; }
            slices.Add((Txt.Label(m.Groups["label"].Value.Trim('\'')), v));
        }
        double total = slices.Sum(x => x.Value);
        if (slices.Count == 0) return null;
        var svg = new Svg();
        const double R = 130, Cx = 0, Cy = 0;
        double angle = -Math.PI / 2;
        var shown = slices.Select((sl, i) => (sl.Label, sl.Value, Index: i)).Where(x => x.Value > 0).ToList();
        if (total <= 0) svg.Circle(Cx, Cy, R, Pal.Band, Pal.Grid);
        foreach (var (label, value, i) in shown)
        {
            double sweep = value / total * 2 * Math.PI;
            string title = $"{label}: {Num.Short(value)} ({value / total * 100:0.#}%)";
            if (shown.Count == 1) svg.Circle(Cx, Cy, R, Pal.Cat(i), Pal.Bg, 2, title: title);
            else
            {
                Pt a = new(Cx + R * Math.Cos(angle), Cy + R * Math.Sin(angle)), b = new(Cx + R * Math.Cos(angle + sweep), Cy + R * Math.Sin(angle + sweep));
                string d = $"M{Txt.F(Cx)},{Txt.F(Cy)} L{Txt.F(a.X)},{Txt.F(a.Y)} A{Txt.F(R)},{Txt.F(R)} 0 {(sweep > Math.PI ? 1 : 0)} 1 {Txt.F(b.X)},{Txt.F(b.Y)} Z";
                svg.Path(d, Pal.Cat(i), Pal.Bg, 2, extent: [new(Cx - R, Cy - R), new(Cx + R, Cy + R)], title: title);
            }
            double mid = angle + sweep / 2;
            if (sweep > 0.25)
                svg.Text(Cx + R * 0.66 * Math.Cos(mid), Cy + R * 0.66 * Math.Sin(mid) + 4, $"{value / total * 100:0.#}%".Replace(',', '.'), fill: Pal.Bg, size: 12, bold: true);
            angle += sweep;
        }
        // The legend.
        double ly = -slices.Count * 22 / 2.0 + 6;
        foreach (var (label, value, i) in slices.Select((sl, i) => (sl.Label, sl.Value, i)))
        {
            svg.Rect(R + 30, ly - 11, 14, 14, Pal.Cat(i), null, 0, 2);
            svg.Text(R + 52, ly + 1, showData ? $"{label} [{Num.Short(value)}]" : label, "start");
            ly += 22;
        }
        svg.Title(input.Title);
        return svg.Finish("pie", input.Label, input.AccDescr);
    }
}

/// <summary>User journeys: sections, tasks with their score (a face higher for a better one) and actors.</summary>
internal static class Journey
{
    public static string? Render(DiagramInput input)
    {
        var tasks = new List<(string Name, int Score, List<string> Actors, int Section)>();
        var sections = new List<string>();
        var actors = new List<string>();
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^section\s+(?<name>.*)$")).Success) { sections.Add(Txt.Label(m.Groups["name"].Value)); continue; }
            if ((m = Regex.Match(s.Text, @"^(?<name>[^:]+):\s*(?<score>[^:]*?)\s*(?::\s*(?<actors>.*))?$")).Success)
            {
                if (!int.TryParse(m.Groups["score"].Value, out int score)) { input.Bad(s, m.Groups["score"].Value); score = 3; }
                if (tasks.Count >= 300) { input.TooLarge(s, 300); break; }
                var who = m.Groups["actors"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                foreach (var a in who) if (!actors.Contains(a)) actors.Add(a);
                if (sections.Count == 0) sections.Add("");
                tasks.Add((Txt.Label(m.Groups["name"].Value), Math.Clamp(score, 0, 5), who, sections.Count - 1));
                continue;
            }
            input.Unknown(s);
        }
        if (tasks.Count == 0) return null;
        var svg = new Svg();
        const double W = 130, Gap = 10, Top = 40, FaceTop = 90, FaceBottom = 250;
        double legend = actors.Count == 0 ? 0 : actors.Max(a => Txt.Width(a)) + 40;
        for (int a = 0; a < actors.Count; a++)
        {
            svg.Circle(10, Top + 14 + a * 22, 6, Pal.Cat(a + 1), null);
            svg.Text(24, Top + 18 + a * 22, actors[a], "start");
        }
        double x0 = legend + 10;
        for (int sec = 0; sec < sections.Count; sec++)
        {
            var members = tasks.Select((t, i) => (t, i)).Where(p => p.t.Section == sec).ToList();
            if (members.Count == 0) continue;
            double l = x0 + members[0].i * (W + Gap), r = x0 + members[^1].i * (W + Gap) + W;
            svg.Rect(l, Top, r - l, 36, Pal.Soft(sec, 0.55), Pal.Cat(sec), 1, 4);
            svg.Lines((l + r) / 2, Top + 18, Txt.Wrap(Txt.Fit(sections[sec], r - l - 10), r - l - 10), bold: true);
        }
        for (int i = 0; i < tasks.Count; i++)
        {
            var (name, score, who, sec) = tasks[i];
            double cx = x0 + i * (W + Gap) + W / 2;
            double faceY = FaceBottom - (score - 1) / 4.0 * (FaceBottom - FaceTop - 40) - 20;
            svg.Line(cx, faceY + 16, cx, FaceBottom + 20, Pal.Grid, 1, "4 3");
            string face = score >= 4 ? Pal.GreenSoft : score <= 2 ? Pal.RedSoft : "#fff8c5";
            svg.Circle(cx, faceY, 16, face, Pal.Dim, 1.3, title: $"{name}: {score}");
            svg.Circle(cx - 5.5, faceY - 4, 1.8, Pal.Ink, null);
            svg.Circle(cx + 5.5, faceY - 4, 1.8, Pal.Ink, null);
            if (score >= 4) svg.Path($"M{Txt.F(cx - 7)},{Txt.F(faceY + 4)} Q{Txt.F(cx)},{Txt.F(faceY + 11)} {Txt.F(cx + 7)},{Txt.F(faceY + 4)}", null, Pal.Ink, 1.4);
            else if (score <= 2) svg.Path($"M{Txt.F(cx - 7)},{Txt.F(faceY + 9)} Q{Txt.F(cx)},{Txt.F(faceY + 2)} {Txt.F(cx + 7)},{Txt.F(faceY + 9)}", null, Pal.Ink, 1.4);
            else svg.Line(cx - 6, faceY + 7, cx + 6, faceY + 7, Pal.Ink, 1.4);
            var lines = Txt.Wrap(name, W - 14, 12);
            double h = Math.Max(44, Svg.LinesHeight(lines.Count, 12) + 22);
            svg.Rect(cx - W / 2, FaceBottom + 20, W, h, Pal.Soft(sec, 0.8), Pal.Cat(sec), 1, 4);
            svg.Lines(cx, FaceBottom + 20 + (h - 12) / 2, lines, size: 12);
            for (int a = 0; a < who.Count; a++)
                svg.Circle(cx - (who.Count - 1) * 7 + a * 14, FaceBottom + 20 + h - 9, 5, Pal.Cat(actors.IndexOf(who[a]) + 1), Pal.Bg, 1, title: who[a]);
        }
        double end = x0 + tasks.Count * (W + Gap), arrowY = svg.MaxY + 16;
        svg.Line(x0, arrowY, end, arrowY, Pal.Dim, 1.5);
        svg.Marker(Marker.Arrow, new(end + 8, arrowY), new(end, arrowY), Pal.Dim);
        svg.Title(input.Title);
        return svg.Finish("journey", input.Label, input.AccDescr);
    }
}

/// <summary>Quadrant charts: the axes' names, the four quadrants' names, and points (with radius, colour and classes).</summary>
internal static class Quadrant
{
    public static string? Render(DiagramInput input)
    {
        string xl = "", xr = "", yb = "", yt = "";
        var quadrants = new string[4];
        var points = new List<(string Name, double X, double Y, Dictionary<string, string> Style)>();
        var classes = new Dictionary<string, Dictionary<string, string>>();
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^(?<axis>[xy])-axis\s+(?<a>.*?)(?:\s*-->\s*(?<b>.*))?$")).Success)
            {
                string a = Txt.Label(m.Groups["a"].Value), b = Txt.Label(m.Groups["b"].Value);
                if (m.Groups["axis"].Value == "x") (xl, xr) = (a, b); else (yb, yt) = (a, b);
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^quadrant-(?<n>[1-4])\s+(?<text>.*)$")).Success) { quadrants[Num.Int(m.Groups["n"].Value, 1, 4) - 1] = Txt.Label(m.Groups["text"].Value); continue; }
            if ((m = Regex.Match(s.Text, @"^classDef\s+(?<name>\S+)\s+(?<props>.*)$")).Success) { classes[m.Groups["name"].Value] = Flowchart.Props(m.Groups["props"].Value); continue; }
            if ((m = Regex.Match(s.Text, @"^(?<name>.+?)(?::::(?<cls>\w+))?\s*:\s*\[\s*(?<x>[^,\]]+)\s*,\s*(?<y>[^\]]+)\]\s*(?<style>.*)$")).Success)
            {
                if (!Num.TryParse(m.Groups["x"].Value, out double x) || !Num.TryParse(m.Groups["y"].Value, out double y) || x is < 0 or > 1 || y is < 0 or > 1)
                {
                    input.Bad(s, $"[{m.Groups["x"].Value}, {m.Groups["y"].Value}]");
                    continue;
                }
                if (points.Count >= 1000) { input.TooLarge(s, 1000); break; }
                var style = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (m.Groups["cls"].Success && classes.TryGetValue(m.Groups["cls"].Value, out var c)) foreach (var p in c) style[p.Key] = p.Value;
                foreach (var p in Flowchart.Props(m.Groups["style"].Value)) style[p.Key] = p.Value;
                points.Add((Txt.Label(m.Groups["name"].Value), x, y, style));
                continue;
            }
            input.Unknown(s);
        }
        var svg = new Svg();
        const double S = 440;
        string[] fills = ["#e3ecfa", "#eef3fb", "#f6f8fa", "#edf6f0"];
        // quadrant-1 top right, 2 top left, 3 bottom left, 4 bottom right.
        (double X, double Y)[] at = [(S / 2, 0), (0, 0), (0, S / 2), (S / 2, S / 2)];
        for (int q = 0; q < 4; q++)
        {
            svg.Rect(at[q].X, at[q].Y, S / 2, S / 2, fills[q], Pal.Bg, 2);
            if (quadrants[q] is { } name) svg.Lines(at[q].X + S / 4, at[q].Y + (points.Count > 0 ? 22 : S / 4), Txt.Wrap(name, S / 2 - 20), bold: true);
        }
        svg.Text(S / 4, S + 20, xl, size: 12, fill: Pal.Dim);
        svg.Text(S * 3 / 4, S + 20, xr, size: 12, fill: Pal.Dim);
        svg.Text(-10, S * 3 / 4, yb, size: 12, fill: Pal.Dim, rotate: -90);
        svg.Text(-10, S / 4, yt, size: 12, fill: Pal.Dim, rotate: -90);
        foreach (var (name, x, y, style) in points)
        {
            double px = x * S, py = (1 - y) * S;
            double r = Flowchart.Number(style.GetValueOrDefault("radius"), 5);
            svg.Circle(px, py, Math.Clamp(r, 1, 30), Pal.User(style.GetValueOrDefault("color")) ?? Pal.Accent,
                Pal.User(style.GetValueOrDefault("stroke-color")) ?? Pal.Bg, Flowchart.Number(style.GetValueOrDefault("stroke-width"), 1), title: name);
            svg.Text(px, py + r + 14, name, size: 12);
        }
        svg.Title(input.Title);
        return svg.Finish("quadrant", input.Label, input.AccDescr);
    }
}

/// <summary>XY charts: bars and lines over categories or numbers, vertical or <c>horizontal</c>, axis titles and ranges.</summary>
internal static class XyChart
{
    public static string? Render(DiagramInput input)
    {
        bool horizontal = Regex.IsMatch(input.Header, @"\bhorizontal\b");
        string xTitle = "", yTitle = "";
        List<string>? categories = null;
        double? xMin = null, xMax = null, yMin = null, yMax = null;
        var series = new List<(bool Bar, string Name, List<double> Values)>();
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^(?<axis>[xy])-axis\s*(?<title>""[^""]*""|[^\s\[""]+(?=\s|$))?\s*(?:\[(?<list>.*)\]|(?<min>[-\d.eE+]+)\s*-->\s*(?<max>[-\d.eE+]+))?\s*$")).Success)
            {
                string title = m.Groups["title"].Success ? Txt.Label(m.Groups["title"].Value) : "";
                bool x = m.Groups["axis"].Value == "x";
                if (x) xTitle = title; else yTitle = title;
                if (m.Groups["list"].Success && x)
                    categories = Regex.Matches(m.Groups["list"].Value, @"""[^""]*""|[^,]+").Select(c => Txt.Label(c.Value.Trim())).Take(1000).ToList();
                if (m.Groups["min"].Success && Num.TryParse(m.Groups["min"].Value, out double from) && Num.TryParse(m.Groups["max"].Value, out double to))
                {
                    if (x) (xMin, xMax) = (from, to); else (yMin, yMax) = (from, to);
                }
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^(?<kind>bar|line)\s*(?<name>""[^""]*"")?\s*\[(?<values>[^\]]*)\]$")).Success)
            {
                var values = Num.List(m.Groups["values"].Value);
                if (values.Any(double.IsNaN)) { input.Bad(s, m.Groups["values"].Value); values = values.Select(v => double.IsNaN(v) ? 0 : v).ToList(); }
                if (series.Count >= 50) { input.TooLarge(s, 50); break; }
                series.Add((m.Groups["kind"].Value == "bar", Txt.Label(m.Groups["name"].Value), values.Take(1000).ToList()));
                continue;
            }
            input.Unknown(s);
        }
        if (series.Count == 0) return null;
        int count = Math.Max(categories?.Count ?? 0, series.Max(x => x.Values.Count));
        if (count == 0) return null;
        categories ??= Enumerable.Range(0, count).Select(i => xMin is double a && xMax is double b && count > 1
            ? Num.Short(a + (b - a) * i / (count - 1)) : (i + 1).ToString(CultureInfo.InvariantCulture)).ToList();
        while (categories.Count < count) categories.Add("");
        var all = series.SelectMany(x => x.Values).ToList();
        double lo = yMin ?? Math.Min(0, all.Min()), hi = yMax ?? all.Max();
        var (axisMin, axisMax, step) = yMin is null && yMax is null ? Num.Nice(lo, hi) : (lo, hi <= lo ? lo + 1 : hi, Num.Nice(lo, hi).Step);

        var svg = new Svg();
        double length = Math.Max(400, Math.Min(900, count * 56)), depth = 300;
        double band = length / count;
        // In plot units: along the categories (a) and along the values (v); turned for a horizontal chart.
        Pt P(double a, double v) => horizontal ? new(v, a) : new(a, depth - v);
        double V(double value) => (value - axisMin) / (axisMax - axisMin) * depth;

        int ticks = 0;
        for (double t = axisMin; t <= axisMax + step * 1e-6 && ticks < 50; t += step, ticks++)
        {
            Pt a = P(0, V(t)), b = P(length, V(t));
            svg.Line(a.X, a.Y, b.X, b.Y, Pal.Grid, 1);
            Pt label = P(-8, V(t));
            if (horizontal) svg.Text(label.X, length + 18, Num.Short(t), size: 11, fill: Pal.Dim);
            else svg.Text(label.X, label.Y + 4, Num.Short(t), "end", Pal.Dim, 11);
        }
        for (int i = 0; i < count; i++)
        {
            Pt c = P(band * (i + 0.5), 0);
            string text = Txt.Fit(categories[i], horizontal ? 120 : band * 1.6, 11);
            if (horizontal) svg.Text(-8, c.Y + 4, text, "end", Pal.Dim, 11);
            else if (Txt.Width(text, 11) > band - 4) svg.Text(c.X + 4, depth + 14, text, "end", Pal.Dim, 11, rotate: -45);
            else svg.Text(c.X, depth + 16, text, size: 11, fill: Pal.Dim);
        }
        if (horizontal)
        {
            svg.Line(0, 0, 0, length, Pal.Dim, 1.2);
            svg.Line(0, length, depth, length, Pal.Dim, 1.2);
        }
        else
        {
            svg.Line(0, depth, length, depth, Pal.Dim, 1.2);
            svg.Line(0, 0, 0, depth, Pal.Dim, 1.2);
        }

        var bars = series.Select((x, i) => (x, i)).Where(p => p.x.Bar).ToList();
        double barWidth = band * 0.7 / Math.Max(1, bars.Count);
        for (int b = 0; b < bars.Count; b++)
        {
            var (x, si) = bars[b];
            for (int i = 0; i < x.Values.Count && i < count; i++)
            {
                double a0 = band * i + band * 0.15 + b * barWidth;
                double v0 = V(Math.Clamp(0, axisMin, axisMax)), v1 = V(Math.Clamp(x.Values[i], axisMin, axisMax));
                Pt p0 = P(a0, Math.Min(v0, v1)), p1 = P(a0 + barWidth, Math.Max(v0, v1));
                svg.Rect(Math.Min(p0.X, p1.X), Math.Min(p0.Y, p1.Y), Math.Abs(p1.X - p0.X), Math.Abs(p1.Y - p0.Y), Pal.Cat(si), null, 0,
                    title: $"{(x.Name.Length > 0 ? x.Name + ", " : "")}{categories[i]}: {Num.Short(x.Values[i])}");
            }
        }
        foreach (var (x, si) in series.Select((x, i) => (x, i)).Where(p => !p.x.Bar))
        {
            var pts = x.Values.Take(count).Select((v, i) => P(band * (i + 0.5), V(Math.Clamp(v, axisMin, axisMax)))).ToList();
            if (pts.Count >= 2) svg.Polyline(pts, Pal.Cat(si), 2.5);
            foreach (var p in pts) svg.Circle(p.X, p.Y, 3, Pal.Cat(si), Pal.Bg, 1);
        }
        if (horizontal)
        {
            if (xTitle.Length > 0) svg.Text(-Math.Max(60, categories.Max(c => Txt.Width(Txt.Fit(c, 120, 11), 11))) - 20, length / 2, xTitle, bold: true, rotate: -90);
            if (yTitle.Length > 0) svg.Text(depth / 2, length + 40, yTitle, bold: true);
        }
        else
        {
            if (xTitle.Length > 0) svg.Text(length / 2, depth + 44, xTitle, bold: true);
            if (yTitle.Length > 0) svg.Text(-48, depth / 2, yTitle, bold: true, rotate: -90);
        }
        // Names of the series, when they have them.
        var named = series.Select((x, i) => (x, i)).Where(p => p.x.Name.Length > 0).ToList();
        double lx = 0;
        foreach (var (x, i) in named)
        {
            double ly = svg.MinY - 14;
            svg.Rect(lx, ly - 10, 12, 12, Pal.Cat(i), null, 0, 2);
            svg.Text(lx + 18, ly, x.Name, "start", size: 12);
            lx += Txt.Width(x.Name, 12) + 40;
        }
        svg.Title(input.Title);
        return svg.Finish("xychart", input.Label, input.AccDescr);
    }
}

/// <summary>Radar charts: axes, curves (values in order or by axis), <c>min</c>/<c>max</c>, <c>ticks</c>, a circular or
/// polygonal <c>graticule</c> and the legend.</summary>
internal static class Radar
{
    public static string? Render(DiagramInput input)
    {
        var axes = new List<(string Id, string Label)>();
        var curves = new List<(string Label, List<string> Raw, Stmt Line)>();
        double? min = null, max = null;
        int ticks = 5;
        bool circle = true, legend = true;
        foreach (var s in input.Lines)
        {
            Match m;
            if ((m = Regex.Match(s.Text, @"^axis\s+(?<list>.+)$")).Success)
            {
                foreach (Match a in Regex.Matches(m.Groups["list"].Value, @"(?<id>[^\s,\[]+)\s*(?:\[(?<label>[^\]]*)\])?"))
                    if (axes.Count < 100) axes.Add((a.Groups["id"].Value, a.Groups["label"].Success ? Txt.Label(a.Groups["label"].Value) : a.Groups["id"].Value));
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^curve\s+(?<list>.+)$")).Success)
            {
                foreach (Match c in Regex.Matches(m.Groups["list"].Value, @"(?<id>[^\s,\[{]+)\s*(?:\[(?<label>[^\]]*)\])?\s*\{(?<values>[^}]*)\}"))
                    if (curves.Count < 30) curves.Add((c.Groups["label"].Success ? Txt.Label(c.Groups["label"].Value) : c.Groups["id"].Value,
                        c.Groups["values"].Value.Split(',').Select(v => v.Trim()).ToList(), s));
                continue;
            }
            if ((m = Regex.Match(s.Text, @"^(?<key>max|min|ticks|graticule|showLegend)\s+(?<value>\S+)$")).Success)
            {
                string key = m.Groups["key"].Value, value = m.Groups["value"].Value;
                if (key == "graticule") circle = value != "polygon";
                else if (key == "showLegend") legend = value != "false";
                else if (!Num.TryParse(value, out double v)) input.Bad(s, value);
                else if (key == "max") max = v;
                else if (key == "min") min = v;
                else ticks = Math.Clamp((int)v, 1, 20);
                continue;
            }
            input.Unknown(s);
        }
        if (axes.Count < 3 && curves.Count == 0) return null;
        while (axes.Count < 3) axes.Add(("", ""));
        var values = new List<double[]>();
        foreach (var (label, raw, line) in curves)
        {
            var v = new double[axes.Count];
            bool keyed = raw.Any(r => r.Contains(':'));
            for (int k = 0; k < raw.Count; k++)
            {
                string text = raw[k];
                int at = k;
                if (keyed)
                {
                    var parts = text.Split(':', 2);
                    at = axes.FindIndex(a => a.Id == parts[0].Trim());
                    if (at < 0) { input.Undefined(line, parts[0].Trim()); continue; }
                    text = parts.Length > 1 ? parts[1] : "";
                }
                if (at >= axes.Count) break;
                if (Num.TryParse(text, out double d)) v[at] = d; else if (text.Length > 0) input.Bad(line, text);
            }
            values.Add(v);
        }
        double hi = max ?? Math.Max(1, values.SelectMany(v => v).DefaultIfEmpty(1).Max());
        double lo = min ?? 0;
        if (hi <= lo) hi = lo + 1;
        var svg = new Svg();
        const double R = 160;
        int n = axes.Count;
        Pt At(int k, double fraction)
        {
            double a = -Math.PI / 2 + k * 2 * Math.PI / n;
            return new(R * fraction * Math.Cos(a), R * fraction * Math.Sin(a));
        }
        for (int t = 1; t <= ticks; t++)
        {
            double f = (double)t / ticks;
            if (circle) svg.Circle(0, 0, R * f, null, Pal.Grid, 1);
            else svg.Polygon(Enumerable.Range(0, n).Select(k => At(k, f)), null, Pal.Grid, 1);
        }
        for (int k = 0; k < n; k++)
        {
            var end = At(k, 1);
            svg.Line(0, 0, end.X, end.Y, Pal.Grid, 1);
            var label = At(k, 1.12);
            svg.Text(label.X, label.Y + 4, axes[k].Label, Math.Abs(label.X) < 5 ? "middle" : label.X > 0 ? "start" : "end", size: 12);
        }
        for (int c = 0; c < values.Count; c++)
        {
            var pts = values[c].Select((v, k) => At(k, Math.Clamp((v - lo) / (hi - lo), 0, 1.2))).ToList();
            string d = "M" + string.Join(" L", pts.Select(p => Txt.F(p.X) + "," + Txt.F(p.Y))) + " Z";
            svg.Path(d, Pal.Cat(c), null, 0, extent: pts, opacity: 0.22);
            svg.Polygon(pts, null, Pal.Cat(c), 2, title: curves[c].Label);
        }
        if (legend)
            for (int c = 0; c < curves.Count; c++)
            {
                svg.Rect(R + 60, -R + c * 22 - 10, 12, 12, Pal.Cat(c), null, 0, 2);
                svg.Text(R + 78, -R + c * 22, curves[c].Label, "start", size: 12);
            }
        svg.Title(input.Title);
        return svg.Finish("radar", input.Label, input.AccDescr);
    }
}
