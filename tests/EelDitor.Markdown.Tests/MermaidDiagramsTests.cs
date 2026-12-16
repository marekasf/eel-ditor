using System.Diagnostics;
using System.Text.RegularExpressions;
using EelDitor.Markdown;
using EelDitor.Markdown.Mermaid;
using Xunit;

namespace EelDitor.Markdown.Tests;

/// <summary>The Mermaid diagrams other than Gantt charts: every type drawn, what each reads, and hostile input.</summary>
[Collection(MermaidTiming.Name)]
public class MermaidDiagramsTests
{
    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    /// <summary>The block's HTML and the problems found in it.</summary>
    private static (string Html, List<DiagramProblem> Problems) Draw(string diagram)
    {
        var problems = new List<DiagramProblem>();
        string html = MermaidHtml.Block(Lines(diagram), 1, "", p => { problems.Add(p); return p.English; });
        return (html, problems);
    }

    private static string Svg(string diagram)
    {
        var (html, problems) = Draw(diagram);
        Assert.True(problems.Count == 0, string.Join("\n", problems.Select(p => p.English)));
        Assert.Contains("<svg", html);
        return html;
    }

    private static List<string> Texts(string svg) =>
        Regex.Matches(svg, "<text[^>]*>([^<]*)</text>").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();

    private static string ExamplesFile([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "docs", "mermaid-examples.md");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("docs/mermaid-examples.md");
    }

    private static List<string> Examples() =>
        Regex.Matches(File.ReadAllText(ExamplesFile()).Replace("\r\n", "\n"), @"(?ms)^```mermaid\n(.*?)^```").Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public void EveryExampleOfTheExamplesFile_IsDrawn_WithoutProblems()
    {
        var examples = Examples();
        var types = new HashSet<string>();
        foreach (var example in examples)
        {
            var (html, problems) = Draw(example);
            string type = MermaidHtml.DiagramType(Lines(example))!;
            Assert.True(problems.Count == 0, type + ": " + string.Join("\n", problems.Select(p => p.English)));
            Assert.Contains("<svg", html);
            Assert.DoesNotContain("<pre>", html);
            types.Add(type.Replace("-beta", ""));
        }
        // All the types: flowcharts and their kin, and every other.
        Assert.True(types.Count >= 31, string.Join(", ", types));
    }

    [Fact]
    public void ZenUml_StaysCode_WithANote()
    {
        var (html, problems) = Draw("zenuml\n    A.method()");
        Assert.Contains("<pre><code class=\"language-mermaid\">", html);
        Assert.Equal(DiagramProblemKind.UnsupportedType, Assert.Single(problems).Kind);
    }

    [Fact]
    public void BetaSuffixes_AreOptional()
    {
        Assert.Contains("<svg", Svg("xychart-beta\n    bar [1, 2, 3]"));
        Assert.Contains("<svg", Svg("xychart\n    bar [1, 2, 3]"));
        Assert.Contains("<svg", Svg("packet-beta\n    0-7: \"A\""));
        Assert.Contains("<svg", Svg("radar\n    axis a, b, c\n    curve x{1, 2, 3}"));
    }

    [Fact]
    public void AFlowchart_HasItsNodesLinksAndLabels()
    {
        string svg = Svg("""
            flowchart LR
                A[Start] --> B{Ok?}
                B -->|Yes| C([Done]) & D((Circle))
                B -- No --> A
                subgraph g [Group]
                    C
                end
            """);
        var texts = Texts(svg);
        foreach (var t in new[] { "Start", "Ok?", "Yes", "Done", "Circle", "No", "Group" }) Assert.Contains(t, texts);
        // Four links: the chain with & makes two.
        Assert.Equal(4, Regex.Matches(svg, "<path d=\"M[^\"]*\" fill=\"none\" stroke=\"#57606a\"").Count);
    }

    [Fact]
    public void ACrossEnd_BeforeALabel_IsALink()
    {
        // Was "not understood": the x of --x had to be followed by a space.
        var texts = Texts(Svg("flowchart LR\n    a --x|no| b\n    a --o|maybe| c"));
        Assert.Contains("no", texts);
        Assert.Contains("maybe", texts);
    }

    [Fact]
    public void LabelsDecodeMermaidsEntityCodes_AndMarkdownStrings()
    {
        var texts = Texts(Svg("flowchart TD\n    a[\"A #quot;quote#quot; #9829;\"] --> b[\"`**bold** and _it_`\"]"));
        Assert.Contains("A \"quote\" ♥", texts);
        Assert.Contains("bold and it", texts);
    }

    [Fact]
    public void ASequenceDiagram_HasParticipantsMessagesAndNumbers()
    {
        var texts = Texts(Svg("""
            sequenceDiagram
                autonumber
                actor U as User
                U->>S: Hello
                S-->>U: Hi
                Note over U,S: A note
                loop Every day
                    U->>U: Think
                end
            """));
        foreach (var t in new[] { "User", "S", "Hello", "Hi", "A note", "loop", "[Every day]", "Think", "1", "2", "3" }) Assert.Contains(t, texts);
    }

