using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using EelDitor.App.Documents;
using EelDitor.App.Editor;
using EelDitor.App.Services;
using EelDitor.App.Views;
using EelDitor.Markdown;

namespace EelDitor.App.Tests;

/// <summary>
/// Lines too long to lay out at once: only their beginning is drawn, and long lines are not coloured (see
/// <see cref="LongLines"/>). A 600 KB line of letters froze the window for minutes with word wrap, a key press in a line
/// of a million characters took seconds, and a hundred coloured lines of 18 000 characters froze it for over a minute.
/// </summary>
public class LongLineTests
{
    private static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    private static (MainWindow W, EditorDocument Doc) Open(string name, string text, bool wrap = true)
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 1200, WordWrap = wrap }, [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Settle(w);
        return (w, ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path));
    }

    private static void Settle(MainWindow w)
    {
        for (int i = 0; i < 30; i++)
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Thread.Sleep(10);
        }
    }

    private static VisualLine Visual(TextEditor editor, int lineNumber) =>
        editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(lineNumber));

    /// <summary>The mark that stands for the part of the line not drawn, or null.</summary>
    private static FormattedTextElement? Cut(TextEditor editor, int lineNumber) =>
        Visual(editor, lineNumber).Elements.LastOrDefault() as FormattedTextElement;

    private static IBrush? Foreground(TextEditor editor, int lineNumber, int column) =>
        Visual(editor, lineNumber).Elements.First(e => e.RelativeTextOffset <= column && column < e.RelativeTextOffset + e.DocumentLength)
            .TextRunProperties.ForegroundBrush;

    private static void Eventually(MainWindow w, Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!done() && DateTime.UtcNow < until) Settle(w);
        Assert.True(done());
    }

    [AvaloniaFact]
    public void ALongLine_IsDrawnOnlyToItsShownLength_AndTheTextStaysWhole()
    {
        string longLine = Rep("abc ", 6250); // 25 000 characters
        string text = "first\n" + longLine + "\nlast\n";
        var (w, doc) = Open("long.txt", text);

        var cut = Cut(w.Editor, 2);
        Assert.NotNull(cut);
        Assert.Equal(longLine.Length - LongLines.ShownLength, cut.DocumentLength);
        Assert.Equal(LongLines.ShownLength, cut.RelativeTextOffset);
        Assert.True(Visual(w.Editor, 2).VisualLength < LongLines.ShownLength + 10);
        Assert.Null(Cut(w.Editor, 1));
        Assert.Null(Cut(w.Editor, 3));

        // Display only: the text is whole, and typing at the end of the line goes into the document.
        Assert.Equal(text, doc.Document.Text);
        w.Editor.CaretOffset = doc.Document.GetLineByNumber(2).EndOffset;
        w.Editor.TextArea.PerformTextInput("Z");
        Settle(w);
        Assert.EndsWith("abc Z", doc.Document.GetText(doc.Document.GetLineByNumber(2)));
        Assert.Equal(longLine.Length + 1 - LongLines.ShownLength, Cut(w.Editor, 2)!.DocumentLength);

        // A line exactly as long as the shown length is drawn whole.
        doc.Document.Replace(doc.Document.GetLineByNumber(2), new string('x', LongLines.ShownLength));
        Settle(w);
        Assert.Null(Cut(w.Editor, 2));
        doc.Document.UndoStack.MarkAsOriginalFile();
        w.Close();
    }

    [AvaloniaFact]
    public void ALongLine_IsCutInTheComparison_InTheWordView_AndInTheSecondPane()
    {
        string longLine = Rep("abc ", 6250);
        var (w, doc) = Open("long.txt", "first\n" + longLine + "\n");
        w.OpenDiff("HEAD", "first\n" + longLine.Replace("abc", "abd") + "\n", "working", doc.Document, true, doc.FilePath);
        Settle(w);
        var diff = w.CurrentDiffView!;
        Assert.NotNull(Cut(diff.LeftEditor, 2));
        Assert.NotNull(Cut(diff.RightEditor, 2));
        w.RunCommand("diff.words");
        Settle(w);
        Assert.Contains(Enumerable.Range(1, diff.WordsEditor.Document.LineCount), n => Cut(diff.WordsEditor, n) is not null);
        w.CloseDiff();
        Settle(w);

        w.RunCommand("view.secondary");
        Settle(w);
        Assert.NotNull(Cut(w.SecondaryEditor!, 2));
        w.Close();
    }

    [AvaloniaFact]
    public void ALongLineOfMarkdown_KeepsItsMarkup_UpToTheCut()
    {
        // The Markdown view builds the elements of long lines itself (LongLineGenerators): only of the drawn part.
        // 11 660 characters; fewer than MarkdownView.MaxPiecesShown pieces of markup, so they are not shown as written.
        string longLine = Rep("**b** " + Rep("word ", 20), 110);
        var (w, _) = Open("long.md", longLine + "\n");
        var visual = Visual(w.Editor, 1);
        Assert.IsType<FormattedTextElement>(visual.Elements[^1]);
        Assert.Equal(LongLines.ShownLength, visual.Elements[^1].RelativeTextOffset);
        // The markers before the cut are hidden (elements of their own), so the line has many elements before it.
        Assert.True(visual.Elements.Count > 100);
        w.Close();
    }

    [AvaloniaFact]
    public void ACsvFileOfTooManyColumns_IsShownAsText_AndTheBarSaysWhy()
    {
        // 50 000 columns took minutes to open as a grid; as text, its lines are cut like any long line.
        string header = string.Join(",", Enumerable.Range(0, 6000));
        var (w, _) = Open("wide.csv", "a,b\n1,2\n" + header + "\n" + Rep("x,", 5999) + "x\n");
        Assert.Equal(Loc.T("Csv.TooWide", 3, 6000.ToString("N0"), CsvDocument.MaxColumns.ToString("N0")), w.InfoBarText.Text);
        Assert.NotNull(Cut(w.Editor, 3));
        Assert.DoesNotContain(Visual(w.Editor, 1).Elements, e => e.GetType().Name == "TableRowElement");
        w.Close();
    }

    [AvaloniaFact]
    public void ALongLine_IsNotColoured_TheOtherLinesAre_AlsoWhenItIsPasted()
    {
        string longJson = "[" + Rep("{\"a\":1,\"b\":\"x\"},", 300) + "0]"; // 4 800 characters: coloured files may have it
        Assert.True(longJson.Length is > LongLines.LineColouringLimit and < LongLines.ColouringLimit);
        var (w, doc) = Open("data.json", "{\"key\": 12345}\n" + longJson + "\n");
        Assert.Equal("JSON", doc.SyntaxName, ignoreCase: true);
        Eventually(w, () => !Equals(Foreground(w.Editor, 1, 2), Foreground(w.Editor, 1, 9)));
        Assert.Single(Visual(w.Editor, 2).Elements.Select(e => e.TextRunProperties.ForegroundBrush).Distinct());

        // A line made long by pasting is not coloured either (the file was checked only when it was opened).
        string pasted = "[" + Rep("{\"a\":1,\"b\":\"x\"},", 2000) + "0]";
        doc.Document.Insert(doc.Document.TextLength, pasted + "\n");
        Settle(w);
        var visual = Visual(w.Editor, 3);
        Assert.IsType<FormattedTextElement>(visual.Elements[^1]);
        Assert.Single(visual.Elements.Take(visual.Elements.Count - 1).Select(e => e.TextRunProperties.ForegroundBrush).Distinct());
        Assert.True(visual.Elements.Count <= 3, visual.Elements.Count.ToString());
        Assert.NotEqual(Foreground(w.Editor, 1, 2), Foreground(w.Editor, 1, 9));
        doc.Document.UndoStack.MarkAsOriginalFile();
        w.Close();
    }
}
