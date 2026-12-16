using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using EelDitor.App.Editor;
using EelDitor.Core.Html;

namespace EelDitor.App.Views;

/// <summary>
/// A diagram of the preview (<c>&lt;svg class="eel-diagram"&gt;</c>, written for a <c>```mermaid</c> block), drawn from
/// its elements: <c>rect</c>, <c>line</c>, <c>polyline</c>, <c>polygon</c>, <c>path</c>, <c>circle</c>, <c>ellipse</c> and
/// <c>text</c>, no other SVG. The colours written in it are the light page's: a Gantt chart takes the theme's colours by
/// each element's class (<c>band0</c>, <c>task done</c>…); the other diagrams keep their colours in a light theme (white becoming its background) and get
/// each colour's lightness reversed between the theme's background and text in a dark one, so white becomes the
/// background, dark text light, and pale fills dark. Made smaller to fit the preview's width, never larger.
/// </summary>
internal sealed class DiagramView : Control
{
    private abstract record Shape;
    private sealed record RectShape(Rect Rect, double Radius, IBrush? Fill, IPen? Pen) : Shape;
    private sealed record LineShape(Point From, Point To, IPen Line) : Shape;
    private sealed record GeometryShape(Geometry Geometry, IBrush? Fill, IPen? Pen) : Shape;
    private sealed record EllipseShape(Point Center, double Rx, double Ry, IBrush? Fill, IPen? Pen) : Shape;
    private sealed record TextShape(FormattedText Text, Point Origin, Matrix? Transform) : Shape;

    private readonly List<Shape> _shapes = [];
    private readonly double _x, _y, _width, _height;

    /// <summary>Whether an element is a diagram this view draws.</summary>
    internal static bool IsDiagram(HtmlElement e) =>
        e.Name == "svg" && (e.Attr("class") ?? "").Split(' ').Contains("eel-diagram");

