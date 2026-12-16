using System.Globalization;
using System.Net;
using System.Text;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// A <see cref="GanttChart"/> drawn as SVG: sections as bands with their names on the left, a bar per task (a diamond for a
/// milestone), the time axis under the chart (and above it with <c>topAxis</c>), grid lines at its ticks, excluded days
/// shaded, vertical markers (<c>vert</c>) and today's line. The export puts the SVG in the page; the preview draws the
/// same elements itself. Every element has a class saying what it is (<c>band0</c>, <c>task done crit</c>, <c>today</c>…),
/// so the preview can colour it for its theme; the colours written in it are the light page's.
/// </summary>
public static class GanttSvg
{
    public const double Width = 860;
    private const double RowHeight = 24, BarHeight = 20, FontSize = 12, AxisFontSize = 11, TitleFontSize = 16;
    private const int MaxTicks = 1000, MaxShadedDays = 3000;

    private static readonly (GanttTickUnit Unit, int Count, double Seconds)[] AutoIntervals =
    [
        (GanttTickUnit.Second, 1, 1), (GanttTickUnit.Second, 5, 5), (GanttTickUnit.Second, 15, 15), (GanttTickUnit.Second, 30, 30),
        (GanttTickUnit.Minute, 1, 60), (GanttTickUnit.Minute, 5, 300), (GanttTickUnit.Minute, 15, 900), (GanttTickUnit.Minute, 30, 1800),
        (GanttTickUnit.Hour, 1, 3600), (GanttTickUnit.Hour, 3, 10800), (GanttTickUnit.Hour, 6, 21600), (GanttTickUnit.Hour, 12, 43200),
        (GanttTickUnit.Day, 1, 86400), (GanttTickUnit.Day, 2, 172800), (GanttTickUnit.Week, 1, 604800), (GanttTickUnit.Week, 2, 1209600),
        (GanttTickUnit.Month, 1, 2629800), (GanttTickUnit.Month, 3, 7889400), (GanttTickUnit.Month, 6, 15778800),
        (GanttTickUnit.Month, 12, 31557600), (GanttTickUnit.Month, 60, 157788000), (GanttTickUnit.Month, 120, 315576000),
        (GanttTickUnit.Month, 600, 1577880000), (GanttTickUnit.Month, 1200, 3155760000),
    ];

    /// <summary>The SVG of <paramref name="chart"/>; null when it has no task to draw. <paramref name="today"/>: where today's
    /// line goes (none when null or outside the chart).</summary>
    public static string? Render(GanttChart chart, DateTime? today)
    {
        var tasks = chart.Tasks;
        if (tasks.Count == 0) return null;
        DateTime min = tasks.Min(t => t.Start), max = tasks.Max(t => t.End > t.Start ? t.End : t.Start);
        if (max <= min)
        {
            min = min.AddHours(-12);
            max = max.AddHours(12);
        }
        double span = (max - min).TotalMilliseconds;

        var sb = new StringBuilder();
        bool hasVert = tasks.Any(t => (t.Tags & GanttTags.Vert) != 0);
        double y = 8;
        double titleY = 0;
        if (!string.IsNullOrWhiteSpace(chart.Title)) { titleY = y + TitleFontSize; y += TitleFontSize + 14; }
        double topAxisY = 0;
        if (chart.TopAxis) { topAxisY = y + AxisFontSize; y += AxisFontSize + 10; }
        double vertLabelY = 0;
        if (hasVert) { vertLabelY = y + FontSize; y += FontSize + 6; }
        double rowsTop = y;
        double rowsBottom = rowsTop + Math.Max(1, chart.RowCount) * RowHeight;
        double axisY = rowsBottom + AxisFontSize + 8;
        double height = axisY + 10;

        // The names of the sections take the left column, as wide as the longest (within limits).
        bool named = chart.Sections.Any(s => s.Length > 0);
        double left = named ? Math.Clamp(chart.Sections.Max(s => TextWidth(s, FontSize, bold: true)) + 24, 60, 240) : 12;
        double right = Width - 24;
        double X(DateTime t) => left + (t - min).TotalMilliseconds / span * (right - left);

        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"eel-diagram gantt\" role=\"img\" viewBox=\"0 0 ")
          .Append(F(Width)).Append(' ').Append(F(height)).Append("\" width=\"").Append(F(Width)).Append("\" height=\"").Append(F(height))
          .Append("\" font-family=\"Segoe UI, Helvetica Neue, Arial, sans-serif\" font-size=\"").Append(F(FontSize)).Append('"');
        string? label = chart.AccessibleTitle ?? chart.Title;
        if (!string.IsNullOrWhiteSpace(label)) sb.Append(" aria-label=\"").Append(Attr(label)).Append('"');
        sb.Append(">\n");
        if (!string.IsNullOrWhiteSpace(chart.AccessibleTitle)) sb.Append("<title>").Append(Text(chart.AccessibleTitle)).Append("</title>\n");
        if (!string.IsNullOrWhiteSpace(chart.AccessibleDescription)) sb.Append("<desc>").Append(Text(chart.AccessibleDescription)).Append("</desc>\n");

