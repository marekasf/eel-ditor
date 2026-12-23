using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>Highlighting when the editor goes from one kind of file to another.</summary>
public class SyntaxSwitchTests
{
    private static IBrush? Foreground(MainWindow w, int lineNumber, string word)
    {
        var doc = w.Editor.Document;
        var line = doc.GetLineByNumber(lineNumber);
        int column = doc.GetText(line).IndexOf(word, StringComparison.Ordinal);
        Assert.True(column >= 0);
        var visual = w.Editor.TextArea.TextView.GetOrConstructVisualLine(line);
        return visual.Elements.First(e => e.RelativeTextOffset <= column && column < e.RelativeTextOffset + e.DocumentLength)
            .TextRunProperties.ForegroundBrush;
    }

    private static void Settle(MainWindow w)
    {
        // TextMate tokenizes on a worker and colours the lines when it is done.
        for (int i = 0; i < 30; i++)
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Thread.Sleep(10);
        }
    }

    [AvaloniaFact]
    public void Markdown_AfterPython_HasNoPythonKeywordsColoured()
    {
        // "for" and "and" in a Markdown file were coloured as Python keywords after a Python file was shown.
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string py = Path.Combine(dir, "script.py"), md = Path.Combine(dir, "notes.md");
        File.WriteAllText(py, "for item in items and others:\n    pass\n");
        File.WriteAllText(md, "Words for you and me.\n\nPlain words for all and sundry.\n");
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 1200 }, [py, md]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        var docs = ((OpenFilesModel)w.DataContext!).Documents;
        var pyDoc = docs.Single(d => d.FilePath == py);
        var mdDoc = docs.Single(d => d.FilePath == md);

        w.Activate(pyDoc);
        Settle(w);
        Assert.NotEqual(Foreground(w, 1, "item"), Foreground(w, 1, "for")); // Python is highlighted

        w.Activate(mdDoc);
        Settle(w);
        foreach (int line in new[] { 1, 3 })
        {
            var plain = Foreground(w, line, line == 1 ? "Words" : "Plain");
            Assert.Equal(plain, Foreground(w, line, "for"));
            Assert.Equal(plain, Foreground(w, line, "and"));
        }
        w.Close();
    }

    private static IBrush? Foreground(AvaloniaEdit.TextEditor editor, int lineNumber, string word)
    {
        var doc = editor.Document;
        var line = doc.GetLineByNumber(lineNumber);
        int column = doc.GetText(line).IndexOf(word, StringComparison.Ordinal);
        Assert.True(column >= 0);
        var visual = editor.TextArea.TextView.GetOrConstructVisualLine(line);
        return visual.Elements.First(e => e.RelativeTextOffset <= column && column < e.RelativeTextOffset + e.DocumentLength)
            .TextRunProperties.ForegroundBrush;
    }

    /// <summary>Until <paramref name="done"/> (colouring a long line on the worker takes a while), at most 15 seconds.</summary>
    private static void Eventually(MainWindow w, Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!done() && DateTime.UtcNow < until) Settle(w);
        Assert.True(done());
    }

    [AvaloniaFact]
    public void AFileWithALineTooLongToColour_IsShownAndComparedAsPlainText()
    {
        // The comparison of a one-line JSON file of 1.9 MB froze the window for tens of seconds: the colouring cut its
        // line into a piece per token, and the editor laid them all out at once (user's report).
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string json = Path.Combine(dir, "data.json");
        string longLine = "[" + string.Join(",", Enumerable.Range(0, 2_000).Select(i => $"{{\"n\":{i}}}")) + "]";
        Assert.True(longLine.Length > 20_000);
        string text = "{\"key\": 12345}\n" + longLine + "\n";
        File.WriteAllText(json, text);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 1200 }, [json]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        var doc = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == json);
        Settle(w);
        Assert.Equal(Foreground(w, 1, "key"), Foreground(w, 1, "12345"));
        Assert.Equal(Loc.T("Syntax.PlainText"), doc.SyntaxName);

        // Chosen with "Display as", it is coloured all the same.
        w.SetSyntax(doc, "json");
        Eventually(w, () => !Equals(Foreground(w, 1, "key"), Foreground(w, 1, "12345")));

        // The comparison of it: plain text on both sides; of a short JSON file: coloured.
        w.OpenDiff("HEAD", text.Replace("12345", "54321"), "working", doc.Document, true, json);
        Settle(w);
        var diff = w.CurrentDiffView!;
        Assert.Equal(Foreground(diff.LeftEditor, 1, "key"), Foreground(diff.LeftEditor, 1, "54321"));
        Assert.Equal(Foreground(diff.RightEditor, 1, "key"), Foreground(diff.RightEditor, 1, "12345"));
        w.CloseDiff();
        w.OpenDiff("HEAD", "{\"key\": 54321}\n", "working", new AvaloniaEdit.Document.TextDocument("{\"key\": 12345}\n"), false, json);
        Eventually(w, () => !Equals(Foreground(w.CurrentDiffView!.LeftEditor, 1, "key"), Foreground(w.CurrentDiffView!.LeftEditor, 1, "54321")));
        w.CloseDiff();
        doc.Document.UndoStack.MarkAsOriginalFile();
        w.Close();
    }

    [AvaloniaTheory]
    [InlineData(EditorDocument.MarkdownSyntax)]
    [InlineData(EditorDocument.PlainTextSyntax)]
    public void APythonFile_DisplayedAsAnotherSyntax_LosesItsPythonColours(string syntax)
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string py = Path.Combine(dir, "script.py");
        File.WriteAllText(py, "Words for you and me\n");
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 1200 }, [py]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        var doc = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == py);
        Settle(w);
        Assert.NotEqual(Foreground(w, 1, "Words"), Foreground(w, 1, "for"));

        w.SetSyntax(doc, syntax);
        Settle(w);
        Assert.Equal(Foreground(w, 1, "Words"), Foreground(w, 1, "for"));
        Assert.Equal(Foreground(w, 1, "Words"), Foreground(w, 1, "and"));
        w.Close();
    }
}
