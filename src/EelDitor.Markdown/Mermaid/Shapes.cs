namespace EelDitor.Markdown.Mermaid;

internal enum NodeShape
{
    Rect, Rounded, Stadium, Subroutine, Cylinder, Circle, DoubleCircle, Asymmetric, Diamond, Hexagon, LeanRight, LeanLeft,
    TrapBottom, TrapTop, Document, SmallCircle, FilledCircle, Bullseye, ForkBar, Text, Ellipse, Cloud, Bang, Card, Triangle,
}

/// <summary>Node shapes (as flowcharts name them) and lines between nodes, shared by the diagrams.</summary>
internal static class Shapes
{
    /// <summary>The shape of a flowchart's <c>@{ shape: … }</c> (and agentflow's), or null.</summary>
    public static NodeShape? Named(string name) => name.Trim().Trim('"', '\'').ToLowerInvariant() switch
    {
        "rect" or "rectangle" or "proc" or "process" or "square" or "lin-rect" or "lined-rectangle" or "div-rect" or "divided-rectangle"
            or "st-rect" or "stacked-rectangle" or "processes" or "procs" or "lined-process" or "shaded-process" or "div-proc"
            or "divided-process" or "tag-rect" or "tag-proc" or "tagged-rectangle" or "tagged-process" or "win-pane" or "internal-storage" => NodeShape.Rect,
        "rounded" or "event" or "delay" or "half-rounded-rectangle" or "task" => NodeShape.Rounded,
        "stadium" or "pill" or "terminal" or "action" => NodeShape.Stadium,
        "subproc" or "subprocess" or "subroutine" or "fr-rect" or "framed-rectangle" or "tool" => NodeShape.Subroutine,
        "cyl" or "cylinder" or "database" or "db" or "das" or "h-cyl" or "horizontal-cylinder" or "lin-cyl" or "disk"
            or "lined-cylinder" or "direct-access-storage" => NodeShape.Cylinder,
        "circle" or "circ" => NodeShape.Circle,
        "dbl-circ" or "double-circle" => NodeShape.DoubleCircle,
        "odd" or "flag" or "paper-tape" => NodeShape.Asymmetric,
        "diam" or "diamond" or "decision" or "question" => NodeShape.Diamond,
        "hex" or "hexagon" or "prepare" => NodeShape.Hexagon,
        "lean-r" or "lean-right" or "in-out" or "input" => NodeShape.LeanRight,
        "lean-l" or "lean-left" or "out-in" => NodeShape.LeanLeft,
        "trap-b" or "trapezoid" or "priority" or "trapezoid-bottom" => NodeShape.TrapBottom,
        "trap-t" or "manual" or "inv-trapezoid" or "trapezoid-top" or "manual-input" or "sl-rect" or "sloped-rectangle" => NodeShape.TrapTop,
        "doc" or "document" or "docs" or "documents" or "st-doc" or "stacked-document" or "lin-doc" or "lined-document"
            or "tag-doc" or "tagged-document" or "refdoc" or "bow-rect" or "stored-data" => NodeShape.Document,
        "sm-circ" or "small-circle" or "start" => NodeShape.SmallCircle,
        "f-circ" or "filled-circle" or "junction" or "cross-circ" or "crossed-circle" or "summary" => NodeShape.FilledCircle,
        "fr-circ" or "framed-circle" or "stop" => NodeShape.Bullseye,
        "fork" or "join" => NodeShape.ForkBar,
        "text" or "brace" or "brace-l" or "brace-r" or "braces" or "comment" => NodeShape.Text,
        "notch-rect" or "card" or "notched-rectangle" or "notch-pent" or "notched-pentagon" or "loop-limit" => NodeShape.Card,
        "tri" or "triangle" or "extract" or "flip-tri" or "flipped-triangle" or "manual-file" or "hourglass" or "collate" => NodeShape.Triangle,
        "cloud" => NodeShape.Cloud,
        "bang" or "bolt" or "com-link" or "lightning-bolt" => NodeShape.Bang,
        _ => null,
    };

