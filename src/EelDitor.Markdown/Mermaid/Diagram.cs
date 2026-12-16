using System.Text.RegularExpressions;

namespace EelDitor.Markdown.Mermaid;

/// <summary>A line of a diagram: its text (trimmed), its document line (1-based), its indentation (a tab counts 4).</summary>
internal readonly record struct Stmt(string Text, int Line, int Indent);

/// <summary>
/// A diagram's lines as the parsers read them: the type's line split off, blank lines and <c>%%</c> comments left out,
/// <c>accTitle</c>/<c>accDescr</c> (and <c>title</c> where the type has one) taken out, and the problems found.
/// </summary>
internal sealed class DiagramInput
{
    public required string Keyword { get; init; }
    /// <summary>What follows the keyword on its line (<c>LR</c> in <c>flowchart LR</c>).</summary>
    public required string Header { get; init; }
    public required int HeaderLine { get; init; }
    public required List<Stmt> Lines { get; init; }
    public string? Title { get; set; }
    public string? AccTitle { get; set; }
    public string? AccDescr { get; set; }
    public List<DiagramProblem> Problems { get; } = [];

    public string? Label => AccTitle ?? Title;

    public void Unknown(Stmt s) => Problems.Add(new(s.Line, DiagramProblemKind.UnknownStatement, s.Text));
    public void Bad(Stmt s, string value) => Problems.Add(new(s.Line, DiagramProblemKind.BadValue, value));
    public void Undefined(Stmt s, string name) => Problems.Add(new(s.Line, DiagramProblemKind.UnknownName, name));
    public void TooLarge(Stmt s, int limit) => Problems.Add(new(s.Line, DiagramProblemKind.TooLarge, limit.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The input of the diagram whose type's line is <paramref name="lines"/>[<paramref name="start"/>].
    /// <paramref name="titles"/>: whether <c>title …</c> lines are the diagram's title.</summary>
    public static DiagramInput Read(IReadOnlyList<string> lines, int start, int firstLine, bool titles)
    {
        string head = lines[start].Trim();
        int end = 0;
        while (end < head.Length && !char.IsWhiteSpace(head[end]) && head[end] != ';' && head[end] != ':') end++;
        string header = head[end..].Trim().TrimStart(':').Trim();
        var result = new List<Stmt>();
        var input = new DiagramInput { Keyword = head[..end], Header = header, HeaderLine = firstLine + start, Lines = result };
        for (int i = start + 1; i < lines.Count; i++)
        {
            string raw = lines[i];
            string text = raw.Trim();
            int line = firstLine + i;
            if (text.Length == 0 || text.StartsWith("%%", StringComparison.Ordinal)) continue;
            var acc = Regex.Match(text, @"^acc(Title|Descr)\s*(:\s*(?<v>.*)|\{(?<o>.*))$");
            if (acc.Success)
            {
                string value;
                if (acc.Groups["o"].Success)
                {
                    // accDescr { … } over several lines.
                    var parts = new List<string>();
                    string rest = acc.Groups["o"].Value;
                    while (true)
                    {
                        int close = rest.IndexOf('}');
                        if (close >= 0) { parts.Add(rest[..close].Trim()); break; }
                        parts.Add(rest.Trim());
                        if (++i >= lines.Count) break;
                        rest = lines[i];
                    }
                    value = string.Join(" ", parts.Where(p => p.Length > 0));
                }
                else value = acc.Groups["v"].Value.Trim();
                if (acc.Groups[1].Value == "Title") input.AccTitle = value; else input.AccDescr = value;
                continue;
            }
            if (titles && Regex.Match(text, @"^title(\s+|\s*:\s*)(?<t>.*)$") is { Success: true } t)
            {
                input.Title = Txt.Label(t.Groups["t"].Value.Trim());
                continue;
            }
            int indent = 0;
            foreach (char c in raw) { if (c == ' ') indent++; else if (c == '\t') indent += 4; else break; }
            result.Add(new Stmt(text, line, indent));
        }
        return input;
    }

    /// <summary>Splits statements written on one line with <c>;</c> (outside quotes and brackets).</summary>
    public static IEnumerable<Stmt> SplitSemicolons(IEnumerable<Stmt> lines)
    {
        foreach (var s in lines)
        {
            if (!s.Text.Contains(';')) { yield return s; continue; }
            int depth = 0, from = 0;
            bool quoted = false;
            for (int k = 0; k <= s.Text.Length; k++)
            {
                char c = k < s.Text.Length ? s.Text[k] : ';';
                if (c == '"') quoted = !quoted;
                else if (!quoted && c is '[' or '(' or '{') depth++;
                else if (!quoted && c is ']' or ')' or '}') depth = Math.Max(0, depth - 1);
                else if (c == ';' && !quoted && depth == 0 && !IsEntity(s.Text, k))
                {
                    string part = s.Text[from..k].Trim();
                    if (part.Length > 0) yield return s with { Text = part };
                    from = k + 1;
                }
            }
        }
    }

    // "#quot;" and "#35;" end with a semicolon that does not end the statement.
    private static bool IsEntity(string text, int semicolon)
    {
        int k = semicolon - 1;
        while (k >= 0 && char.IsLetterOrDigit(text[k])) k--;
        return k >= 0 && k < semicolon - 1 && text[k] == '#';
    }
}

/// <summary>The diagram types drawn, by their keyword.</summary>
internal static class Diagrams
{
    private static readonly Dictionary<string, (bool Titles, Func<DiagramInput, string?> Render)> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["flowchart"] = (false, Flowchart.Render),
        ["graph"] = (false, Flowchart.Render),
        ["flowchart-elk"] = (false, Flowchart.Render),
        ["swimlane"] = (false, Flowchart.Render),
        ["agentflow"] = (false, Flowchart.Render),
        ["usecase"] = (false, UseCase.Render),
        ["sequenceDiagram"] = (true, Sequence.Render),
        ["classDiagram"] = (true, ClassDiagram.Render),
        ["classDiagram-v2"] = (true, ClassDiagram.Render),
        ["stateDiagram"] = (true, StateDiagram.Render),
        ["stateDiagram-v2"] = (true, StateDiagram.Render),
        ["erDiagram"] = (true, ErDiagram.Render),
        ["journey"] = (true, Journey.Render),
        ["pie"] = (true, Pie.Render),
        ["quadrantChart"] = (true, Quadrant.Render),
        ["requirementDiagram"] = (true, Requirement.Render),
        ["gitGraph"] = (true, GitGraph.Render),
        ["C4Context"] = (true, C4.Render),
        ["C4Container"] = (true, C4.Render),
        ["C4Component"] = (true, C4.Render),
        ["C4Dynamic"] = (true, C4.Render),
        ["C4Deployment"] = (true, C4.Render),
        ["mindmap"] = (false, Mindmap.Render),
        ["timeline"] = (true, Timeline.Render),
        ["sankey"] = (false, Sankey.Render),
        ["xychart"] = (true, XyChart.Render),
        ["block"] = (false, Block.Render),
        ["packet"] = (true, Packet.Render),
        ["kanban"] = (false, Kanban.Render),
        ["architecture"] = (true, Architecture.Render),
        ["radar"] = (true, Radar.Render),
        ["treemap"] = (true, Treemap.Render),
        ["venn"] = (true, Venn.Render),
        ["ishikawa"] = (true, Ishikawa.Render),
        ["fishbone"] = (true, Ishikawa.Render),
        ["wardley"] = (true, Wardley.Render),
        ["cynefin"] = (true, Cynefin.Render),
        ["treeView"] = (true, TreeView.Render),
        ["eventmodeling"] = (true, EventModeling.Render),
    };

    /// <summary>The renderer of a type (with or without "-beta"); null when it is not drawn.</summary>
    public static (bool Titles, Func<DiagramInput, string?> Render)? Find(string keyword)
    {
        if (Types.TryGetValue(keyword, out var r)) return r;
        if (keyword.EndsWith("-beta", StringComparison.OrdinalIgnoreCase) && Types.TryGetValue(keyword[..^5], out r)) return r;
        return null;
    }
}