    public DiagramView(HtmlElement svg, EditorPalette palette)
    {
        var box = (svg.Attr("viewbox") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (box.Length == 4) (_x, _y, _width, _height) = (Number(box[0]), Number(box[1]), Number(box[2]), Number(box[3]));
        else (_width, _height) = (Number(svg.Attr("width")), Number(svg.Attr("height")));
        if (_width <= 0 || _height <= 0 || _width > 100_000 || _height > 1_000_000 || Math.Abs(_x) > 1_000_000 || Math.Abs(_y) > 1_000_000)
            (_x, _y, _width, _height) = (0, 0, 0, 0);
        double fontSize = Number(svg.Attr("font-size"), 12);
        bool gantt = (svg.Attr("class") ?? "").Split(' ').Contains("gantt");
        var classes = new ThemeColors(palette);
        var theme = new ThemeMap(palette);
        foreach (var e in svg.Descendants())
        {
            string[] cls = (e.Attr("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double width = Number(e.Attr("stroke-width"), 1);
            (IBrush? Fill, IPen? Pen) Paint()
            {
                if (gantt) return classes.Of(cls, width);
                double opacity = Math.Clamp(Number(e.Attr("opacity"), 1), 0, 1);
                var fill = theme.Brush(e.Attr("fill"), opacity * Math.Clamp(Number(e.Attr("fill-opacity"), 1), 0, 1));
                var stroke = theme.Brush(e.Attr("stroke"), opacity);
                IPen? pen = stroke is null || width <= 0 ? null : new Pen(stroke, width, Dash(e.Attr("stroke-dasharray"), width), PenLineCap.Flat, PenLineJoin.Round);
                return (fill, pen);
            }
            switch (e.Name)
            {
                case "rect":
                {
                    var (fill, pen) = Paint();
                    _shapes.Add(new RectShape(new Rect(Number(e.Attr("x")), Number(e.Attr("y")), Math.Max(0, Number(e.Attr("width"))), Math.Max(0, Number(e.Attr("height")))),
                        Number(e.Attr("rx")), fill, pen));
                    break;
                }
                case "line":
                {
                    var (_, pen) = Paint();
                    if (pen is not null)
                        _shapes.Add(new LineShape(new Point(Number(e.Attr("x1")), Number(e.Attr("y1"))), new Point(Number(e.Attr("x2")), Number(e.Attr("y2"))), pen));
                    break;
                }
                case "polygon":
                case "polyline":
                {
                    var points = (e.Attr("points") ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(p => Number(p)).ToArray();
                    if (points.Length < 4) break;
                    bool closed = e.Name == "polygon";
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(new Point(points[0], points[1]), isFilled: closed);
                        for (int k = 2; k + 1 < points.Length; k += 2) g.LineTo(new Point(points[k], points[k + 1]));
                        g.EndFigure(isClosed: closed);
                    }
                    var (fill, pen) = Paint();
                    _shapes.Add(new GeometryShape(geometry, closed ? fill : null, pen));
                    break;
                }
                case "path":
                {
                    string data = e.Attr("d") ?? "";
                    // Only the path language: numbers, commands, separators.
                    if (data.Length == 0 || data.Length > 200_000 || !Regex.IsMatch(data, @"^[MLHVCSQTAZmlhvcsqtaz0-9eE.,\s+-]+$")) break;
                    Geometry geometry;
                    try { geometry = Geometry.Parse(data); }
                    catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException or InvalidOperationException or IndexOutOfRangeException) { break; }
                    var (fill, pen) = Paint();
                    _shapes.Add(new GeometryShape(geometry, fill, pen));
                    break;
                }
                case "circle":
                case "ellipse":
                {
                    double rx = e.Name == "circle" ? Number(e.Attr("r")) : Number(e.Attr("rx"));
                    double ry = e.Name == "circle" ? rx : Number(e.Attr("ry"));
                    if (rx <= 0 || ry <= 0) break;
                    var (fill, pen) = Paint();
                    _shapes.Add(new EllipseShape(new Point(Number(e.Attr("cx")), Number(e.Attr("cy"))), rx, ry, fill, pen));
                    break;
                }
                case "text":
                {
                    string text = e.InnerText;
                    if (text.Length == 0) break;
                    var weight = e.Attr("font-weight") is "bold" or "700" ? FontWeight.Bold : FontWeight.Normal;
                    var style = e.Attr("font-style") == "italic" ? FontStyle.Italic : FontStyle.Normal;
                    IBrush brush = gantt ? classes.Text(cls) : theme.Brush(e.Attr("fill"), Math.Clamp(Number(e.Attr("opacity"), 1), 0, 1)) ?? palette.Foreground;
                    var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        new Typeface(FontFamily.Default, style, weight), Math.Clamp(Number(e.Attr("font-size"), fontSize), 1, 200), brush);
                    double x = Number(e.Attr("x")), y = Number(e.Attr("y"));
                    double left = x - e.Attr("text-anchor") switch { "middle" => formatted.Width / 2, "end" => formatted.Width, _ => 0 };
                    Matrix? transform = null;
                    var rotate = Regex.Match(e.Attr("transform") ?? "", @"^rotate\(\s*(-?[\d.]+)(?:[\s,]+(-?[\d.]+)[\s,]+(-?[\d.]+))?\s*\)$");
                    if (rotate.Success)
                    {
                        double angle = Number(rotate.Groups[1].Value) * Math.PI / 180;
                        double cx = rotate.Groups[2].Success ? Number(rotate.Groups[2].Value) : 0, cy = rotate.Groups[3].Success ? Number(rotate.Groups[3].Value) : 0;
                        transform = Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(cx, cy);
                    }
                    _shapes.Add(new TextShape(formatted, new Point(left, y - formatted.Baseline), transform));
                    _texts.Add(text);
                    break;
                }
            }
        }
        if (svg.Attr("aria-label") is { Length: > 0 } label) AutomationProperties.SetName(this, label);
    }

    internal int ShapeCount => _shapes.Count;

    /// <summary>The texts drawn, in order (for tests).</summary>
    internal IEnumerable<string> Texts => _texts;
    private readonly List<string> _texts = [];

    /// <summary>The brushes of the shapes, in order (for tests).</summary>
    internal IEnumerable<IBrush> Fills => _shapes.Select(s => s switch
    {
        RectShape r => r.Fill, GeometryShape g => g.Fill, EllipseShape e => e.Fill, _ => null,
    }).OfType<IBrush>();

    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = Scale(availableSize.Width);
        return new Size(_width * scale, _height * scale);
    }

