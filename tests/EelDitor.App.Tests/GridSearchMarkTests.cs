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
        var rect = Assert.Single(selection.SourceRects(view, 2, comma, comma + 1)!);
        Assert.Equal(view.WideSpaceWidth, rect.Width, 0.01);
        // The delimiter is a border of the grid: nothing to mark.
        var delimiter = line.IndexOf(',');
        Assert.Empty(selection.SourceRects(view, 2, delimiter, delimiter + 1)!);
        window.Close();
    }
}