    [Fact]
    public void ADestroyedParticipant_EndsAtItsLastMessage_NotAtTheFirst()
    {
        // "destroy" took effect when it was read, before the messages above it were laid out.
        string svg = Svg("""
            sequenceDiagram
                A->>B: one
                A->>B: two
                destroy B
                A-xB: three
            """);
        var cross = Regex.Matches(svg, "<line [^>]*y1=\"([\\d.]+)\"[^>]*stroke=\"#cf222e\"").Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var two = Regex.Match(svg, "<text [^>]*y=\"([\\d.]+)\"[^>]*>two</text>");
        Assert.NotEmpty(cross);
        // The cross is on the line of the last message, below the second.
        Assert.True(cross.Min() > double.Parse(two.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 10, svg);
    }

    [Fact]
    public void AStateDiagram_KeepsOtherStatesOutOfACompositeStatesBox()
    {
        // A choice beside a composite state was drawn inside its box.
        string svg = Svg("""
            stateDiagram-v2
                [*] --> Still
                Still --> Moving
                Moving --> Crash
                state Moving {
                    [*] --> Slow
                    Slow --> Fast
                    Fast --> Slow
                }
                state check <<choice>>
                Crash --> check
                check --> Still
            """);
        var box = Regex.Match(svg, "<rect x=\"([-\\d.]+)\" y=\"([-\\d.]+)\" width=\"([\\d.]+)\" height=\"([\\d.]+)\" rx=\"8\" fill=\"#f6f8fa\"");
        Assert.True(box.Success);
        double[] b = Enumerable.Range(1, 4).Select(k => double.Parse(box.Groups[k].Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var diamond = Regex.Match(svg, "<polygon points=\"([-\\d.]+),([-\\d.]+) ");
        double x = double.Parse(diamond.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), y = double.Parse(diamond.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(x > b[0] && x < b[0] + b[2] && y > b[1] && y < b[1] + b[3], $"choice at {x},{y} in box {string.Join(",", b)}");
    }

    [Fact]
    public void AClassDiagram_ShowsMembersInTheirCompartments()
    {
        var texts = Texts(Svg("""
            classDiagram
                class Animal {
                    <<interface>>
                    +String name
                    +eat() void
                }
                Animal <|-- Duck
                Duck : +swim()
            """));
        foreach (var t in new[] { "«interface»", "Animal", "+String name", "+eat() void", "Duck", "+swim()" }) Assert.Contains(t, texts);
    }

    [Fact]
    public void APieChart_ShowsShares_AndRejectsNegativeValues()
    {
        var (html, problems) = Draw("pie showData\n    \"A\" : 3\n    \"B\" : 1\n    \"C\" : -2");
        Assert.Contains("75%", Texts(html));
        Assert.Contains("A [3]", Texts(html));
        Assert.Equal(DiagramProblemKind.BadValue, Assert.Single(problems).Kind);
    }

    [Fact]
    public void AVennUnion_WithALabel_NamesItsSets()
    {
        // The union's ids were cut to their first letter.
        var texts = Texts(Svg("venn-beta\n    set Front\n    set Back\n    union Front,Back[\"APIs\"]"));
        Assert.Contains("APIs", texts);
    }

    [Fact]
    public void UndefinedNames_AreProblemsWithTheirLines()
    {
        var (html, problems) = Draw("gitGraph\n    commit\n    checkout nowhere\n    commit");
        Assert.Contains("<svg", html);
        var p = Assert.Single(problems);
        Assert.Equal((DiagramProblemKind.UnknownName, 3, "nowhere"), (p.Kind, p.Line, p.Argument));
    }

    [Fact]
    public void UnknownLines_AreListed_AndTheRestIsDrawn()
    {
        var (html, problems) = Draw("flowchart TD\n    a --> b\n    this is ][ not a node\n    b --> c");
        Assert.Contains("<svg", html);
        Assert.Equal((DiagramProblemKind.UnknownStatement, 3), (problems[0].Kind, problems[0].Line));
        Assert.Contains("c", Texts(html));
    }

    [Fact]
    public void AHugeFlowchart_IsCutAtTheLimit_Quickly()
    {
        var lines = new List<string> { "flowchart TD" };
        for (int i = 0; i < 3000; i++) lines.Add($"    n{i} --> n{i + 1}");
        var watch = Stopwatch.StartNew();
        var (html, problems) = Draw(string.Join("\n", lines));
        watch.Stop();
        Assert.Contains("<svg", html);
        Assert.Contains(problems, p => p.Kind == DiagramProblemKind.TooLarge);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
    }

    [Fact]
    public void AWideDenseGraph_IsLaidOutInTime()
    {
        var lines = new List<string> { "flowchart LR" };
        var random = new Random(7);
        for (int i = 0; i < 1500; i++) lines.Add($"    n{random.Next(300)} --> n{random.Next(300)}");
        var watch = Stopwatch.StartNew();
        var (html, _) = Draw(string.Join("\n", lines));
        watch.Stop();
        Assert.Contains("<svg", html);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
    }

    [Fact]
    public void HostileNumbers_AreProblems_NotExceptions()
    {
        foreach (var diagram in new[]
        {
            "packet\n    0-999999999999: \"x\"",
            "packet\n    +99999999: \"x\"",
            "xychart\n    y-axis 1e308 --> -1e308\n    bar [1e300, -1e300, NaN]",
            "quadrantChart\n    A: [2, -1]",
            "sequenceDiagram\n    autonumber 99999999999 99999999999\n    A->>B: x",
            "radar-beta\n    axis a, b, c\n    curve x{1e999, 2, 3}\n    max 0\n    min 5",
            "sankey\n    a,b,1e308\n    b,a,1e308",
            "block\n    columns 999999\n    a:999999 b",
            "treemap\n\"a\": 1e300\n\"b\": 1e300",
        })
        {
            var (html, problems) = Draw(diagram);
            Assert.False(problems.Any(p => p.Kind == DiagramProblemKind.NotDrawn), diagram);
            Assert.Contains("<div class=\"mermaid\"", html);
        }
    }

    [Fact]
    public void MangledExamples_NeverBreakTheRenderers()
    {
        // Every example, cut and shuffled at random: problems are fine, a renderer's exception (NotDrawn) is not.
        var random = new Random(2026);
        string[] noise = ["-->", "[", "]", "(", ")", "{", "}", ":", "\"", "|", ";", "%%", "end", "subgraph", "<<", ">>", "@{", ":::", "  ", "\t", "0", "-1", "1e9", "x"];
        foreach (var example in Examples())
        {
            var lines = Lines(example);
            for (int round = 0; round < 25; round++)
            {
                var mangled = lines.ToList();
                for (int k = 0; k < 4; k++)
                {
                    int at = 1 + random.Next(Math.Max(1, mangled.Count - 1));
                    if (at >= mangled.Count) continue;
                    switch (random.Next(4))
                    {
                        case 0: mangled.RemoveAt(at); break;
                        case 1: mangled.Insert(at, mangled[random.Next(mangled.Count)]); break;
                        case 2:
                        {
                            string line = mangled[at];
                            int pos = random.Next(line.Length + 1);
                            mangled[at] = line[..pos] + noise[random.Next(noise.Length)] + line[pos..];
                            break;
                        }
                        default:
                        {
                            string line = mangled[at];
                            if (line.Length > 2) mangled[at] = line[..random.Next(line.Length)];
                            break;
                        }
                    }
                }
                var (_, problems) = Draw(string.Join("\n", mangled));
                Assert.True(!problems.Any(p => p.Kind == DiagramProblemKind.NotDrawn), string.Join("\n", mangled));
            }
        }
    }

    [Fact]
    public void GraphLayout_PutsNodesInRanks_AlongTheDirection()
    {
        foreach (var direction in new[] { "TB", "BT", "LR", "RL" })
        {
            var layout = new GraphLayout { Direction = direction };
            for (int i = 0; i < 3; i++) layout.Nodes.Add(new GraphLayout.Node { W = 40, H = 20 });
            layout.Edges.Add(new GraphLayout.Edge { From = 0, To = 1 });
            layout.Edges.Add(new GraphLayout.Edge { From = 1, To = 2 });
            layout.Run();
            var n = layout.Nodes;
            switch (direction)
            {
                case "TB": Assert.True(n[0].Y < n[1].Y && n[1].Y < n[2].Y); break;
                case "BT": Assert.True(n[0].Y > n[1].Y && n[1].Y > n[2].Y); break;
                case "LR": Assert.True(n[0].X < n[1].X && n[1].X < n[2].X); break;
                case "RL": Assert.True(n[0].X > n[1].X && n[1].X > n[2].X); break;
            }
            Assert.All(layout.Edges, e => Assert.True(e.Points.Count >= 2));
        }
    }

    [Fact]
    public void GraphLayout_HandlesCyclesAndSelfLoops()
    {
        var layout = new GraphLayout();
        for (int i = 0; i < 3; i++) layout.Nodes.Add(new GraphLayout.Node { W = 40, H = 20 });
        layout.Edges.Add(new GraphLayout.Edge { From = 0, To = 1 });
        layout.Edges.Add(new GraphLayout.Edge { From = 1, To = 2 });
        layout.Edges.Add(new GraphLayout.Edge { From = 2, To = 0 });
        layout.Edges.Add(new GraphLayout.Edge { From = 1, To = 1 });
        layout.Run();
        Assert.All(layout.Nodes, n => Assert.True(double.IsFinite(n.X) && double.IsFinite(n.Y)));
        Assert.All(layout.Edges, e => Assert.True(e.Points.Count >= 2));
        // No two nodes in one place.
        Assert.Equal(3, layout.Nodes.Select(n => (Math.Round(n.X), Math.Round(n.Y))).Distinct().Count());
    }
}

/// <summary>Tests that time their work run one at a time, not beside each other.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MermaidTiming
{
    public const string Name = "Mermaid timing";
}
