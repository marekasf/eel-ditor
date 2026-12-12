using System.Diagnostics;
using System.Text;
using EelDitor.Core.Diff;
using EelDitor.Core.Html;

namespace EelDitor.Core.Tests;

/// <summary>
/// Inputs that took time by their square (two very different files compared, many conflicts merged) or overflowed
/// the stack (HTML nested thousands deep on the clipboard), which ends the process with the unsaved work in it.
/// </summary>
public class PathologicalInputTests
{
    private static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    private static string Lines(int n, Func<int, string> line)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++) sb.Append(line(i)).Append('\n');
        return sb.ToString();
    }

    private static T Quickly<T>(Func<T> action)
    {
        var clock = Stopwatch.StartNew();
        var result = action();
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"{clock.Elapsed.TotalSeconds:F1} s");
        return result;
    }

    [Fact]
    public void HtmlNestedThousandsDeep_IsConverted()
    {
        Assert.Contains("x", HtmlToMarkdown.Convert(Rep("<div>", 100_000) + "x"));
        Assert.Contains("x", HtmlToMarkdown.Convert(Rep("<ul><li>", 50_000) + "x"));
        Assert.NotNull(HtmlToMarkdown.TableCells(Rep("<table><tr><td>", 20_000) + "x"));
        // Beyond the depth, elements are siblings of the deepest one: nothing is lost.
        var root = HtmlParser.Parse(Rep("<b>", HtmlParser.MaxDepth + 10) + "x");
        Assert.Equal("x", root.InnerText);
    }

    [Fact]
    public void TwoVeryDifferentFiles_AreComparedInLinearTime()
    {
        string a = Lines(60_000, i => "old " + i), b = Lines(60_000, i => "new " + i);
        var diff = Quickly(() => LineDiff.Compute(a, b));
        var block = Assert.Single(diff.Blocks);
        Assert.Equal((DiffKind.Modified, 0, 60_000, 0, 60_000), (block.Kind, block.OldStart, block.OldCount, block.NewStart, block.NewCount));

        // Unchanged lines between the changed ones still pair up.
        string c = Lines(60_000, i => i % 2 == 0 ? "same " + i : "old " + i), d = Lines(60_000, i => i % 2 == 0 ? "same " + i : "new " + i);
        var half = Quickly(() => LineDiff.Compute(c, d));
        Assert.Equal(30_000, half.Blocks.Count);
        Assert.All(half.Blocks, x => Assert.Equal((DiffKind.Modified, 1, 1), (x.Kind, x.OldCount, x.NewCount)));

        Quickly(() => WordDiff.Compute(Rep("aa ", 30_000), Rep("bb ", 30_000)));
    }

    [Fact]
    public void AMergeOfManyConflicts_TakesLinearTime()
    {
        string b = Lines(20_000, i => "l" + i);
        var merged = Quickly(() => ThreeWayMerge.Merge(b, Lines(20_000, i => i % 3 == 0 ? "m" + i : "l" + i),
            Lines(20_000, i => i % 3 == 0 ? "t" + i : "l" + i), "mine", "theirs"));
        Assert.Equal(6667, merged.Conflicts);
    }
}
