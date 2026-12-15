using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>
/// A link to a heading (a table of contents: <c>[Install](#install)</c>) moves the caret to it, in this file or in
/// the linked one (docs/CODE_REVIEW.md, 30): it did nothing.
/// </summary>
public class HeadingLinkTests
{
    private static void Until(Func<bool> done, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    private static (MainWindow W, string Dir) Open(string text, string name = "a.md")
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name), text);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [Path.Combine(dir, name)]);
        w.Show();
        Until(() => w.StartupCompleted, 30);
        Dispatcher.UIThread.RunJobs();
        return (w, dir);
    }

    private static void Follow(MainWindow w, string url, string dir)
    {
        var task = w.OpenLinkAsync(url, dir);
        Until(() => task.IsCompleted);
    }

    [AvaloniaFact]
    public void AnAnchorInThisFile_MovesTheCaretToItsHeading()
    {
        var (w, dir) = Open("[Na dół](#druga-część)\n\n# Pierwsza\n\ntekst\n\n## Druga część!\n\nkoniec\n");
        Follow(w, "#druga-część", dir);
        Assert.Equal(7, w.Editor.TextArea.Caret.Line);
        Follow(w, "#Pierwsza", dir); // written as the heading is
        Assert.Equal(3, w.Editor.TextArea.Caret.Line);
        w.Close();
    }

    [AvaloniaFact]
    public void AnAnchorWithoutAHeading_IsSaidInTheStatusBar()
    {
        var (w, dir) = Open("# Jedyny\n\ntekst\n");
        w.Editor.CaretOffset = w.Editor.Document.TextLength;
        Follow(w, "#brak", dir);
        Assert.Equal(Loc.T("Link.HeadingNotFound", "#brak"), w.StatusMessage.Text);
        Assert.Equal(4, w.Editor.TextArea.Caret.Line); // the caret stays
        w.Close();
    }

    [AvaloniaFact]
    public void AnAnchorInAnotherFile_OpensItAtTheHeading()
    {
        var (w, dir) = Open("[Instalacja](b.md#instalacja)\n");
        File.WriteAllText(Path.Combine(dir, "b.md"), "# B\n\nwstęp\n\n## Instalacja\n\nkroki\n");
        Follow(w, "b.md#instalacja", dir);
        var active = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FileName == "b.md");
        Assert.Same(active.Document, w.Editor.Document);
        Assert.Equal(5, w.Editor.TextArea.Caret.Line);
        w.Close();
    }
}
