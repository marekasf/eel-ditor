using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Editor;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>Tables while something else happens: the file reloaded from the disk, another document shown.</summary>
public class TableWhileSomethingElseTests
{
    private const string Table = "| a | b |\n|---|---|\n| one | two |\n| three | four |\n";

    private static (MainWindow W, EditorDocument Doc, string Dir) Open(string source, bool wrap = false)
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "t.md");
        File.WriteAllText(path, source);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WordWrap = wrap, WindowWidth = 900 }, [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
        return (w, ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path), dir);
    }

    private static void Wait(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!task.IsCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACellBeingEdited_EndsBeforeTheFileIsReloaded(bool grid)
    {
        var (w, doc, _) = Open(Table, grid);
        w.EditTableCell(3, 1);
        Assert.NotNull(w.CellEditor);
        // Another program puts two lines above the table: line 3 is now the table's header.
        string changed = "# Title\n\n" + Table;
        File.WriteAllText(doc.FilePath!, changed);
        Wait(w.CheckDiskStateAsync(doc));

        Assert.Null(w.CellEditor); // it wrote into "its" line by number, another row after the reload
        Assert.Equal(changed, doc.Document.Text);
        Assert.False(doc.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public void TabInACell_ThenAnotherDocumentShown_DoesNotEditACellThere()
    {
        var (w, a, dir) = Open(Table);
        string other = Path.Combine(dir, "other.md");
        File.WriteAllText(other, Table.Replace("one", "uno"));
        var opening = w.OpenFileAsync(other, activate: false);
        Wait(opening);
        var b = opening.Result!;

        w.EditTableCell(3, 0);
        var cell = w.CellEditor!;
        cell.TextArea.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Tab });
        w.Activate(b); // before the next cell's editor opens
        for (int i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }

        Assert.Same(b, ((OpenFilesModel)w.DataContext!).Active);
        Assert.Null(w.CellEditor); // the next cell was A's: no editor over B's text
        w.Close();
    }

    [AvaloniaFact]
    public void ASelectedColumn_IsDroppedWhenTheFileIsReloaded()
    {
        var (w, doc, _) = Open(Table);
        var l = doc.Document.GetLineByNumber(3);
        w.Editor.CaretOffset = l.Offset + doc.Document.GetText(l).IndexOf("two", StringComparison.Ordinal);
        w.RunCommand("md.table.selCol");
        Dispatcher.UIThread.RunJobs();
        Assert.NotEmpty(w.MarkdownViewForTests!.TextModeCellRanges!());

        File.WriteAllText(doc.FilePath!, "# Title\n\n" + Table);
        Wait(w.CheckDiskStateAsync(doc));
        // The selected cells were places in the old text: a style command would have gone to other text.
        Assert.Empty(w.MarkdownViewForTests!.TextModeCellRanges!());
        w.Close();
    }
}