        // Section bands and names.
        for (int s = 0; s < chart.Sections.Count; s++)
        {
            var rows = tasks.Where(t => t.Section == s && (t.Tags & GanttTags.Vert) == 0).Select(t => t.Row).ToList();
            if (rows.Count == 0) continue;
            double top = rowsTop + rows.Min() * RowHeight, bottom = rowsTop + (rows.Max() + 1) * RowHeight;
            string band = s % 2 == 0 ? "band0" : "band1";
            sb.Append("<rect class=\"").Append(band).Append("\" x=\"0\" y=\"").Append(F(top)).Append("\" width=\"").Append(F(Width))
              .Append("\" height=\"").Append(F(bottom - top)).Append("\" fill=\"").Append(s % 2 == 0 ? "#f3f5f8" : "#ffffff").Append("\"/>\n");
            if (chart.Sections[s].Length > 0)
                AppendText(sb, "section", 8, (top + bottom) / 2 + FontSize * 0.35, Fit(chart.Sections[s], left - 14, FontSize, bold: true),
                    "start", "#1f2328", FontSize, bold: true);
        }

        // Excluded days, shaded where they are wide enough to be seen.
        if (chart.HasExclusions && (max - min).TotalDays <= MaxShadedDays && (right - left) / (max - min).TotalDays >= 1.5)
        {
            for (var day = min.Date; day < max; day = day.AddDays(1))
            {
                if (!chart.IsExcluded(day)) continue;
                var end = day.AddDays(1);
                while (end < max && chart.IsExcluded(end)) end = end.AddDays(1);
                double x0 = X(day < min ? min : day), x1 = X(end > max ? max : end);
                sb.Append("<rect class=\"excluded\" x=\"").Append(F(x0)).Append("\" y=\"").Append(F(rowsTop)).Append("\" width=\"").Append(F(x1 - x0))
                  .Append("\" height=\"").Append(F(rowsBottom - rowsTop)).Append("\" fill=\"#e6e9ed\" fill-opacity=\"0.7\"/>\n");
                day = end.AddDays(-1);
            }
        }

