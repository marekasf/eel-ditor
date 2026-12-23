using System.Diagnostics;
using EelDitor.Markdown;

namespace EelDitor.Markdown.Tests;

/// <summary>
/// Texts no one writes but anyone can open or paste: deep nesting overflowed the stack (which ends the process, the
/// unsaved work in it), and a line of unclosed brackets took time by its square at each key press.
/// </summary>
public class PathologicalInputTests
{
    private static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    private static void Quickly(Action action)
    {
        var clock = Stopwatch.StartNew();
        action();
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:F1} s");
    }

    [Fact]
    public void AFormulaOfDeeplyNestedBraces_IsShown_AsWritten_BelowTheDepthOfAnyFormula()
    {
        string html = TexHtml.ToHtml(new string('{', 100_000) + "x", display: true);
        Assert.Contains("{x", html);
        Assert.Contains("<i>x</i>", TexHtml.ToHtml(Rep("{", 50) + "x" + Rep("}", 50), display: false));
    }

    [Fact]
    public void QuotesAndListsNestedThousandsDeep_ArePreviewed()
    {
        Assert.Contains("x", MarkdownHtml.Body(new string('>', 100_000) + " x"));
        Assert.Contains("x", MarkdownHtml.Body(Rep("- ", 50_000) + "x"));
        // Indented: the levels beyond the limit are kept as items of the deepest list.
        string nested = string.Join("\n", Enumerable.Range(0, 300).Select(i => new string(' ', i * 2) + "- item" + i));
        string html = MarkdownHtml.Body(nested);
        Assert.Contains("item0\n", html);
        Assert.Contains("item299<", html);
        // A few levels are lists in lists, as written.
        Assert.Equal(3, MarkdownHtml.Body("- a\n  - b\n    - c").Split("<ul>").Length - 1);
    }

    [Fact]
    public void ALongLineOfUnclosedBrackets_IsParsedInLinearTime()
    {
        Quickly(() => MarkdownDocument.Parse(Rep("[a ", 100_000)));
        Quickly(() => MarkdownDocument.Parse(Rep("[a](", 100_000)));
    }

    [Fact]
    public void ALongLineOfStylesBreaksAndEntities_IsExportedInLinearTime()
    {
        // Each character asked every style of the line: 105 KB took 17 s, 210 KB 54 s.
        string html = "";
        Quickly(() => html = MarkdownHtml.Body(Rep("**b** *i* `c` [l](u) &amp; ", 10_000)));
        Assert.StartsWith("<p><strong>b</strong> <em>i</em> <code>c</code> <a href=\"u\">l</a> &amp; <strong>b</strong>", html);
        Quickly(() => MarkdownHtml.Body("| a | b |\n|---|---|\n| " + Rep("**x** y<br>", 20_000) + " | z |"));
        var src = new StringLineSource("| a | b |\n|---|---|\n| " + Rep("==x<br>y== ", 20_000) + " | z |");
        var doc = MarkdownDocument.Parse(src);
        var row = doc.Tables[0].Rows[^1];
        Quickly(() => TableWrap.StyledCellText(src.GetLine(row.LineIndex), row.Cells[0], doc.GetLine(row.LineIndex)));
        Quickly(() => TableCellEdit.CellEditorText(src.GetLine(row.LineIndex), row.Cells[0], doc.GetLine(row.LineIndex)));
    }

    [Fact]
    public void TheIndexedQuestionsByColumn_AnswerAsAScanOfTheRanges()
    {
        var rnd = new Random(7);
        string[] pieces = ["**", "*", "`", "==", "~~", "[l](u)", "<br>", "&amp;", "&copy;", "x", " ", "<sub>s</sub>", "| ", "😀"];
        for (int n = 0; n < 300; n++)
        {
            string line = string.Concat(Enumerable.Range(0, rnd.Next(1, 200)).Select(_ => pieces[rnd.Next(pieces.Length)]));
            if (n % 3 == 0) line = "| " + line + " | b |";
            var source = new StringLineSource(n % 3 == 0 ? "| h | h |\n|---|---|\n" + line : line);
            var r = MarkdownDocument.Parse(source).GetLine(source.LineCount - 1);
            for (int c = -1; c <= line.Length + 1; c++)
            {
                Assert.Equal(r.Hidden.Any(h => c >= h.Start && c < h.End), r.IsHidden(c));
                Assert.Equal(r.Breaks.Where(b => b.Start == c).Cast<HiddenRange?>().FirstOrDefault(), r.BreakAt(c));
                Assert.Equal(r.Entities.Where(e => e.Start == c).Cast<Entity?>().FirstOrDefault(), r.EntityAt(c));
                Assert.Equal(r.Styles.Where(s => c >= s.Start && c < s.End), r.StylesAt(c));
            }
        }
    }

    [Fact]
    public void ALongLineOfEmphasisMarkersThatCloseNothing_IsParsedInLinearTime()
    {
        // Every "_" closer searched the whole stack of "*" openers: 200 000 characters took 7 s at each key press.
        LineRender line = null!;
        Quickly(() => line = MarkdownDocument.Parse(Rep("**a_ *b__ ", 50_000)).GetLine(0));
        Assert.Empty(line.Styles);
        Quickly(() => MarkdownDocument.Parse(Rep("*a ", 30_000) + Rep("_b_ ", 30_000)));
    }

    [Fact]
    public void TheOpenersBottom_ChangesNoEmphasis()
    {
        // The skipped openers are the ones that cannot match: the result is that of the search of the whole stack.
        var rnd = new Random(11);
        string[] pieces = ["*", "**", "***", "_", "__", "~~", "==", "a", "b", " ", ".", "(", ")", "`", "\\*", "[l](u)", "****"];
        for (int n = 0; n < 3000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, rnd.Next(1, 40)).Select(_ => pieces[rnd.Next(pieces.Length)]));
            var fast = MarkdownDocument.Parse(text).GetLine(0);
            LineRender full;
            InlineParser.SearchWholeStack = true;
            try { full = MarkdownDocument.Parse(text).GetLine(0); }
            finally { InlineParser.SearchWholeStack = false; }
            Assert.True(full.Styles.SequenceEqual(fast.Styles) && full.Hidden.SequenceEqual(fast.Hidden), text);
        }
    }

    [Fact]
    public void ALongLink_IsPreviewedInLinearTime()
    {
        // The address was checked for every character of the link: a line of 50 000 "www." was not shown in minutes.
        string html = "";
        Quickly(() => html = MarkdownHtml.Body(Rep("www.", 50_000)));
        Assert.StartsWith("<p><a href=\"https://www.www.", html);
        Quickly(() => MarkdownHtml.Body("[" + Rep("text ", 40_000) + "](" + Rep("u", 100_000) + ")"));
    }

    [Fact]
    public void AnAddressEndingInManyClosers_IsFoundInLinearTime()
    {
        // Each closer at the end counted the brackets of the whole address again.
        FoundUrl? url = null;
        Quickly(() => url = UrlFinder.At("http://a.b/" + Rep(")", 200_000), 0, 200_011));
        Assert.Equal("http://a.b/", url!.Value.Url);
        Assert.Equal("https://x.org/a_(b)", UrlFinder.At("https://x.org/a_(b)).", 0, 21)!.Value.Url);
        Assert.Equal("https://x.org/[a]", UrlFinder.At("https://x.org/[a]]]", 0, 19)!.Value.Url);
    }

    /// <summary>Lines a file can have and no one writes: each is parsed and previewed in seconds (before: up to minutes).</summary>
    private static readonly string[] Hostile =
    [
        Rep("**a_ *b__ ", 20_000),                       // emphasis that closes nothing (7 s)
        Rep("_a ", 33_000) + Rep("*b* ", 1000),
        Rep("$a ", 33_000),                              // math never closed
        Rep("<sub>", 20_000),                            // tags never closed
        string.Concat(Enumerable.Range(1, 600).Select(i => new string('`', i) + " a ")), // code spans of every length
        Rep("[", 100_000) + "x" + Rep("](u)", 1000),    // a thousand nested links
        Rep("[a](", 30_000),
        Rep("<a", 50_000),
        Rep("http://a.b/x ", 50_000),
        Rep("www.", 50_000),                             // one link of 200 000 characters (minutes)
        Rep("~a", 50_000),
        Rep("&#", 50_000),
        Rep(">", 20_000) + " text",
        "$" + Rep("\\frac{", 3000) + "1" + Rep("}{2}", 3000) + "$",
        Rep("<!--", 50_000),
        Rep("<details", 30_000),
        "| a | b | c | d | e |\n|---|---|---|---|---|\n" + Rep("| 1 | 2 | 3 | 4 | 5 |\n", 100_000),
    ];

    // By number: the texts themselves are too long for test names.
    public static TheoryData<int> HostileLines() => [.. Enumerable.Range(0, Hostile.Length)];

    [Theory]
    [MemberData(nameof(HostileLines))]
    public void AHostileLine_IsParsedAndPreviewedQuickly(int index)
    {
        string text = Hostile[index];
        Quickly(() => MarkdownDocument.Parse(text));
        Quickly(() => MarkdownHtml.Body(text, trackSourceLines: true));
    }

    [Fact]
    public void ACsvFileOfFiftyThousandColumns_IsParsedQuickly()
    {
        // Each field read its whole line again: 50 000 columns took minutes to open.
        // A grid of so many columns is no table to read (its rows then took seconds to build): shown as text.
        string text = string.Join(",", Enumerable.Range(0, 50_000)) + "\n" + Rep(Rep("x,", 50_000) + "\n", 20);
        MarkdownDocument doc = null!;
        (int, int)? tooWide = null;
        Quickly(() => doc = CsvDocument.Parse(new StringLineSource(text), ',', null, out _, out tooWide));
        Assert.Equal((0, 50_000), tooWide);
        Assert.Empty(doc.Tables);
        // As many columns as allowed: a table.
        string wide = string.Join(",", Enumerable.Range(0, CsvDocument.MaxColumns)) + "\n" + Rep(Rep("x,", CsvDocument.MaxColumns - 1) + "x\n", 5);
        doc = CsvDocument.Parse(new StringLineSource(wide), ',', null, out _, out tooWide);
        Assert.Null(tooWide);
        Assert.Equal(CsvDocument.MaxColumns, doc.Tables[0].Rows[1].Cells.Count);
    }

    [Fact]
    public void ALinkAfterAnUnclosedBracket_IsStillALink()
    {
        var line = MarkdownDocument.Parse("[a [b](u) c [d](v w) [e](x(y)z)").GetLine(0);
        var links = line.Styles.Where(s => s.Style.HasFlag(MdStyle.Link)).Select(s => s.Url).ToList();
        Assert.Equal(["u", "v w", "x(y)z"], links);
        Assert.DoesNotContain(MarkdownDocument.Parse("[a]( b)").GetLine(0).Styles, s => s.Style.HasFlag(MdStyle.Link));
        Assert.DoesNotContain(MarkdownDocument.Parse(@"[a\](u)").GetLine(0).Styles, s => s.Style.HasFlag(MdStyle.Link));
    }
}
