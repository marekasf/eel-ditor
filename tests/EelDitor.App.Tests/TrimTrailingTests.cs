using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>Trim trailing whitespace keeps Markdown hard line breaks (docs/CODE_REVIEW.md, 25; Kate and Atom bugs).</summary>
public class TrimTrailingTests
{
    private static string Trim(string name, string text)
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
        var doc = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path);
        w.RunCommand("edit.trimTrailing");
        Dispatcher.UIThread.RunJobs();
        string result = doc.Document.Text.Replace("\r\n", "\n");
        doc.Document.UndoStack.ClearAll();
        doc.Document.Text = File.ReadAllText(path); // unchanged: closing does not ask
        w.Close();
        return result;
    }

    [AvaloniaTheory]
    [InlineData("a  \nb\n", "a  \nb\n")]       // a hard line break
    [InlineData("a   \nb\n", "a  \nb\n")]      // three spaces are one too: cut to two, not removed
    [InlineData("a     \nb\n", "a  \nb\n")]
    [InlineData("a \nb\n", "a\nb\n")]          // one space is no break
    [InlineData("a  \t\nb\n", "a\nb\n")]       // a tab at the end: no break
    public void InMarkdown_AHardLineBreak_IsCutToTwoSpaces(string text, string expected) =>
        Assert.Equal(expected, Trim("t.md", text));

    [AvaloniaFact]
    public void InOtherFiles_AllTrailingSpacesGo() =>
        Assert.Equal("a\nb\n", Trim("t.txt", "a   \nb\n"));
}
