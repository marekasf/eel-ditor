using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>A point of a diagram.</summary>
internal readonly record struct Pt(double X, double Y)
{
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double k) => new(a.X * k, a.Y * k);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public Pt Unit => Length < 1e-9 ? new(1, 0) : this * (1 / Length);
}

/// <summary>The colours of the light page. The preview turns them into its theme's (light stays light, dark gets the
/// lightness of each colour reversed between the theme's background and text).</summary>
internal static class Pal
{
    public const string Ink = "#1f2328", Dim = "#57606a", Faint = "#8c959f", Grid = "#d0d7de", Band = "#f3f5f8", Bg = "#ffffff",
        Accent = "#3b7ddd", AccentSoft = "#dbe9fc", ClusterFill = "#f6f8fa", NoteFill = "#fff8c5", NoteStroke = "#d4a72c",
        Red = "#cf222e", RedSoft = "#fde2e1", Purple = "#8250df", Green = "#2da44e", GreenSoft = "#dafbe1", Yellow = "#bf8700";

    private static readonly string[] Categorical =
        ["#3b7ddd", "#e8833a", "#2da44e", "#d6409f", "#8250df", "#1b9aaa", "#bf8700", "#cf222e", "#6e7781", "#5a8f29", "#b35900", "#0550ae"];

    public static string Cat(int i) => Categorical[((i % Categorical.Length) + Categorical.Length) % Categorical.Length];

    /// <summary>A category's colour mixed with white (<paramref name="white"/> from 0 to 1).</summary>
    public static string Soft(int i, double white = 0.75) => Mix(Cat(i), white);

    public static string Mix(string hex, double white)
    {
        int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
        int M(int c) => (int)Math.Round(c + (255 - c) * white);
        return $"#{M(r):x2}{M(g):x2}{M(b):x2}";
    }

