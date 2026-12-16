using System.Net;
using System.Text;

namespace EelDitor.Markdown.Mermaid;

/// <summary>
/// A <c>```mermaid</c> block in the export and the preview: the diagram as SVG (Gantt charts by <see cref="GanttSvg"/>, the
/// other types by <see cref="Diagrams"/>), with what could not be read listed under it; a type not drawn, or a diagram
/// with nothing to draw, as its code with a note. Drawn
/// by Eel-ditor itself: Mermaid is a script, and pages run none and fetch nothing (principles 6 and 7).
/// </summary>
public static class MermaidHtml
{
    /// <summary>The diagram's type: the first word of its first line (after comments and a <c>---</c> front matter).</summary>
    public static string? DiagramType(IReadOnlyList<string> lines) => Start(lines) is int k ? FirstWord(lines[k]) : null;

    /// <summary>The HTML of the block. <paramref name="firstLine"/>: the document line (1-based) of the block's first line,
    /// for the problems; <paramref name="sourceLine"/>: the preview's <c>data-source-line</c> of the block.</summary>
    public static string Block(IReadOnlyList<string> lines, int firstLine, string sourceLineAttribute,
        Func<DiagramProblem, string>? describe = null, DateTime? today = null)
    {
        describe ??= p => p.English;
        var sb = new StringBuilder();
        sb.Append("<div class=\"mermaid\"").Append(sourceLineAttribute).Append(">\n");
        var problems = new List<DiagramProblem>();
        string? svg = null;
        int? start = Start(lines);
        string? type = start is int s ? FirstWord(lines[s]) : null;
        if (type is null) problems.Add(new(firstLine, DiagramProblemKind.Empty, ""));
        else if (type.Equals("gantt", StringComparison.OrdinalIgnoreCase))
        {
            var body = lines.Skip(start!.Value).ToList();
            var chart = GanttChart.Parse(body, firstLine + start.Value);
            if (FrontMatterTitle(lines) is { } title && chart.Title is null) chart.SetTitle(title);
            problems.AddRange(chart.Problems);
            svg = GanttSvg.Render(chart, today ?? DateTime.Today);
            if (svg is null && chart.Problems.Count == 0) problems.Add(new(firstLine, DiagramProblemKind.Empty, ""));
        }
        else if (Diagrams.Find(type) is { } renderer)
        {
            var input = DiagramInput.Read(lines, start!.Value, firstLine, renderer.Titles);
            input.Title ??= FrontMatterTitle(lines);
            try
            {
                svg = renderer.Render(input);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or IndexOutOfRangeException or OverflowException
                or FormatException or KeyNotFoundException or NullReferenceException or DivideByZeroException)
            {
                // A diagram this code cannot draw shows as code, never breaks the page.
                svg = null;
                input.Problems.Add(new(input.HeaderLine, DiagramProblemKind.NotDrawn, type));
            }
            problems.AddRange(input.Problems);
            if (svg is null && input.Problems.Count == 0) problems.Add(new(firstLine, DiagramProblemKind.Empty, ""));
        }
        else problems.Add(new(firstLine + start!.Value, DiagramProblemKind.UnsupportedType, type));
        if (svg is not null) sb.Append(svg).Append('\n');
        else
        {
            // Not drawn: the code, as any other fence shows it.
            sb.Append("<pre><code class=\"language-mermaid\">");
            foreach (var line in lines) sb.Append(WebUtility.HtmlEncode(line)).Append('\n');
            sb.Append("</code></pre>\n");
        }
        foreach (var problem in problems)
            sb.Append("<p class=\"diagram-problem\">").Append(WebUtility.HtmlEncode(describe(problem))).Append("</p>\n");
        sb.Append("</div>\n");
        return sb.ToString();
    }

    private static int? Start(IReadOnlyList<string> lines)
    {
        int k = 0;
        while (k < lines.Count && (lines[k].Trim().Length == 0 || lines[k].TrimStart().StartsWith("%%", StringComparison.Ordinal))) k++;
        if (k < lines.Count && lines[k].Trim() == "---")
        {
            // Front matter (title, config) before the diagram.
            k++;
            while (k < lines.Count && lines[k].Trim() != "---") k++;
            k++;
            while (k < lines.Count && (lines[k].Trim().Length == 0 || lines[k].TrimStart().StartsWith("%%", StringComparison.Ordinal))) k++;
        }
        return k < lines.Count ? k : null;
    }

    private static string? FrontMatterTitle(IReadOnlyList<string> lines)
    {
        int k = 0;
        while (k < lines.Count && lines[k].Trim().Length == 0) k++;
        if (k >= lines.Count || lines[k].Trim() != "---") return null;
        for (k++; k < lines.Count && lines[k].Trim() != "---"; k++)
            if (lines[k].TrimStart().StartsWith("title:", StringComparison.OrdinalIgnoreCase))
                return lines[k].Trim()[6..].Trim().Trim('"', '\'');
        return null;
    }

    private static string FirstWord(string line)
    {
        string t = line.Trim();
        int end = 0;
        while (end < t.Length && !char.IsWhiteSpace(t[end]) && t[end] != ';') end++;
        return t[..end];
    }
}