    /// <summary>The size of a node around a text of the given size.</summary>
    public static (double W, double H) Size(NodeShape shape, double textW, double textH)
    {
        double w = textW + 30, h = textH + 20;
        return shape switch
        {
            NodeShape.Circle or NodeShape.DoubleCircle => (Math.Max(textW, textH) + 28 + (shape == NodeShape.DoubleCircle ? 10 : 0), Math.Max(textW, textH) + 28 + (shape == NodeShape.DoubleCircle ? 10 : 0)),
            NodeShape.Diamond => (Math.Max(textW + textH + 30, 50), Math.Max(textW / 2 + textH + 30, 50)),
            NodeShape.Hexagon => (w + 20, h),
            NodeShape.LeanLeft or NodeShape.LeanRight or NodeShape.TrapBottom or NodeShape.TrapTop => (w + h, h),
            NodeShape.Stadium => (w + 10, h),
            NodeShape.Subroutine => (w + 16, h),
            NodeShape.Cylinder => (w, h + 16),
            NodeShape.Document => (w, h + 8),
            NodeShape.SmallCircle or NodeShape.FilledCircle => (16, 16),
            NodeShape.Bullseye => (20, 20),
            NodeShape.ForkBar => (70, 8),
            NodeShape.Text => (textW + 8, textH + 6),
            NodeShape.Ellipse or NodeShape.Cloud or NodeShape.Bang => (textW * 1.3 + 30, textH * 1.3 + 24),
            NodeShape.Asymmetric => (w + 14, h),
            NodeShape.Triangle => (textW * 2 + 30, textH * 2 + 20),
            _ => (w, h),
        };
    }

    public static GraphLayout.Shape Outline(NodeShape shape) => shape switch
    {
        NodeShape.Circle or NodeShape.DoubleCircle or NodeShape.SmallCircle or NodeShape.FilledCircle or NodeShape.Bullseye
            or NodeShape.Ellipse or NodeShape.Cloud or NodeShape.Bang => GraphLayout.Shape.Ellipse,
        NodeShape.Diamond => GraphLayout.Shape.Diamond,
        _ => GraphLayout.Shape.Box,
    };

