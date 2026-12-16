using System.Globalization;
using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>What a task is: the tags written before its dates.</summary>
[Flags]
public enum GanttTags { None = 0, Active = 1, Done = 2, Crit = 4, Milestone = 8, Vert = 16 }

/// <summary>A task as scheduled: <see cref="End"/> is where its bar ends, <see cref="Next"/> where tasks "after" it start
/// (later than the bar's end when excluded days follow it).</summary>
public sealed record GanttTask(string Name, int Section, string Id, DateTime Start, DateTime End, DateTime Next, GanttTags Tags, int Line)
{
    /// <summary>The row of the chart (one per task, or shared by tasks that do not overlap with "displayMode compact").</summary>
    public int Row { get; internal set; }
}

public enum GanttTickUnit { Millisecond, Second, Minute, Hour, Day, Week, Month }

/// <summary>
/// A Mermaid Gantt chart (<c>gantt</c>), parsed and scheduled: title, sections, tasks with their dates, and what to draw
/// around them. The syntax is Mermaid's (https://mermaid.js.org/syntax/gantt.html): <c>dateFormat</c> (day.js tokens),
/// <c>axisFormat</c> (strftime), <c>tickInterval</c>, <c>excludes</c>/<c>includes</c>, <c>weekend</c>, <c>weekday</c>,
/// <c>todayMarker off</c>, <c>inclusiveEndDates</c>, <c>topAxis</c>, <c>displayMode compact</c>, <c>accTitle</c>/<c>accDescr</c>,
/// and tasks <c>Name : tags, id, start, end</c> where start is a date or <c>after id…</c> and end a date, a duration
/// (<c>3d</c>, <c>12h</c>, <c>1w</c>…) or <c>until id…</c>. What cannot be read is reported in <see cref="Problems"/> and
/// left out; the rest is still drawn. <c>click</c> lines are ignored: nothing in a document runs.
/// </summary>
public sealed partial class GanttChart
{
    /// <summary>More tasks than this (no plan has them) are left out: each is a bar to lay out and draw.</summary>
    public const int MaxTasks = 2000;

    /// <summary>Excluded days are walked one by one; a task longer than this (about 270 years) ignores them.</summary>
    private const int MaxExcludeWalk = 100_000;

    public string? Title { get; private set; }

    /// <summary>The title of the diagram's front matter (<c>title:</c> between <c>---</c> lines).</summary>
    internal void SetTitle(string title) => Title = title;
    public string? AccessibleTitle { get; private set; }
    public string? AccessibleDescription { get; private set; }
    public string DateFormat { get; private set; } = "YYYY-MM-DD";
    public string AxisFormat { get; private set; } = "%Y-%m-%d";
    public (int Count, GanttTickUnit Unit)? TickInterval { get; private set; }
    public bool TodayMarker { get; private set; } = true;
    public bool TopAxis { get; private set; }
    public bool Compact { get; private set; }
    public DayOfWeek WeekStart { get; private set; } = DayOfWeek.Sunday;
    public List<string> Sections { get; } = [];
    public List<GanttTask> Tasks { get; } = [];
    public List<DiagramProblem> Problems { get; } = [];

