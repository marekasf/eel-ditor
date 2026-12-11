using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;
using EelDitor.Core.Git;
using EelDitor.Core.Search;

namespace EelDitor.App.Tests;

/// <summary>Going to a place in the active document, or acting at its caret, while a comparison covers the editor.</summary>
public class NavigationOverComparisonTests
{
    private static void Pump(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    private static (MainWindow W, EditorDocument Doc) Open(string text, bool inGit = false)
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        if (inGit) GitService.Run(dir, ["init", "-q"], CancellationToken.None).GetAwaiter().GetResult();
        string path = Path.Combine(dir, "d.txt");
        File.WriteAllText(path, text);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
        return (w, ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path));
    }

    [AvaloniaFact]
    public async Task AResultOfTheActiveDocument_IsShownInTheEditor_NotSelectedUnderTheComparison()
    {
        var (w, doc) = Open("one\ntwo\nthree target\n");
        // Another file's changes over the editor (a file of a commit in the git log).
        w.OpenDiff("before", "x\n", "after", new TextDocument("y\n"), rightEditable: false, Path.Combine(Path.GetDirectoryName(doc.FilePath)!, "other.txt"));
        Pump(100);
        Assert.NotNull(w.CurrentDiffView);

        var hit = new SearchHit(doc.FilePath, 14, 6, 3, 7, "three target", 6, 6) { DocumentKey = doc };
        await w.GoToHitAsync(hit);
        Pump(100);

        Assert.Null(w.CurrentDiffView); // the result is in sight
        Assert.True(w.Editor.IsVisible);
        Assert.Equal("target", w.Editor.SelectedText);
        w.Close();
    }

    [AvaloniaFact]
    public void AComparisonOfNoOpenDocument_HasNoDocumentUnderIt_AndTheShownOneComesBackAfter()
    {
        var (w, doc) = Open("alpha\nbeta\n");
        var files = (OpenFilesModel)w.DataContext!;
        w.Editor.Select(6, 4); // "beta"
        string other = Path.Combine(Path.GetDirectoryName(doc.FilePath)!, "other.txt");

        // A file of a commit from the git log; then another one in its place.
        w.SetActiveDocumentAside();
        w.OpenDiff("before", "x\n", "after", new TextDocument("y\n"), rightEditable: false, other);
        Pump(100);
        Assert.Null(files.Active);
        Assert.False(w.DocHeader.IsVisible); // no file name over a comparison of another file
        Assert.False(w.CommandCanExecute("file.reload"));
        Assert.False(w.CommandCanExecute("file.save"));
        w.SetActiveDocumentAside();
        w.OpenDiff("before", "p\n", "after", new TextDocument("q\n"), rightEditable: false, other);
        Pump(100);
        Assert.Null(files.Active);

        // Ctrl+W ends the comparison: the document comes back as it was left.
        Assert.True(w.CommandCanExecute("file.close"));
        w.RunCommand("file.close");
        Pump(100);
        Assert.Null(w.CurrentDiffView);
        Assert.Same(doc, files.Active);
        Assert.Equal("beta", w.Editor.SelectedText);
        Assert.Contains(doc, files.Documents);

        // Another document chosen meanwhile is shown, not the one set aside.
        w.SetActiveDocumentAside();
        w.OpenDiff("before", "x\n", "after", new TextDocument("y\n"), rightEditable: false, other);
        Pump(100);
        w.NewDocument();
        Pump(100);
        Assert.Null(w.CurrentDiffView);
        Assert.NotSame(doc, files.Active);
        Assert.NotNull(files.Active);
        w.Close();
    }

    [AvaloniaFact]
    public void TheConflictBar_IsNotAtHandWhileAComparisonCoversItsDocument()
    {
        if (!GitService.IsAvailable) return; // conflict markers are looked for in git repositories
        var (w, doc) = Open("top\n<<<<<<< HEAD\nmine\n=======\ntheirs\n>>>>>>> other\nend\n", inGit: true);
        Pump(300); // the markers are looked for after a pause
        Assert.True(w.ConflictBar.IsVisible);
        // "Compare sides": ours and theirs, two snapshots over the document.
        w.OpenDiff("ours", "mine\n", "theirs", new TextDocument("theirs\n"), rightEditable: false, doc.FilePath);
        Pump(100);

        Assert.False(w.ConflictBar.IsVisible);
        Assert.False(w.CommandCanExecute("conflict.incoming")); // it would resolve the conflict at the hidden caret
        Assert.False(w.CommandCanExecute("conflict.next"));

        w.CloseDiff();
        Assert.True(w.ConflictBar.IsVisible);
        Assert.True(w.CommandCanExecute("conflict.incoming"));
        w.Close();
    }
}