    /// <summary>Draws a node's outline centred at (cx, cy).</summary>
    public static void Draw(Svg svg, NodeShape shape, double cx, double cy, double w, double h, string fill, string stroke, double sw = 1.3,
        string? dash = null, string? title = null)
    {
        double x = cx - w / 2, y = cy - h / 2, r = x + w, b = y + h;
        string F(double v) => Txt.F(v);
        switch (shape)
        {
            case NodeShape.Rect:
                svg.Rect(x, y, w, h, fill, stroke, sw, 0, dash, title: title);
                break;
            case NodeShape.Rounded:
                svg.Rect(x, y, w, h, fill, stroke, sw, 8, dash, title: title);
                break;
            case NodeShape.Stadium:
                svg.Rect(x, y, w, h, fill, stroke, sw, h / 2, dash, title: title);
                break;
            case NodeShape.Subroutine:
                svg.Rect(x, y, w, h, fill, stroke, sw, 0, dash, title: title);
                svg.Line(x + 8, y, x + 8, b, stroke, sw);
                svg.Line(r - 8, y, r - 8, b, stroke, sw);
                break;
            case NodeShape.Cylinder:
            {
                double ry = 7;
                svg.Path($"M{F(x)},{F(y + ry)} A{F(w / 2)},{F(ry)} 0 0 1 {F(r)},{F(y + ry)} L{F(r)},{F(b - ry)} A{F(w / 2)},{F(ry)} 0 0 1 {F(x)},{F(b - ry)} Z",
                    fill, stroke, sw, dash, [new(x, y), new(r, b)], title: title);
                svg.Path($"M{F(x)},{F(y + ry)} A{F(w / 2)},{F(ry)} 0 0 0 {F(r)},{F(y + ry)}", null, stroke, sw);
                break;
            }
            case NodeShape.Circle:
            case NodeShape.DoubleCircle:
                svg.Circle(cx, cy, w / 2, fill, stroke, sw, title: title, dash: dash);
                if (shape == NodeShape.DoubleCircle) svg.Circle(cx, cy, w / 2 - 5, null, stroke, sw);
                break;
            case NodeShape.Ellipse:
                svg.Ellipse(cx, cy, w / 2, h / 2, fill, stroke, sw, dash: dash);
                break;
            case NodeShape.Asymmetric:
                svg.Polygon([new(x, y), new(r, y), new(r, b), new(x, b), new(x + 14, cy)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.Diamond:
                svg.Polygon([new(cx, y), new(r, cy), new(cx, b), new(x, cy)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.Hexagon:
                svg.Polygon([new(x + 12, y), new(r - 12, y), new(r, cy), new(r - 12, b), new(x + 12, b), new(x, cy)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.LeanRight:
                svg.Polygon([new(x + h / 2, y), new(r, y), new(r - h / 2, b), new(x, b)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.LeanLeft:
                svg.Polygon([new(x, y), new(r - h / 2, y), new(r, b), new(x + h / 2, b)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.TrapBottom:
                svg.Polygon([new(x + h / 2, y), new(r - h / 2, y), new(r, b), new(x, b)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.TrapTop:
                svg.Polygon([new(x, y), new(r, y), new(r - h / 2, b), new(x + h / 2, b)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.Document:
                svg.Path($"M{F(x)},{F(y)} L{F(r)},{F(y)} L{F(r)},{F(b - 8)} C{F(r - w / 4)},{F(b - 18)} {F(x + w / 4)},{F(b + 6)} {F(x)},{F(b - 8)} Z",
                    fill, stroke, sw, dash, [new(x, y), new(r, b)], title: title);
                break;
            case NodeShape.SmallCircle:
                svg.Circle(cx, cy, w / 2, Pal.Ink, Pal.Ink, 1, title: title);
                break;
            case NodeShape.FilledCircle:
                svg.Circle(cx, cy, w / 2, stroke, stroke, 1, title: title);
                break;
            case NodeShape.Bullseye:
                svg.Circle(cx, cy, w / 2, Pal.Bg, Pal.Ink, 1.5, title: title);
                svg.Circle(cx, cy, w / 2 - 4, Pal.Ink, null);
                break;
            case NodeShape.ForkBar:
                svg.Rect(x, y, w, h, Pal.Ink, null, 0, 2, title: title);
                break;
            case NodeShape.Text:
                svg.Rect(x, y, w, h, null, null, title: title);
                break;
            case NodeShape.Card:
                svg.Polygon([new(x + 12, y), new(r, y), new(r, b), new(x, b), new(x, y + 12)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.Triangle:
                svg.Polygon([new(cx, y), new(r, b), new(x, b)], fill, stroke, sw, title: title, dash: dash);
                break;
            case NodeShape.Cloud:
            {
                // Bumps around an ellipse.
                int bumps = Math.Clamp((int)((w + h) / 28), 8, 24);
                var sb = new System.Text.StringBuilder();
                for (int k = 0; k <= bumps; k++)
                {
                    double a = k * 2 * Math.PI / bumps;
                    double px = cx + Math.Cos(a) * w / 2 * 0.92, py = cy + Math.Sin(a) * h / 2 * 0.88;
                    if (k == 0) sb.Append('M').Append(F(px)).Append(',').Append(F(py));
                    else
                    {
                        double am = (k - 0.5) * 2 * Math.PI / bumps;
                        sb.Append(" Q").Append(F(cx + Math.Cos(am) * w / 2 * 1.12)).Append(',').Append(F(cy + Math.Sin(am) * h / 2 * 1.12))
                          .Append(' ').Append(F(px)).Append(',').Append(F(py));
                    }
                }
                svg.Path(sb.Append(" Z").ToString(), fill, stroke, sw, dash, [new(x - 4, y - 4), new(r + 4, b + 4)], title: title);
                break;
            }
            case NodeShape.Bang:
            {
                var pts = new List<Pt>();
                int spikes = 12;
                for (int k = 0; k < spikes * 2; k++)
                {
                    double a = k * Math.PI / spikes, f = k % 2 == 0 ? 1.12 : 0.82;
                    pts.Add(new(cx + Math.Cos(a) * w / 2 * f, cy + Math.Sin(a) * h / 2 * f));
                }
                svg.Polygon(pts, fill, stroke, sw, title: title, dash: dash);
                break;
            }
        }
    }

    /// <summary>Draws a line between nodes, with its ends and label. The points are the layout's; the ends are pulled back
    /// for the markers.</summary>
    public static void Edge(Svg svg, List<Pt> points, string stroke, double width, string? dash, Marker start, Marker end,
        IReadOnlyList<string>? label, Pt labelAt, string labelColor = Pal.Ink, bool curved = true)
    {
        if (points.Count < 2) return;
        var p = points.ToList();
        if (end != Marker.None)
        {
            double back = MarkerLength(end);
            svg.Marker(end, p[^1], p[^2], stroke, width);
            p[^1] = Back(p[^1], p[^2], back);
        }
        if (start != Marker.None)
        {
            double back = MarkerLength(start);
            svg.Marker(start, p[0], p[1], stroke, width);
            p[0] = Back(p[0], p[1], back);
        }
        if (width > 0) svg.Path(curved ? Svg.Curve(p) : Svg.Rounded(p), null, stroke, width, dash, p);
        if (label is { Count: > 0 } && label.Any(l => l.Length > 0))
        {
            double lw = Txt.Width(label, 12) + 8, lh = Svg.LinesHeight(label.Count, 12) + 4;
            svg.Rect(labelAt.X - lw / 2, labelAt.Y - lh / 2, lw, lh, Pal.Bg, null, 0, 3, opacity: 0.92);
            svg.Lines(labelAt.X, labelAt.Y, label, fill: labelColor, size: 12);
        }
    }

    public static double MarkerLength(Marker m) => m switch
    {
        Marker.Arrow => 8,
        Marker.Triangle => 14,
        Marker.Diamond or Marker.HollowDiamond => 18,
        Marker.Circle => 10,
        _ => 0,
    };

    private static Pt Back(Pt tip, Pt from, double by)
    {
        var d = tip - from;
        if (d.Length <= by + 1) return tip - d * 0.5;
        return tip - d.Unit * by;
    }

    /// <summary>The line cut where it enters the box (at its end, or at its start when <paramref name="atEnd"/> is false),
    /// for lines that go to a cluster drawn as a box.</summary>
    public static List<Pt> CutAtBox(List<Pt> points, double x, double y, double w, double h, bool atEnd)
    {
        if (points.Count < 2 || !double.IsFinite(x)) return points;
        bool Inside(Pt p) => p.X > x + 0.5 && p.X < x + w - 0.5 && p.Y > y + 0.5 && p.Y < y + h - 0.5;
        var p = atEnd ? points.ToList() : Enumerable.Reverse(points).ToList();
        if (Inside(p[0])) return points;
        for (int i = 1; i < p.Count; i++)
        {
            if (!Inside(p[i])) continue;
            Pt a = p[i - 1], b = p[i];
            double lo = 0, hi = 1;
            for (int k = 0; k < 30; k++)
            {
                double mid = (lo + hi) / 2;
                if (Inside(a + (b - a) * mid)) hi = mid; else lo = mid;
            }
            var cut = p.Take(i).ToList();
            cut.Add(a + (b - a) * lo);
            if (!atEnd) cut.Reverse();
            return cut;
        }
        return points;
    }

    /// <summary>The middle of a line (along its points), for a label without a place of its own.</summary>
    public static Pt Middle(IReadOnlyList<Pt> p)
    {
        if (p.Count == 0) return new(0, 0);
        double total = 0;
        for (int i = 1; i < p.Count; i++) total += (p[i] - p[i - 1]).Length;
        double half = total / 2;
        for (int i = 1; i < p.Count; i++)
        {
            double len = (p[i] - p[i - 1]).Length;
            if (half <= len && len > 0) return p[i - 1] + (p[i] - p[i - 1]) * (half / len);
            half -= len;
        }
        return p[^1];
    }
}