    private double Scale(double available) =>
        _width <= 0 ? 0 : double.IsFinite(available) && available > 0 ? Math.Min(1, available / _width) : 1;

    public override void Render(DrawingContext context)
    {
        double scale = _width <= 0 ? 0 : Math.Min(1, Bounds.Width / _width);
        if (scale <= 0) return;
        using var _ = context.PushTransform(Matrix.CreateTranslation(-_x, -_y) * Matrix.CreateScale(scale, scale));
        using var clip = context.PushClip(new Rect(_x, _y, _width, _height));
        foreach (var shape in _shapes)
        {
            switch (shape)
            {
                case RectShape r:
                    context.DrawRectangle(r.Fill, r.Pen, r.Rect, r.Radius, r.Radius);
                    break;
                case LineShape l:
                    context.DrawLine(l.Line, l.From, l.To);
                    break;
                case GeometryShape g:
                    context.DrawGeometry(g.Fill, g.Pen, g.Geometry);
                    break;
                case EllipseShape e:
                    context.DrawEllipse(e.Fill, e.Pen, e.Center, e.Rx, e.Ry);
                    break;
                case TextShape t when t.Transform is { } m:
                {
                    using var rotated = context.PushTransform(m);
                    context.DrawText(t.Text, t.Origin);
                    break;
                }
                case TextShape t:
                    context.DrawText(t.Text, t.Origin);
                    break;
            }
        }
    }

    private static double Number(string? text, double fallback = 0) =>
        double.TryParse(text?.Replace("px", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : fallback;

    private static DashStyle? Dash(string? text, double width)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(p => Number(p, -1)).ToArray();
        if (parts.Length == 0 || parts.Length > 20 || parts.Any(p => p < 0) || parts.All(p => p == 0)) return null;
        // Avalonia's dashes are in widths of the line; SVG's in pixels.
        return new DashStyle(parts.Select(p => p / Math.Max(0.1, width)), 0);
    }

    /// <summary>The page's colours made the theme's (see the class's summary).</summary>
    internal sealed class ThemeMap(EditorPalette palette)
    {
        private static Color ColorOf(IBrush brush) => brush is ISolidColorBrush s ? s.Color : Colors.Gray;
        private readonly Color _background = ColorOf(palette.Background), _foreground = ColorOf(palette.Foreground);
        private readonly Dictionary<(string, double), IBrush?> _cache = [];

        private bool Dark => Hsl(_background).L < 0.5;

        public IBrush? Brush(string? value, double opacity)
        {
            if (value is null) return null;
            if (_cache.TryGetValue((value, opacity), out var cached)) return cached;
            IBrush? brush = null;
            if (Parse(value) is Color c)
            {
                // The page's white is the theme's background (a light theme's may be tinted).
                if (Dark) c = Reverse(c);
                else if (c.R == 255 && c.G == 255 && c.B == 255) c = Color.FromArgb(c.A, _background.R, _background.G, _background.B);
                brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B));
            }
            if (_cache.Count < 1000) _cache[(value, opacity)] = brush;
            return brush;
        }

        internal Color Reverse(Color c)
        {
            var (h, s, l) = Hsl(c);
            double bg = Hsl(_background).L, fg = Hsl(_foreground).L;
            return FromHsl(h, s * 0.9, bg + (1 - l) * (fg - bg), c.A);
        }

        private static (double H, double S, double L) Hsl(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double l = (max + min) / 2, d = max - min;
            if (d < 1e-9) return (0, 0, l);
            double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            return (h / 6, s, l);
        }