        // The axis: grid lines and dates.
        var ticks = Ticks(chart, min, max, right - left);
        double lastLabelEnd = double.NegativeInfinity, lastTopLabelEnd = double.NegativeInfinity;
        foreach (var tick in ticks)
        {
            double x = X(tick);
            sb.Append("<line class=\"grid\" x1=\"").Append(F(x)).Append("\" y1=\"").Append(F(rowsTop)).Append("\" x2=\"").Append(F(x))
              .Append("\" y2=\"").Append(F(rowsBottom)).Append("\" stroke=\"#d0d7de\" stroke-width=\"1\"/>\n");
            string text = StrfTime.Format(tick, chart.AxisFormat);
            double w = TextWidth(text, AxisFontSize);
            // Dates that would run into the one before are left out (the grid line stays).
            if (x - w / 2 > lastLabelEnd + 4 && x + w / 2 <= Width)
            {
                AppendText(sb, "axis", x, axisY, text, "middle", "#57606a", AxisFontSize);
                lastLabelEnd = x + w / 2;
            }
            if (chart.TopAxis && x - w / 2 > lastTopLabelEnd + 4 && x + w / 2 <= Width)
            {
                AppendText(sb, "axis", x, topAxisY, text, "middle", "#57606a", AxisFontSize);
                lastTopLabelEnd = x + w / 2;
            }
        }
        sb.Append("<line class=\"grid\" x1=\"").Append(F(left)).Append("\" y1=\"").Append(F(rowsBottom)).Append("\" x2=\"").Append(F(right))
          .Append("\" y2=\"").Append(F(rowsBottom)).Append("\" stroke=\"#d0d7de\" stroke-width=\"1\"/>\n");

        // Tasks.
        foreach (var task in tasks)
        {
            if ((task.Tags & GanttTags.Vert) != 0) continue;
            double top = rowsTop + task.Row * RowHeight + (RowHeight - BarHeight) / 2;
            double xs = X(task.Start), xe = X(task.End);
            string cls = "task" + ((task.Tags & GanttTags.Active) != 0 ? " active" : "") + ((task.Tags & GanttTags.Done) != 0 ? " done" : "")
                + ((task.Tags & GanttTags.Crit) != 0 ? " crit" : "") + ((task.Tags & GanttTags.Milestone) != 0 ? " milestone" : "");
            var (fill, stroke) = Colors(task.Tags);
            string tip = task.Name + ": " + Describe(task, chart);
            double labelLeft, labelRight;
            if ((task.Tags & GanttTags.Milestone) != 0)
            {
                double cx = (xs + xe) / 2, cy = top + BarHeight / 2, r = BarHeight / 2;
                sb.Append("<polygon class=\"").Append(cls).Append("\" points=\"").Append(F(cx)).Append(',').Append(F(cy - r)).Append(' ')
                  .Append(F(cx + r)).Append(',').Append(F(cy)).Append(' ').Append(F(cx)).Append(',').Append(F(cy + r)).Append(' ')
                  .Append(F(cx - r)).Append(',').Append(F(cy)).Append("\" fill=\"").Append(fill).Append("\" stroke=\"").Append(stroke)
                  .Append("\" stroke-width=\"1.5\"><title>").Append(Text(tip)).Append("</title></polygon>\n");
                labelLeft = cx - r;
                labelRight = cx + r;
            }
            else
            {
                double w = Math.Max(1, xe - xs);
                sb.Append("<rect class=\"").Append(cls).Append("\" x=\"").Append(F(xs)).Append("\" y=\"").Append(F(top)).Append("\" width=\"").Append(F(w))
                  .Append("\" height=\"").Append(F(BarHeight)).Append("\" rx=\"3\" fill=\"").Append(fill).Append("\" stroke=\"").Append(stroke)
                  .Append("\" stroke-width=\"1.5\"><title>").Append(Text(tip)).Append("</title></rect>\n");
                double textWidth = TextWidth(task.Name, FontSize);
                if (textWidth + 10 <= w)
                {
                    AppendText(sb, "label", xs + w / 2, top + BarHeight / 2 + FontSize * 0.35, task.Name, "middle", "#1f2328", FontSize);
                    continue;
                }
                labelLeft = xs;
                labelRight = xs + w;
            }
            // A name that does not fit in its bar goes beside it: right of it, or left of it near the right edge.
            double nameWidth = TextWidth(task.Name, FontSize);
            double baseline = top + BarHeight / 2 + FontSize * 0.35;
            if (labelRight + 6 + nameWidth <= Width - 2 || labelLeft - 6 - nameWidth < 0)
                AppendText(sb, "label outside", labelRight + 6, baseline, task.Name, "start", "#1f2328", FontSize);
            else
                AppendText(sb, "label outside", labelLeft - 6, baseline, task.Name, "end", "#1f2328", FontSize);
        }