    private readonly HashSet<DateTime> _excludedDates = [];
    private readonly HashSet<DateTime> _includedDates = [];
    private readonly HashSet<DayOfWeek> _excludedDays = [];
    private bool _excludeWeekends;
    private DayOfWeek[] _weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];
    private bool _inclusiveEndDates;

    public bool HasExclusions => _excludeWeekends || _excludedDays.Count > 0 || _excludedDates.Count > 0;

    /// <summary>Whether a day is left out of the tasks' durations (and shaded in the chart).</summary>
    public bool IsExcluded(DateTime day)
    {
        day = day.Date;
        if (_includedDates.Contains(day)) return false;
        return _excludedDates.Contains(day) || _excludedDays.Contains(day.DayOfWeek) || (_excludeWeekends && _weekend.Contains(day.DayOfWeek));
    }

    private sealed record RawTask(string Name, int Section, string Data, int Line);

    /// <summary>Parses the text of a <c>gantt</c> diagram (the lines of the fence, the "gantt" line among them).
    /// <paramref name="firstLine"/>: the document line of the first line, for <see cref="Problems"/>.</summary>
    public static GanttChart Parse(IReadOnlyList<string> lines, int firstLine = 1)
    {
        var chart = new GanttChart();
        var raw = new List<RawTask>();
        bool header = false;
        for (int i = 0; i < lines.Count; i++)
        {
            int lineNumber = firstLine + i;
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal)) continue;
            if (!header)
            {
                header = true;
                if (line.Equals("gantt", StringComparison.OrdinalIgnoreCase)) continue;
            }
            if (line.EndsWith(';')) line = line[..^1].TrimEnd();
            var (keyword, rest) = SplitKeyword(line);
            switch (keyword)
            {
                case "title": chart.Title = rest; continue;
                case "dateformat": chart.DateFormat = rest.Length > 0 ? rest : chart.DateFormat; continue;
                case "axisformat": chart.AxisFormat = rest.Length > 0 ? rest : chart.AxisFormat; continue;
                case "tickinterval":
                    if (TickIntervalRegex().Match(rest) is { Success: true } tick && int.TryParse(tick.Groups[1].Value, out int count) && count <= 100_000)
                        chart.TickInterval = (count, Enum.Parse<GanttTickUnit>(tick.Groups[2].Value, ignoreCase: true));
                    else chart.Problems.Add(new(lineNumber, DiagramProblemKind.BadValue, rest));
                    continue;
                case "excludes": chart.Exclusions(rest, lineNumber, include: false); continue;
                case "includes": chart.Exclusions(rest, lineNumber, include: true); continue;
                case "todaymarker": chart.TodayMarker = !rest.Equals("off", StringComparison.OrdinalIgnoreCase); continue;
                case "inclusiveenddates": chart._inclusiveEndDates = true; continue;
                case "topaxis": chart.TopAxis = true; continue;
                case "displaymode": chart.Compact = rest.Equals("compact", StringComparison.OrdinalIgnoreCase); continue;
                case "weekday":
                    if (Day(rest) is DayOfWeek start) chart.WeekStart = start;
                    else chart.Problems.Add(new(lineNumber, DiagramProblemKind.BadValue, rest));
                    continue;
                case "weekend":
                    if (rest.Equals("friday", StringComparison.OrdinalIgnoreCase)) chart._weekend = [DayOfWeek.Friday, DayOfWeek.Saturday];
                    else if (rest.Equals("saturday", StringComparison.OrdinalIgnoreCase)) chart._weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];
                    else chart.Problems.Add(new(lineNumber, DiagramProblemKind.BadValue, rest));
                    continue;
                case "section":
                    chart.Sections.Add(rest);
                    continue;
                case "click": continue; // links and callbacks: nothing in a document runs
            }
            if (line.StartsWith("accTitle", StringComparison.OrdinalIgnoreCase) && line[8..].TrimStart().StartsWith(':'))
            {
                chart.AccessibleTitle = line[(line.IndexOf(':') + 1)..].Trim();
                continue;
            }
            if (line.StartsWith("accDescr", StringComparison.OrdinalIgnoreCase))
            {
                string after = line[8..].TrimStart();
                if (after.StartsWith(':')) { chart.AccessibleDescription = after[1..].Trim(); continue; }
                if (after.StartsWith('{'))
                {
                    // accDescr { … } over several lines.
                    var text = new List<string>();
                    string inner = after[1..];
                    while (true)
                    {
                        int close = inner.IndexOf('}');
                        if (close >= 0) { text.Add(inner[..close].Trim()); break; }
                        text.Add(inner.Trim());
                        if (++i >= lines.Count) break;
                        inner = lines[i];
                    }
                    chart.AccessibleDescription = string.Join("\n", text.Where(t => t.Length > 0));
                    continue;
                }
            }
            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                if (raw.Count >= MaxTasks) { chart.Problems.Add(new(lineNumber, DiagramProblemKind.TooManyTasks, MaxTasks.ToString(CultureInfo.InvariantCulture))); break; }
                if (chart.Sections.Count == 0) chart.Sections.Add("");
                raw.Add(new(line[..colon].Trim(), chart.Sections.Count - 1, line[(colon + 1)..], lineNumber));
                continue;
            }
            chart.Problems.Add(new(lineNumber, DiagramProblemKind.UnknownStatement, line));
        }
        chart.Schedule(raw);
        chart.ArrangeRows();
        return chart;
    }

    private static (string Keyword, string Value) SplitKeyword(string line)
    {
        int space = 0;
        while (space < line.Length && !char.IsWhiteSpace(line[space]) && line[space] != ':') space++;
        string keyword = line[..space].ToLowerInvariant();
        string rest = line[space..].Trim();
        // "Title : 3d" is a task named Title, not the chart's title.
        if (rest.StartsWith(':')) return ("", line);
        return (keyword, rest);
    }

    /// <summary>A day's English name. Only letters: Enum.TryParse also reads numbers and joins "monday,tuesday" into another day.</summary>
    private static DayOfWeek? Day(string name) =>
        name.Trim() is { Length: > 0 } n && n.All(char.IsAsciiLetter) && Enum.TryParse<DayOfWeek>(n, ignoreCase: true, out var day) ? day : null;

    private void Exclusions(string list, int lineNumber, bool include)
    {
        foreach (var part in list.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!include && part.Equals("weekends", StringComparison.OrdinalIgnoreCase)) { _excludeWeekends = true; continue; }
            if (!include && Day(part) is DayOfWeek day) { _excludedDays.Add(day); continue; }
            if (ParseDate(part) is DateTime date) (include ? _includedDates : _excludedDates).Add(date.Date);
            else Problems.Add(new(lineNumber, DiagramProblemKind.BadDate, part));
        }
    }

    // ------------------------------------------------------------------ scheduling

    private sealed class Pending(RawTask raw)
    {
        public RawTask Raw { get; } = raw;
        public GanttTags Tags;
        public string? Id;
        public string? StartText;
        public string EndText = "";
        public GanttTask? Done;
    }

    private void Schedule(List<RawTask> raw)
    {
        var pending = new List<Pending>();
        foreach (var task in raw)
        {
            var items = task.Data.Split(',').Select(s => s.Trim()).ToList();
            var p = new Pending(task);
            while (items.Count > 0 && Tag(items[0]) is GanttTags tag) { p.Tags |= tag; items.RemoveAt(0); }
            switch (items.Count)
            {
                case 1: p.EndText = items[0]; break;
                case 2: p.StartText = items[0]; p.EndText = items[1]; break;
                case 3: p.Id = items[0]; p.StartText = items[1]; p.EndText = items[2]; break;
                default:
                    Problems.Add(new(task.Line, items.Count == 0 ? DiagramProblemKind.NoDates : DiagramProblemKind.TooManyValues, task.Data.Trim()));
                    continue;
            }
            if (p.Id is { Length: 0 }) p.Id = null;
            pending.Add(p);
        }
        var byId = new Dictionary<string, Pending>(StringComparer.Ordinal);
        foreach (var p in pending)
            if (p.Id is not null) byId.TryAdd(p.Id, p);

        // Tasks can refer to tasks written after them: passes until nothing more can be scheduled.
        var failed = new HashSet<Pending>();
        bool progress = true;
        while (progress)
        {
            progress = false;
            for (int k = 0; k < pending.Count; k++)
            {
                var p = pending[k];
                if (p.Done is not null || failed.Contains(p)) continue;
                // A task that follows one that could not be scheduled cannot be either (that one is reported).
                if (p.StartText is null && k > 0 && failed.Contains(pending[k - 1])) { failed.Add(p); progress = true; continue; }
                var result = TrySchedule(p, k == 0 ? null : pending[k - 1], byId, out bool waiting);
                if (waiting) continue;
                progress = true;
                if (result is null) failed.Add(p);
                else p.Done = result;
            }
        }
        foreach (var p in pending)
        {
            if (p.Done is not null) Tasks.Add(p.Done);
            else if (!failed.Contains(p)) Problems.Add(new(p.Raw.Line, DiagramProblemKind.Circular, p.Raw.Name));
        }
        int counter = 0;
        for (int k = 0; k < Tasks.Count; k++)
            if (Tasks[k].Id.Length == 0) Tasks[k] = Tasks[k] with { Id = "task" + ++counter };
        Problems.Sort((a, b) => a.Line.CompareTo(b.Line));
    }

    private static GanttTags? Tag(string item) => item.ToLowerInvariant() switch
    {
        "active" => GanttTags.Active, "done" => GanttTags.Done, "crit" => GanttTags.Crit,
        "milestone" => GanttTags.Milestone, "vert" => GanttTags.Vert, _ => null,
    };

    /// <summary>Schedules one task; <paramref name="waiting"/> when a task it depends on is not scheduled yet.
    /// Null (and a problem) when it cannot be.</summary>
    private GanttTask? TrySchedule(Pending p, Pending? previous, Dictionary<string, Pending> byId, out bool waiting)
    {
        waiting = false;
        int line = p.Raw.Line;
        DateTime start;
        if (p.StartText is null)
        {
            // Only the end: the task starts where the one written before it ends.
            if (previous is null) { Problems.Add(new(line, DiagramProblemKind.NoStart, p.Raw.Name)); return null; }
            if (previous.Done is null) { waiting = true; return null; }
            start = previous.Done.Next;
        }
        else if (AfterRegex().Match(p.StartText) is { Success: true } after)
        {
            DateTime? latest = null;
            foreach (var id in after.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!byId.TryGetValue(id, out var other)) { Problems.Add(new(line, DiagramProblemKind.UnknownTask, id)); continue; }
                if (other.Done is null) { waiting = true; return null; }
                if (latest is null || other.Done.Next > latest) latest = other.Done.Next;
            }
            if (latest is null) return null;
            start = latest.Value;
        }
        else if (ParseDate(p.StartText) is DateTime date) start = date;
        else { Problems.Add(new(line, DiagramProblemKind.BadDate, p.StartText)); return null; }

        DateTime end;
        bool fixedEnd = true;
        if (UntilRegex().Match(p.EndText) is { Success: true } until)
        {
            DateTime? earliest = null;
            foreach (var id in until.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!byId.TryGetValue(id, out var other)) { Problems.Add(new(line, DiagramProblemKind.UnknownTask, id)); continue; }
                if (other.Done is null) { waiting = true; return null; }
                if (earliest is null || other.Done.Start < earliest) earliest = other.Done.Start;
            }
            if (earliest is null) return null;
            end = earliest.Value;
        }
        else if (ParseDate(p.EndText, strictOnly: true) is DateTime endDate)
        {
            end = _inclusiveEndDates ? endDate.AddDays(1) : endDate;
        }
        else if (Add(start, p.EndText) is DateTime later)
        {
            end = later;
            fixedEnd = false;
        }
        else
        {
            Problems.Add(new(line, ParseDate(p.EndText) is null ? DiagramProblemKind.BadDuration : DiagramProblemKind.BadDate, p.EndText));
            return null;
        }
        if (end < start) { Problems.Add(new(line, DiagramProblemKind.EndBeforeStart, p.Raw.Name)); end = start; }

        DateTime next = end, barEnd = end;
        if (!fixedEnd && HasExclusions && (end - start).TotalDays < MaxExcludeWalk)
            (barEnd, next) = SkipExcluded(start, end);
        return new GanttTask(p.Raw.Name, p.Raw.Section, p.Id ?? "", start, barEnd, next, p.Tags, line);
    }

    /// <summary>
    /// A task of a duration does not count excluded days: its end moves one day later for each excluded day it covers.
    /// The bar ends after its last working day, and the next task starts after the excluded days that follow (a task of
    /// Friday ends on Friday evening; one "after" it starts on Monday). As Mermaid does.
    /// </summary>
    private (DateTime BarEnd, DateTime Next) SkipExcluded(DateTime start, DateTime end)
    {
        var day = start.Date;
        int walked = 0;
        while (day <= end && walked++ < MaxExcludeWalk)
        {
            if (IsExcluded(day))
            {
                try { end = end.AddDays(1); } catch (ArgumentOutOfRangeException) { break; }
            }
            day = day.AddDays(1);
        }
        var barEnd = end;
        // Excluded days just before the end are not part of the bar.
        while (barEnd.TimeOfDay == TimeSpan.Zero && barEnd.AddDays(-1) >= start && IsExcluded(barEnd.AddDays(-1))) barEnd = barEnd.AddDays(-1);
        return (barEnd, end);
    }

    /// <summary>A duration added to a date: <c>3d</c>, <c>1.5h</c>, <c>2w</c>, <c>1M</c> (month), <c>1y</c>, <c>30m</c> (minutes),
    /// <c>10s</c>, <c>500ms</c>. Null if the text is not a duration or the result is out of range.</summary>
    public static DateTime? Add(DateTime start, string duration)
    {
        var m = DurationRegex().Match(duration.Trim());
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return null;
        try
        {
            return m.Groups[2].Value switch
            {
                "ms" => start.AddMilliseconds(value),
                "s" => start.AddSeconds(value),
                "m" => start.AddMinutes(value),
                "h" => start.AddHours(value),
                "d" => start.AddDays(value),
                "w" => start.AddDays(value * 7),
                "M" => start.AddMonths(checked((int)Math.Round(value))),
                _ => start.AddYears(checked((int)Math.Round(value))),
            };
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException) { return null; }
    }

    /// <summary>A date in the chart's <see cref="DateFormat"/>; else (unless <paramref name="strictOnly"/>) an ISO date, as
    /// Mermaid falls back to the browser's reading of it.</summary>
    public DateTime? ParseDate(string text, bool strictOnly = false)
    {
        text = text.Trim();
        if (DayJs.Parse(text, DateFormat) is DateTime date) return date;
        if (strictOnly) return null;
        string[] iso = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"];
        return DateTime.TryParseExact(text, iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>One row per task; with "displayMode compact" a task takes the first row of its section free at its start.</summary>
    private void ArrangeRows()
    {
        int row = 0;
        for (int s = 0; s < Sections.Count; s++)
        {
            var tasks = Tasks.Where(t => t.Section == s && (t.Tags & GanttTags.Vert) == 0).ToList();
            if (!Compact)
            {
                foreach (var t in tasks) t.Row = row++;
                continue;
            }
            var rowEnds = new List<DateTime>();
            foreach (var t in tasks)
            {
                int free = rowEnds.FindIndex(e => e <= t.Start);
                if (free < 0) { rowEnds.Add(t.End); free = rowEnds.Count - 1; }
                else rowEnds[free] = t.End > t.Start ? t.End : t.Start.AddTicks(1);
                t.Row = row + free;
            }
            row += rowEnds.Count;
        }
        RowCount = row;
    }

    public int RowCount { get; private set; }

    [GeneratedRegex(@"^([1-9][0-9]*)(millisecond|second|minute|hour|day|week|month)$", RegexOptions.IgnoreCase)]
    private static partial Regex TickIntervalRegex();

    [GeneratedRegex(@"^after\s+([\w\- ]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex AfterRegex();

    [GeneratedRegex(@"^until\s+([\w\- ]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex UntilRegex();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)(ms|[smhdwMy])$")]
    private static partial Regex DurationRegex();
}
