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
    public void ALinkAfterAnUnclosedBracket_IsStillALink()
    {
        var line = MarkdownDocument.Parse("[a [b](u) c [d](v w) [e](x(y)z)").GetLine(0);
        var links = line.Styles.Where(s => s.Style.HasFlag(MdStyle.Link)).Select(s => s.Url).ToList();
        Assert.Equal(["u", "v w", "x(y)z"], links);
        Assert.DoesNotContain(MarkdownDocument.Parse("[a]( b)").GetLine(0).Styles, s => s.Style.HasFlag(MdStyle.Link));
        Assert.DoesNotContain(MarkdownDocument.Parse(@"[a\](u)").GetLine(0).Styles, s => s.Style.HasFlag(MdStyle.Link));
    }
}