    /// <summary>A colour the user wrote (style, classDef): #rgb, #rrggbb, rgb(…) or a name; null when it is none of them.</summary>
    public static string? User(string? value)
    {
        if (value is null) return null;
        string v = value.Trim().TrimEnd(';').Trim();
        if (Regex.IsMatch(v, "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) return v;
        if (Regex.IsMatch(v, @"^rgba?\(\s*[\d.]+%?\s*,\s*[\d.]+%?\s*,\s*[\d.]+%?\s*(,\s*[\d.]+\s*)?\)$")) return v;
        if (Regex.IsMatch(v, "^[a-zA-Z]{3,20}$")) return v.ToLowerInvariant();
        return null;
    }
}

/// <summary>Text of diagrams: widths (estimated: the page's browser lays it out), cutting, wrapping and Mermaid's label
/// markup.</summary>
internal static class Txt
{
    public const double Size = 13;

    public static double Width(string text, double size = Size, bool bold = false)
    {
        double w = 0;
        foreach (var r in text.EnumerateRunes())
        {
            int c = r.Value;
            w += c switch
            {
                ' ' or 'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' => 0.3,
                'f' or 't' or 'r' or '(' or ')' or '[' or ']' or '-' => 0.38,
                'm' or 'w' or 'M' or 'W' => 0.86,
                >= 'A' and <= 'Z' => 0.68,
                >= '0' and <= '9' => 0.56,
                >= 0x1100 when IsWide(c) => 1.0,
                _ => 0.53,
            };
        }
        return w * size * (bold ? 1.07 : 1);
    }

    private static bool IsWide(int c) => c is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3
        or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F or >= 0xFF00 and <= 0xFF60 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000;

    public static double Width(IReadOnlyList<string> lines, double size = Size, bool bold = false) =>
        lines.Count == 0 ? 0 : lines.Max(l => Width(l, size, bold));

    /// <summary>The text, cut with "…" to fit <paramref name="width"/>.</summary>
    public static string Fit(string text, double width, double size = Size, bool bold = false)
    {
        if (Width(text, size, bold) <= width) return text;
        var runes = text.EnumerateRunes().Select(r => r.ToString()).ToList();
        while (runes.Count > 1 && Width(string.Concat(runes) + "…", size, bold) > width) runes.RemoveAt(runes.Count - 1);
        return string.Concat(runes).TrimEnd() + "…";
    }

    /// <summary>The label's lines: its own breaks, and each line wrapped at words to <paramref name="width"/>.</summary>
    public static List<string> Wrap(string text, double width, double size = Size, bool bold = false)
    {
        var result = new List<string>();
        foreach (var line in Lines(text))
        {
            if (Width(line, size, bold) <= width) { result.Add(line); continue; }
            var current = new StringBuilder();
            foreach (var word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && Width(candidate, size, bold) > width)
                {
                    result.Add(current.ToString());
                    current.Clear().Append(word);
                }
                else current.Clear().Append(candidate);
            }
            if (current.Length > 0) result.Add(current.ToString());
        }
        if (result.Count > 40) result = [.. result.Take(39), "…"];
        return result;
    }

    /// <summary>The lines of a label: split at <c>&lt;br&gt;</c> (and <c>\n</c>).</summary>
    public static List<string> Lines(string text) =>
        Regex.Split(text, @"<br\s*/?>|\\n", RegexOptions.IgnoreCase).Select(l => l.Trim()).ToList() is var l && l.Count > 0 ? l : [""];

    /// <summary>A label as written in Mermaid made plain: quotes and markdown-string backticks removed, entity codes
    /// (<c>#quot;</c>, <c>#9829;</c>) decoded, <c>**bold**</c> and <c>*italic*</c> markers and other HTML tags dropped.</summary>
    public static string Label(string? raw)
    {
        if (raw is null) return "";
        string s = raw.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"') s = s[1..^1].Trim();
        if (s.Length >= 2 && s[0] == '`' && s[^1] == '`')
        {
            s = s[1..^1].Trim();
            s = s.Replace("\r", "").Replace("\n", "<br>");
            s = Regex.Replace(s, @"\*\*(.+?)\*\*|__(.+?)__", m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            s = Regex.Replace(s, @"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])|(?<!\w)_(?!\s)(.+?)(?<!\s)_(?!\w)", m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        }
        s = Regex.Replace(s, @"#(\d{1,7}|[a-zA-Z]{2,10});", m =>
        {
            string v = m.Groups[1].Value;
            if (char.IsDigit(v[0])) return int.TryParse(v, out int code) && code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(code) : m.Value;
            string decoded = WebUtility.HtmlDecode("&" + v + ";");
            return decoded.StartsWith('&') ? m.Value : decoded;
        });
        s = Regex.Replace(s, @"<(?!br\s*/?>)/?[a-zA-Z][^<>]*>", "", RegexOptions.IgnoreCase);
        s = s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");
        return s;
    }

    public static string F(double v) => double.IsFinite(v) ? Math.Round(v, 1).ToString(CultureInfo.InvariantCulture) : "0";
}

/// <summary>
/// Writes a diagram's SVG and keeps track of how far it reaches, so the picture's box fits what is drawn. Only the
/// elements the preview draws are written (rect, line, polyline, polygon, path, circle, ellipse, text), with their
/// colours as attributes; a text is one line.
/// </summary>
internal sealed class Svg
{
    private readonly StringBuilder _b = new();
    private double _minX = double.PositiveInfinity, _minY = double.PositiveInfinity, _maxX = double.NegativeInfinity, _maxY = double.NegativeInfinity;

    public bool IsEmpty => _b.Length == 0;
    public double MinX => _minX;
    public double MaxX => _maxX;
    public double MinY => _minY;
    public double MaxY => _maxY;

    public void Extend(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return;
        _minX = Math.Min(_minX, x); _maxX = Math.Max(_maxX, x);
        _minY = Math.Min(_minY, y); _maxY = Math.Max(_maxY, y);
    }

    private static string F(double v) => Txt.F(v);
    private static string E(string s) => WebUtility.HtmlEncode(s);

    private void Paint(string? fill, string? stroke, double width, string? dash, double opacity = 1)
    {
        _b.Append(" fill=\"").Append(fill ?? "none").Append('"');
        if (stroke is not null) _b.Append(" stroke=\"").Append(stroke).Append("\" stroke-width=\"").Append(F(width)).Append('"');
        if (dash is not null) _b.Append(" stroke-dasharray=\"").Append(dash).Append('"');
        if (opacity < 1) _b.Append(" opacity=\"").Append(F(Math.Max(0, opacity))).Append('"');
    }

    private void End(string? title)
    {
        if (title is null) { _b.Append("/>\n"); return; }
        _b.Append("><title>").Append(E(title)).Append("</title></").Append(_lastElement).Append(">\n");
    }

    private string _lastElement = "";

    private void Open(string element, string? cls)
    {
        _lastElement = element;
        _b.Append('<').Append(element);
        if (cls is not null) _b.Append(" class=\"").Append(cls).Append('"');
    }

    public void Rect(double x, double y, double w, double h, string? fill, string? stroke = null, double width = 1, double rx = 0,
        string? dash = null, string? cls = null, string? title = null, double opacity = 1)
    {
        w = Math.Max(0, w); h = Math.Max(0, h);
        Open("rect", cls);
        _b.Append(" x=\"").Append(F(x)).Append("\" y=\"").Append(F(y)).Append("\" width=\"").Append(F(w)).Append("\" height=\"").Append(F(h)).Append('"');
        if (rx > 0) _b.Append(" rx=\"").Append(F(rx)).Append('"');
        Paint(fill, stroke, width, dash, opacity);
        End(title);
        Extend(x, y); Extend(x + w, y + h);
    }

    public void Line(double x1, double y1, double x2, double y2, string stroke, double width = 1, string? dash = null, string? cls = null)
    {
        Open("line", cls);
        _b.Append(" x1=\"").Append(F(x1)).Append("\" y1=\"").Append(F(y1)).Append("\" x2=\"").Append(F(x2)).Append("\" y2=\"").Append(F(y2)).Append('"');
        Paint(null, stroke, width, dash);
        End(null);
        Extend(x1, y1); Extend(x2, y2);
    }

    public void Polygon(IEnumerable<Pt> points, string? fill, string? stroke = null, double width = 1, string? cls = null, string? title = null, string? dash = null)
    {
        Open("polygon", cls);
        _b.Append(" points=\"");
        bool first = true;
        foreach (var p in points)
        {
            if (!first) _b.Append(' ');
            _b.Append(F(p.X)).Append(',').Append(F(p.Y));
            Extend(p.X, p.Y);
            first = false;
        }
        _b.Append('"');
        Paint(fill, stroke, width, dash);
        End(title);
    }

    public void Polyline(IEnumerable<Pt> points, string stroke, double width = 1, string? dash = null, string? cls = null)
    {
        Open("polyline", cls);
        _b.Append(" points=\"");
        bool first = true;
        foreach (var p in points)
        {
            if (!first) _b.Append(' ');
            _b.Append(F(p.X)).Append(',').Append(F(p.Y));
            Extend(p.X, p.Y);
            first = false;
        }
        _b.Append('"');
        Paint(null, stroke, width, dash);
        End(null);
    }

    /// <summary>A path; <paramref name="extent"/>: points that bound it (its data is not read back).</summary>
    public void Path(string data, string? fill, string? stroke = null, double width = 1, string? dash = null, IEnumerable<Pt>? extent = null,
        string? cls = null, string? title = null, double opacity = 1)
    {
        Open("path", cls);
        _b.Append(" d=\"").Append(data).Append('"');
        Paint(fill, stroke, width, dash, opacity);
        End(title);
        if (extent is not null) foreach (var p in extent) Extend(p.X, p.Y);
    }

    public void Circle(double cx, double cy, double r, string? fill, string? stroke = null, double width = 1, string? cls = null, string? title = null, string? dash = null)
    {
        Open("circle", cls);
        _b.Append(" cx=\"").Append(F(cx)).Append("\" cy=\"").Append(F(cy)).Append("\" r=\"").Append(F(Math.Max(0, r))).Append('"');
        Paint(fill, stroke, width, dash);
        End(title);
        Extend(cx - r, cy - r); Extend(cx + r, cy + r);
    }

    public void Ellipse(double cx, double cy, double rx, double ry, string? fill, string? stroke = null, double width = 1, string? cls = null, string? dash = null, double opacity = 1)
    {
        Open("ellipse", cls);
        _b.Append(" cx=\"").Append(F(cx)).Append("\" cy=\"").Append(F(cy)).Append("\" rx=\"").Append(F(Math.Max(0, rx))).Append("\" ry=\"").Append(F(Math.Max(0, ry))).Append('"');
        Paint(fill, stroke, width, dash, opacity);
        End(null);
        Extend(cx - rx, cy - ry); Extend(cx + rx, cy + ry);
    }

    /// <summary>One line of text with its baseline at <paramref name="y"/>. <paramref name="rotate"/>: -90 turns it to read
    /// upwards around (x, y).</summary>
    public void Text(double x, double y, string text, string anchor = "middle", string fill = Pal.Ink, double size = Txt.Size,
        bool bold = false, bool italic = false, double rotate = 0, string? cls = null)
    {
        if (text.Length == 0) return;
        Open("text", cls);
        _b.Append(" x=\"").Append(F(x)).Append("\" y=\"").Append(F(y)).Append("\" text-anchor=\"").Append(anchor).Append("\" fill=\"").Append(fill).Append('"');
        if (size != Txt.Size) _b.Append(" font-size=\"").Append(F(size)).Append('"');
        if (bold) _b.Append(" font-weight=\"bold\"");
        if (italic) _b.Append(" font-style=\"italic\"");
        if (rotate != 0) _b.Append(" transform=\"rotate(").Append(F(rotate)).Append(' ').Append(F(x)).Append(' ').Append(F(y)).Append(")\"");
        _b.Append('>').Append(E(text)).Append("</text>\n");
        double w = Txt.Width(text, size, bold);
        double x0 = anchor switch { "middle" => x - w / 2, "end" => x - w, _ => x };
        if (rotate == 0) { Extend(x0, y - size * 0.8); Extend(x0 + w, y + size * 0.25); }
        else
        {
            // Turned a quarter: along y.
            double y0 = anchor switch { "middle" => y + w / 2, "end" => y + w, _ => y };
            Extend(x - size * 0.8, y0 - w); Extend(x + size * 0.25, y0);
        }
    }

    /// <summary>Lines of text centred around (cx, cy).</summary>
    public void Lines(double cx, double cy, IReadOnlyList<string> lines, string anchor = "middle", string fill = Pal.Ink, double size = Txt.Size,
        bool bold = false, bool italic = false)
    {
        double lineHeight = size * 1.25;
        double top = cy - lines.Count * lineHeight / 2;
        for (int i = 0; i < lines.Count; i++)
            Text(cx, top + i * lineHeight + lineHeight * 0.75, lines[i], anchor, fill, size, bold, italic);
    }

    public static double LinesHeight(int count, double size = Txt.Size) => count * size * 1.25;

    /// <summary>The SVG element, with a margin around what is drawn. <paramref name="type"/>: the class naming the diagram.</summary>
    public string Finish(string type, string? label, string? description, double margin = 10)
    {
        if (!double.IsFinite(_minX)) Extend(0, 0);
        double x = _minX - margin, y = _minY - margin, w = _maxX - _minX + 2 * margin, h = _maxY - _minY + 2 * margin;
        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"eel-diagram ").Append(type).Append("\" role=\"img\" viewBox=\"")
          .Append(F(x)).Append(' ').Append(F(y)).Append(' ').Append(F(w)).Append(' ').Append(F(h)).Append("\" width=\"").Append(F(w))
          .Append("\" height=\"").Append(F(h)).Append("\" font-family=\"Segoe UI, Helvetica Neue, Arial, sans-serif\" font-size=\"")
          .Append(F(Txt.Size)).Append('"');
        if (!string.IsNullOrWhiteSpace(label)) sb.Append(" aria-label=\"").Append(E(label)).Append('"');
        sb.Append(">\n");
        if (!string.IsNullOrWhiteSpace(label)) sb.Append("<title>").Append(E(label)).Append("</title>\n");
        if (!string.IsNullOrWhiteSpace(description)) sb.Append("<desc>").Append(E(description)).Append("</desc>\n");
        sb.Append(_b).Append("</svg>");
        return sb.ToString();
    }

    /// <summary>The diagram's title, centred above what is drawn.</summary>
    public void Title(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        if (!double.IsFinite(_minX)) Extend(0, 0);
        Text((_minX + _maxX) / 2, _minY - 14, title, "middle", Pal.Ink, 16, bold: true, cls: "title");
    }

    // ------------------------------------------------------------------ helpers shared by the diagrams

    /// <summary>A smooth path through the points (straight when there are two).</summary>
    public static string Curve(IReadOnlyList<Pt> p)
    {
        var sb = new StringBuilder();
        sb.Append('M').Append(F(p[0].X)).Append(',').Append(F(p[0].Y));
        if (p.Count == 2) { sb.Append(" L").Append(F(p[1].X)).Append(',').Append(F(p[1].Y)); return sb.ToString(); }
        for (int i = 0; i + 1 < p.Count; i++)
        {
            Pt p0 = i > 0 ? p[i - 1] : p[i], p1 = p[i], p2 = p[i + 1], p3 = i + 2 < p.Count ? p[i + 2] : p2;
            Pt c1 = p1 + (p2 - p0) * (1.0 / 6), c2 = p2 - (p3 - p1) * (1.0 / 6);
            sb.Append(" C").Append(F(c1.X)).Append(',').Append(F(c1.Y)).Append(' ').Append(F(c2.X)).Append(',').Append(F(c2.Y))
              .Append(' ').Append(F(p2.X)).Append(',').Append(F(p2.Y));
        }
        return sb.ToString();
    }

    /// <summary>Lines drawn through points, with rounded corners.</summary>
    public static string Rounded(IReadOnlyList<Pt> p, double radius = 6)
    {
        var sb = new StringBuilder();
        sb.Append('M').Append(F(p[0].X)).Append(',').Append(F(p[0].Y));
        for (int i = 1; i < p.Count; i++)
        {
            if (i + 1 < p.Count)
            {
                Pt a = p[i - 1], b = p[i], c = p[i + 1];
                double r = Math.Min(radius, Math.Min((b - a).Length, (c - b).Length) / 2);
                Pt b1 = b - (b - a).Unit * r, b2 = b + (c - b).Unit * r;
                sb.Append(" L").Append(F(b1.X)).Append(',').Append(F(b1.Y)).Append(" Q").Append(F(b.X)).Append(',').Append(F(b.Y))
                  .Append(' ').Append(F(b2.X)).Append(',').Append(F(b2.Y));
            }
            else sb.Append(" L").Append(F(p[i].X)).Append(',').Append(F(p[i].Y));
        }
        return sb.ToString();
    }

    /// <summary>The end of a line: an arrow and the like, its tip at <paramref name="tip"/>, coming from
    /// <paramref name="from"/>. Returns how far back the line should stop.</summary>
    public double Marker(Marker kind, Pt tip, Pt from, string color, double width = 1.5)
    {
        Pt d = (tip - from).Unit, n = new(-d.Y, d.X);
        switch (kind)
        {
            case Mermaid.Marker.Arrow:
                Polygon([tip, tip - d * 10 + n * 4.5, tip - d * 10 - n * 4.5], color, color, 1);
                return 8;
            case Mermaid.Marker.OpenArrow:
                Polyline([tip - d * 10 + n * 5, tip, tip - d * 10 - n * 5], color, width);
                return 0;
            case Mermaid.Marker.Triangle:
                Polygon([tip, tip - d * 14 + n * 7, tip - d * 14 - n * 7], Pal.Bg, color, width);
                return 14;
            case Mermaid.Marker.Diamond:
            case Mermaid.Marker.HollowDiamond:
                Polygon([tip, tip - d * 9 + n * 5, tip - d * 18, tip - d * 9 - n * 5], kind == Mermaid.Marker.Diamond ? color : Pal.Bg, color, width);
                return 18;
            case Mermaid.Marker.Circle:
                Circle(tip.X - d.X * 5, tip.Y - d.Y * 5, 4.5, Pal.Bg, color, width);
                return 10;
            case Mermaid.Marker.Cross:
            {
                Pt c = tip - d * 6;
                Line(c.X - 4.5 * (d.X + n.X), c.Y - 4.5 * (d.Y + n.Y), c.X + 4.5 * (d.X + n.X), c.Y + 4.5 * (d.Y + n.Y), color, width);
                Line(c.X - 4.5 * (d.X - n.X), c.Y - 4.5 * (d.Y - n.Y), c.X + 4.5 * (d.X - n.X), c.Y + 4.5 * (d.Y - n.Y), color, width);
                return 0;
            }
            case Mermaid.Marker.HalfArrow:
                Polygon([tip, tip - d * 10 + n * 5, tip - d * 10], color, color, 1);
                return 0;
            default:
                return 0;
        }
    }
}

internal enum Marker { None, Arrow, OpenArrow, Triangle, Diamond, HollowDiamond, Circle, Cross, HalfArrow }
