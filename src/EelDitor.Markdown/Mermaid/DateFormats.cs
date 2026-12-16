using System.Globalization;
using System.Text;

namespace EelDitor.Markdown.Mermaid;

/// <summary>Dates written in day.js format tokens, as Mermaid's <c>dateFormat</c>: <c>YYYY</c>, <c>YY</c>, <c>M</c>, <c>MM</c>,
/// <c>MMM</c>, <c>MMMM</c>, <c>D</c>, <c>DD</c>, <c>H</c>, <c>HH</c>, <c>h</c>, <c>hh</c>, <c>A</c>/<c>a</c>, <c>m</c>, <c>mm</c>,
/// <c>s</c>, <c>ss</c>, <c>SSS</c>, <c>X</c> (Unix seconds), <c>x</c> (Unix milliseconds), <c>[literal]</c>. Strict: the whole text
/// must match.</summary>
public static class DayJs
{
    private static readonly string[] Tokens = ["YYYY", "YY", "MMMM", "MMM", "MM", "M", "DD", "D", "HH", "H", "hh", "h", "mm", "m", "ss", "s", "SSS", "A", "a", "X", "x"];
    private static readonly string[] MonthNames = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[..12];
    private static readonly string[] MonthAbbreviations = CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedMonthNames[..12];

    public static DateTime? Parse(string text, string format)
    {
        int year = 1970, month = 1, day = 1, hour = 0, minute = 0, second = 0, millisecond = 0;
        bool? pm = null;
        int t = 0, f = 0;
        while (f < format.Length)
        {
            if (format[f] == '[')
            {
                int close = format.IndexOf(']', f);
                string literal = close < 0 ? format[(f + 1)..] : format[(f + 1)..close];
                if (string.CompareOrdinal(text, t, literal, 0, literal.Length) != 0 || t + literal.Length > text.Length) return null;
                t += literal.Length;
                f = close < 0 ? format.Length : close + 1;
                continue;
            }
            string? token = Tokens.FirstOrDefault(k => string.CompareOrdinal(format, f, k, 0, k.Length) == 0);
            if (token is null)
            {
                if (t >= text.Length || text[t] != format[f]) return null;
                t++; f++;
                continue;
            }
            f += token.Length;
            switch (token)
            {
                case "MMMM" or "MMM":
                {
                    var names = token == "MMMM" ? MonthNames : MonthAbbreviations;
                    int found = Array.FindIndex(names, n => string.Compare(text, t, n, 0, n.Length, StringComparison.OrdinalIgnoreCase) == 0);
                    if (found < 0) return null;
                    month = found + 1;
                    t += names[found].Length;
                    continue;
                }
                case "A" or "a":
                {
                    if (t + 2 > text.Length) return null;
                    string half = text.Substring(t, 2).ToUpperInvariant();
                    if (half is not ("AM" or "PM")) return null;
                    pm = half == "PM";
                    t += 2;
                    continue;
                }
                case "X" or "x":
                {
                    int s = t;
                    if (t < text.Length && text[t] == '-') t++;
                    while (t < text.Length && (char.IsAsciiDigit(text[t]) || (token == "X" && text[t] == '.'))) t++;
                    if (!double.TryParse(text[s..t], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return null;
                    try
                    {
                        var date = DateTimeOffset.FromUnixTimeMilliseconds(checked((long)(token == "X" ? v * 1000 : v))).LocalDateTime;
                        (year, month, day, hour, minute, second, millisecond) = (date.Year, date.Month, date.Day, date.Hour, date.Minute, date.Second, date.Millisecond);
                    }
                    catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException) { return null; }
                    continue;
                }
            }
            // Numbers: a doubled token takes exactly that many digits, a single one one or two (day.js strict mode).
            (int min, int max) = token switch { "YYYY" => (4, 4), "SSS" => (3, 3), "YY" or "MM" or "DD" or "HH" or "hh" or "mm" or "ss" => (2, 2), _ => (1, 2) };
            int start = t;
            while (t < text.Length && t - start < max && char.IsAsciiDigit(text[t])) t++;
            if (t - start < min) return null;
            int value = int.Parse(text.AsSpan(start, t - start), CultureInfo.InvariantCulture);
            switch (token)
            {
                case "YYYY": year = value; break;
                case "YY": year = value + (value > 68 ? 1900 : 2000); break;
                case "MM" or "M": month = value; break;
                case "DD" or "D": day = value; break;
                case "HH" or "H" or "hh" or "h": hour = value; break;
                case "mm" or "m": minute = value; break;
                case "ss" or "s": second = value; break;
                case "SSS": millisecond = value; break;
            }
        }
        if (t != text.Length) return null;
        if (pm is bool afternoon) { if (hour > 12 || hour == 0) return null; hour = hour % 12 + (afternoon ? 12 : 0); }
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59) return null;
        return new DateTime(year, month, day, hour, minute, second, millisecond);
    }
}

