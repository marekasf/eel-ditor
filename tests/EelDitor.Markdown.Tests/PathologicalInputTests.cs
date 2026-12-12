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
    public void ALinkAfterAnUnclosedBracket_IsStillALink()
    {
        var line = MarkdownDocument.Parse("[a [b](u) c [d](v w) [e](x(y)z)").GetLine(0);
        var links = line.Styles.Where(s => s.Style.HasFlag(MdStyle.Link)).Select(s => s.Url).ToList();
        Assert.Equal(["u", "v w", "x(y)z"], links);
        Assert.DoesNotContain(MarkdownDocument.Parse("[a]( b)").GetLine(0).Styles, s => s.Style.HasFlag(MdStyle.Link));
        Assert.DoesNotContain(MarkdownDocument.Parse(@"[a\](u)").GetLine(0).Styles, s => s.Style.HasFlag(MdStyle.Link));
    }
}