        private static Color FromHsl(double h, double s, double l, byte alpha)
        {
            static double Hue(double p, double q, double t)
            {
                if (t < 0) t += 1;
                if (t > 1) t -= 1;
                return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
            }
            double r, g, b;
            if (s < 1e-9) r = g = b = l;
            else
            {
                double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
                r = Hue(p, q, h + 1.0 / 3); g = Hue(p, q, h); b = Hue(p, q, h - 1.0 / 3);
            }
            static byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
            return Color.FromArgb(alpha, B(r), B(g), B(b));
        }

        /// <summary>#rgb, #rgba, #rrggbb, #rrggbbaa (CSS order), rgb(…), rgba(…) or a colour's name; null for none.</summary>
        internal static Color? Parse(string value)
        {
            string v = value.Trim();
            if (v.Length == 0 || v is "none" or "transparent") return null;
            if (v[0] == '#')
            {
                string hex = v[1..];
                if (!hex.All(Uri.IsHexDigit)) return null;
                if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(ch => new string(ch, 2)));
                if (hex.Length is not (6 or 8)) return null;
                byte P(int i) => byte.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return Color.FromArgb(hex.Length == 8 ? P(6) : (byte)255, P(0), P(2), P(4));
            }
            var rgb = Regex.Match(v, @"^rgba?\(\s*([\d.]+)(%?)\s*,\s*([\d.]+)(%?)\s*,\s*([\d.]+)(%?)\s*(?:,\s*([\d.]+)\s*)?\)$");
            if (rgb.Success)
            {
                byte C(int g) => (byte)Math.Clamp(Math.Round(Number(rgb.Groups[g].Value) * (rgb.Groups[g + 1].Value == "%" ? 2.55 : 1)), 0, 255);
                byte a = rgb.Groups[7].Success ? (byte)Math.Clamp(Math.Round(Number(rgb.Groups[7].Value) * 255), 0, 255) : (byte)255;
                return Color.FromArgb(a, C(1), C(3), C(5));
            }
            return Regex.IsMatch(v, "^[a-zA-Z]{3,20}$") && Color.TryParse(v, out var named) ? named : null;
        }
    }

    /// <summary>The theme's colours for the classes of a Gantt chart's elements.</summary>
    private sealed class ThemeColors(EditorPalette palette)
    {
        private static Color ColorOf(IBrush brush) => brush is ISolidColorBrush s ? s.Color : Colors.Gray;
        private static IBrush WithAlpha(IBrush brush, byte alpha) { var c = ColorOf(brush); return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); }

        private readonly bool _dark = ColorOf(palette.Background).R + ColorOf(palette.Background).G + ColorOf(palette.Background).B < 3 * 128;
        private IBrush Red => new SolidColorBrush(_dark ? Color.FromRgb(0xE5, 0x53, 0x4B) : Color.FromRgb(0xCF, 0x22, 0x2E));
        private IBrush Purple => new SolidColorBrush(_dark ? Color.FromRgb(0xBC, 0x8C, 0xFF) : Color.FromRgb(0x82, 0x50, 0xDF));

        public IBrush Text(string[] cls) => cls.Contains("axis") ? palette.Dim : cls.Contains("vert-label") ? Purple : palette.Foreground;

        public (IBrush? Fill, IPen? Pen) Of(string[] cls, double width)
        {
            if (cls.Contains("band0")) return (palette.CodeBackground, null);
            if (cls.Contains("band1")) return (null, null);
            if (cls.Contains("excluded")) return (palette.DiffFiller, null);
            if (cls.Contains("grid")) return (null, new Pen(palette.Whitespace, width));
            if (cls.Contains("today")) return (null, new Pen(Red, width));
            if (cls.Contains("vert")) return (null, new Pen(Purple, width, new DashStyle([2.5, 2], 0)));
            if (cls.Contains("task"))
            {
                bool crit = cls.Contains("crit"), done = cls.Contains("done"), active = cls.Contains("active");
                IBrush stroke = crit ? Red : done ? palette.Dim : palette.Accent;
                IBrush fill = done ? WithAlpha(palette.Dim, 0x66)
                    : WithAlpha(crit ? Red : palette.Accent, active ? (byte)0x26 : (byte)0x66);
                return (fill, new Pen(stroke, width));
            }
            return (null, new Pen(palette.Dim, width));
        }
    }
}