/// <summary>Dates as text in strftime format (d3's <c>timeFormat</c>, Mermaid's <c>axisFormat</c>), English names as in Mermaid.</summary>
public static class StrfTime
{
    public static string Format(DateTime date, string format)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c != '%' || i + 1 >= format.Length) { sb.Append(c); continue; }
            char k = format[++i];
            // d3's padding modifiers: %-d (none), %_d (space), %0d (zero).
            char? pad = null;
            if (k is '-' or '_' or '0' && i + 1 < format.Length) { pad = k; k = format[++i]; }
            string Num(int value, int width)
            {
                string s = value.ToString(inv);
                return pad switch { '-' => s, '_' => s.PadLeft(width, ' '), _ => s.PadLeft(width, '0') };
            }
            sb.Append(k switch
            {
                'a' => inv.DateTimeFormat.AbbreviatedDayNames[(int)date.DayOfWeek],
                'A' => inv.DateTimeFormat.DayNames[(int)date.DayOfWeek],
                'b' or 'h' => inv.DateTimeFormat.AbbreviatedMonthNames[date.Month - 1],
                'B' => inv.DateTimeFormat.MonthNames[date.Month - 1],
                'd' => Num(date.Day, 2),
                'e' => pad is null ? date.Day.ToString(inv).PadLeft(2, ' ') : Num(date.Day, 2),
                'H' => Num(date.Hour, 2),
                'I' => Num(date.Hour % 12 == 0 ? 12 : date.Hour % 12, 2),
                'j' => Num(date.DayOfYear, 3),
                'L' => Num(date.Millisecond, 3),
                'm' => Num(date.Month, 2),
                'M' => Num(date.Minute, 2),
                'p' => date.Hour < 12 ? "AM" : "PM",
                'q' => ((date.Month - 1) / 3 + 1).ToString(inv),
                'S' => Num(date.Second, 2),
                'u' => (date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek).ToString(inv),
                'w' => ((int)date.DayOfWeek).ToString(inv),
                // Weeks starting on Sunday (%U) or Monday (%W); the days before the first one are week 00.
                'U' => Num((date.DayOfYear - 1 + 7 - (int)date.DayOfWeek) / 7, 2),
                'W' => Num((date.DayOfYear - 1 + 7 - ((int)date.DayOfWeek + 6) % 7) / 7, 2),
                'V' => Num(ISOWeek.GetWeekOfYear(date), 2),
                'G' => ISOWeek.GetYear(date).ToString(inv),
                'y' => Num(date.Year % 100, 2),
                'Y' => date.Year.ToString(inv),
                'x' => date.ToString("M/d/yyyy", inv),
                'X' => date.ToString("h:mm:ss tt", inv),
                'c' => date.ToString("ddd MMM d HH:mm:ss yyyy", inv),
                '%' => "%",
                _ => "%" + k,
            });
        }
        return sb.ToString();
    }
}
