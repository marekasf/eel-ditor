using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using AvaloniaEdit;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

public class GridSearchMarkTests
{
    /// <summary>A grid row is one element: the editor's marking of search matches showed nothing in it.</summary>
    [AvaloniaFact]
    public void AMatchInAGridCell_IsMarkedWhereItIsShown()
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var path = Path.Combine(Directory.CreateDirectory(TestDirs.New()).FullName, "t.csv");
        File.WriteAllText(path, "word,meaning\nalfa,\"one, two\"\n");
        var window = new MainWindow(new AppSettings { WordWrap = true, WindowWidth = 900, WindowHeight = 500 }, [path]);
        window.Show();
        var editor = window.FindControl<TextEditor>("Editor")!;
        for (var i = 0; i < 1000 && editor.Document.LineCount < 2; i++) { Thread.Sleep(5); Dispatcher.UIThread.RunJobs(); }
        window.UpdateLayout();
        var selection = window.MarkdownViewForTests!.GridSelection;
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        string line = editor.Document.GetText(editor.Document.GetLineByNumber(2));

        var comma = line.IndexOf(", two", StringComparison.Ordinal);
        var rect = Assert.Single(selection.SourceRects(view, 2, [(comma, comma + 1)])!);
        Assert.Equal(view.WideSpaceWidth, rect.Width, 0.01);
        // The delimiter is a border of the grid: nothing to mark.
        var delimiter = line.IndexOf(',');
        Assert.Empty(selection.SourceRects(view, 2, [(delimiter, delimiter + 1)])!);
        window.Close();
    }

    [AvaloniaFact]
    public void ManyMatchesInAWideRow_AreMarkedAllAtOnce_WhereEachIsShown()
    {
        // Marking a search's matches in a row of 3 000 cells mapped every cell for each match: seconds a frame, while
        // the search stayed marked (found by the hostile files test).
        static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));
        SettingsStore.UseDirectory(TestDirs.New());
        var path = Path.Combine(Directory.CreateDirectory(TestDirs.New()).FullName, "wide.md");
        File.WriteAllText(path, "|" + Rep(" a |", 3000) + "\n|" + Rep("---|", 3000) + "\n" + Rep("|" + Rep(" b |", 3000) + "\n", 5));
        var window = new MainWindow(new AppSettings { WindowWidth = 900, WindowHeight = 500 }, [path]);
        window.Show();
        var editor = window.FindControl<TextEditor>("Editor")!;
        for (var i = 0; i < 2000 && (editor.Document.LineCount < 5 || window.MarkdownViewForTests is null); i++) { Thread.Sleep(5); Dispatcher.UIThread.RunJobs(); }
        window.UpdateLayout();
        var selection = window.MarkdownViewForTests!.GridSelection;
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        string line = editor.Document.GetText(editor.Document.GetLineByNumber(3));
        var ranges = Enumerable.Range(0, line.Length).Where(i => line[i] == 'b').Select(i => (i, i + 1)).ToList();
        Assert.Equal(3000, ranges.Count);

        var clock = Stopwatch.StartNew();
        var all = selection.SourceRects(view, 3, ranges)!;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"{clock.Elapsed}");
        Assert.Equal(3000, all.Count);
        foreach (int n in new[] { 0, 1, 1500, 2999 })
            Assert.Equal(all[n], Assert.Single(selection.SourceRects(view, 3, [ranges[n]])!));
        // A range over a cell's border marks the text on both sides, not the pipe.
        int pipe = line.IndexOf('|', ranges[10].Item1);
        Assert.Equal(2, selection.SourceRects(view, 3, [(ranges[10].Item1, ranges[11].Item2)])!.Count);
        Assert.Empty(selection.SourceRects(view, 3, [(pipe, pipe + 1)])!);
        window.Close();
    }
}