        // Vertical markers, and today.
        foreach (var task in tasks.Where(t => (t.Tags & GanttTags.Vert) != 0))
        {
            double x = X(task.Start);
            sb.Append("<line class=\"vert\" x1=\"").Append(F(x)).Append("\" y1=\"").Append(F(vertLabelY + 4)).Append("\" x2=\"").Append(F(x))
              .Append("\" y2=\"").Append(F(rowsBottom)).Append("\" stroke=\"#8250df\" stroke-width=\"1.5\" stroke-dasharray=\"4 3\"/>\n");
            double w = TextWidth(task.Name, FontSize);
            AppendText(sb, "vert-label", Math.Clamp(x, w / 2 + 2, Width - w / 2 - 2), vertLabelY, task.Name, "middle", "#8250df", FontSize);
        }
        if (chart.TodayMarker && today is DateTime now && now >= min && now <= max)
        {
            double x = X(now);
            sb.Append("<line class=\"today\" x1=\"").Append(F(x)).Append("\" y1=\"").Append(F(rowsTop)).Append("\" x2=\"").Append(F(x))
              .Append("\" y2=\"").Append(F(rowsBottom)).Append("\" stroke=\"#cf222e\" stroke-width=\"2\"/>\n");
        }
        if (titleY > 0) AppendText(sb, "title", Width / 2, titleY, chart.Title!, "middle", "#1f2328", TitleFontSize, bold: true);
        sb.Append("</svg>");
        return sb.ToString();
    }

    private static (string Fill, string Stroke) Colors(GanttTags tags)
    {
        bool crit = (tags & GanttTags.Crit) != 0;
        string stroke = crit ? "#cf222e" : (tags & GanttTags.Done) != 0 ? "#8c959f" : "#3b7ddd";
        string fill = (tags & GanttTags.Done) != 0 ? "#d0d7de"
            : (tags & GanttTags.Active) != 0 ? (crit ? "#fde2e1" : "#dbe9fc")
            : crit ? "#f6b8b5" : "#9ec5f8";
        return (fill, stroke);
    }

    /// <summary>The task's dates for its tooltip, in the chart's dateFormat.</summary>
    private static string Describe(GanttTask task, GanttChart chart)
    {
        string format = chart.AxisFormat.Contains("%H", StringComparison.Ordinal) || task.Start.TimeOfDay != TimeSpan.Zero || task.End.TimeOfDay != TimeSpan.Zero
            ? "%Y-%m-%d %H:%M" : "%Y-%m-%d";
        if ((task.Tags & GanttTags.Milestone) != 0) return StrfTime.Format(task.Start, format);
        // A whole-day end is shown as the last day of the task, as people write it.
        var last = format == "%Y-%m-%d" && task.End > task.Start ? task.End.AddDays(-1) : task.End;
        return StrfTime.Format(task.Start, format) + " – " + StrfTime.Format(last, format);
    }

    /// <summary>The ticks of the axis: the chart's tickInterval, or the finest of a few steps whose dates do not run into
    /// each other.</summary>
    internal static List<DateTime> Ticks(GanttChart chart, DateTime min, DateTime max, double pixels)
    {
        if (chart.TickInterval is var (count, unit) && Ticks(min, max, unit, count, chart.WeekStart) is { } fixedTicks) return fixedTicks;
        double labelWidth = TextWidth(StrfTime.Format(min, chart.AxisFormat), AxisFontSize) + 16;
        int most = Math.Clamp((int)(pixels / labelWidth), 2, 10);
        double seconds = (max - min).TotalSeconds;
        foreach (var (u, n, s) in AutoIntervals)
            if (seconds / s <= most && Ticks(min, max, u, n, chart.WeekStart) is { } ticks) return ticks;
        return [min, max];
    }

    private static List<DateTime>? Ticks(DateTime min, DateTime max, GanttTickUnit unit, int count, DayOfWeek weekStart)
    {
        DateTime t = unit switch
        {
            GanttTickUnit.Millisecond => min,
            GanttTickUnit.Second => new DateTime(min.Year, min.Month, min.Day, min.Hour, min.Minute, min.Second),
            GanttTickUnit.Minute => new DateTime(min.Year, min.Month, min.Day, min.Hour, min.Minute, 0),
            GanttTickUnit.Hour => new DateTime(min.Year, min.Month, min.Day, min.Hour, 0, 0),
            GanttTickUnit.Day => min.Date,
            GanttTickUnit.Week => min.Date.AddDays(-(((int)min.DayOfWeek - (int)weekStart + 7) % 7)),
            _ => new DateTime(min.Year, min.Month, 1),
        };
        if (unit == GanttTickUnit.Month && count % 12 == 0)
        {
            // Steps of years start at a round year (2020, 2025…), not at the first task's.
            int years = count / 12;
            t = new DateTime(Math.Max(1, t.Year - t.Year % years), 1, 1);
        }
        var ticks = new List<DateTime>();
        try
        {
            for (int guard = 0; t <= max; guard++)
            {
                if (guard > MaxTicks * 4) return null;
                if (t >= min) ticks.Add(t);
                if (ticks.Count > MaxTicks) return null;
                t = unit switch
                {
                    GanttTickUnit.Millisecond => t.AddMilliseconds(count),
                    GanttTickUnit.Second => t.AddSeconds(count),
                    GanttTickUnit.Minute => t.AddMinutes(count),
                    GanttTickUnit.Hour => t.AddHours(count),
                    GanttTickUnit.Day => t.AddDays(count),
                    GanttTickUnit.Week => t.AddDays(7.0 * count),
                    _ => t.AddMonths(count),
                };
            }
        }
        catch (ArgumentOutOfRangeException) { }
        return ticks;
    }

    // ------------------------------------------------------------------ text

    /// <summary>The width of a text in a proportional sans-serif font, estimated (the page's browser lays it out).</summary>
    internal static double TextWidth(string text, double size, bool bold = false)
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

    /// <summary>The text, cut with "…" to fit <paramref name="width"/>.</summary>
    private static string Fit(string text, double width, double size, bool bold = false)
    {
        if (TextWidth(text, size, bold) <= width) return text;
        var runes = text.EnumerateRunes().ToList();
        while (runes.Count > 1 && TextWidth(string.Concat(runes.Select(r => r.ToString())) + "…", size, bold) > width) runes.RemoveAt(runes.Count - 1);
        return string.Concat(runes.Select(r => r.ToString())).TrimEnd() + "…";
    }

    private static void AppendText(StringBuilder sb, string cls, double x, double y, string text, string anchor, string fill, double size, bool bold = false)
    {
        sb.Append("<text class=\"").Append(cls).Append("\" x=\"").Append(F(x)).Append("\" y=\"").Append(F(y)).Append("\" text-anchor=\"").Append(anchor)
          .Append("\" fill=\"").Append(fill).Append('"');
        if (size != FontSize) sb.Append(" font-size=\"").Append(F(size)).Append('"');
        if (bold) sb.Append(" font-weight=\"bold\"");
        sb.Append('>').Append(Text(text)).Append("</text>\n");
    }

    private static string F(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
    private static string Text(string s) => WebUtility.HtmlEncode(s);
    private static string Attr(string s) => WebUtility.HtmlEncode(s);
}
