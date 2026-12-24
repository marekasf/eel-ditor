using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;
using EelDitor.Core.Search;

namespace EelDitor.App.Tests;

/// <summary>
/// Going from match to match (Enter, F3, Ctrl+F3, F4) with Polish letters, emoji and every line break, in a large
/// file and in a very long line, through the results of open files and of files in other encodings.
/// </summary>
public class SearchNavigationTests
{
    private static MainWindow Open(AppSettings settings, params string[] files)
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(settings, files);
        w.Show();
        Until(() => w.StartupCompleted);
        return w;
    }

    private static EditorDocument New(MainWindow w, string text)
    {
        w.NewDocument();
        var doc = Files(w).Documents.Last();
        w.Activate(doc);
        doc.Document.Text = text;
        w.Editor.CaretOffset = 0;
        return doc;
    }

    private static OpenFilesModel Files(MainWindow w) => (OpenFilesModel)w.DataContext!;

    private static void Until(Func<bool> done, int seconds = 30)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Assert.True(done(), "timed out");
    }

    private static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        w.KeyRelease(key, mods, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Draws frames: errors of the search marks (or of the long-line elements) show only then.</summary>
    private static void Frames(int n = 2)
    {
        for (int i = 0; i < n; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Runs a test body and fails on any exception the dispatcher swallowed meanwhile (in layout or drawing).</summary>
    private static void NoErrors(Action body)
    {
        var errors = new List<Exception>();
        DispatcherUnhandledExceptionEventHandler handler = (_, e) => { errors.Add(e.Exception); e.Handled = true; };
        Dispatcher.UIThread.UnhandledException += handler;
        try { body(); }
        finally { Dispatcher.UIThread.UnhandledException -= handler; }
        Assert.Empty(errors);
    }

    private static List<int> AllIndexes(string text, string word)
    {
        var found = new List<int>();
        for (int i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.OrdinalIgnoreCase))
            found.Add(i);
        return found;
    }

    [AvaloniaFact]
    public void EnterAndF3_GoThroughEveryMatchInOrder_AndWrapAround_WhileTheCountFollows() => NoErrors(() =>
    {
        const string text = "Żółw\r\nżółw i ŻÓŁW\rżółwik\n😀 żółw\r\nkoniec";
        var w = Open(new AppSettings());
        New(w, text);
        var at = AllIndexes(text, "żółw");
        Assert.Equal(5, at.Count);

        Press(w, Key.F, RawInputModifiers.Control);
        var bar = w.FindBarControl!;
        bar.FindText = "żółw";
        Dispatcher.UIThread.RunJobs();
        void Expect(int n)
        {
            Frames();
            Assert.Equal(at[n], w.Editor.SelectionStart);
            Assert.Equal(text.Substring(at[n], 4), w.Editor.SelectedText);
            Assert.Equal(Loc.T("Find.Position", n + 1, "5"), bar.StatusText);
        }
        Expect(0);
        for (int n = 1; n < 5; n++) { Press(w, Key.Enter); Expect(n); }
        Press(w, Key.Enter); Expect(0);                              // wraps to the first
        Press(w, Key.Enter, RawInputModifiers.Shift); Expect(4);     // and back to the last

        // Whole word: "żółwik" is left out; the bar's count says so.
        Press(w, Key.W, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        Press(w, Key.Enter);
        Assert.Equal(at[0], w.Editor.SelectionStart);
        Assert.Equal(Loc.T("Find.Position", 1, "4"), bar.StatusText);
        for (int i = 0; i < 3; i++) Press(w, Key.Enter);
        Assert.Equal(at[4], w.Editor.SelectionStart);                 // past "żółwik"

        // With the bar closed, F3 and Shift+F3 go on with the same search.
        Press(w, Key.Escape);
        Press(w, Key.F3);
        Assert.Equal(at[0], w.Editor.SelectionStart);
        Press(w, Key.F3, RawInputModifiers.Shift);
        Assert.Equal(at[4], w.Editor.SelectionStart);
        Press(w, Key.F3, RawInputModifiers.Shift);
        Assert.Equal(at[2], w.Editor.SelectionStart);
        w.Close();
    });

    [AvaloniaFact]
    public void CtrlF3_FindsTheWordAtTheCaret_WithItsPolishLetters_InItsOwnCase()
    {
        var w = Open(new AppSettings());
        New(w, "zażółć x Zażółć zażółćmy zażółć");
        w.Editor.CaretOffset = 3;
        // The word is "zażółć" (its Polish letters are letters); "Zażółć" is passed over, the start of "zażółćmy" is not.
        Press(w, Key.F3, RawInputModifiers.Control);
        Assert.Equal((16, "zażółć"), (w.Editor.SelectionStart, w.Editor.SelectedText));
        Press(w, Key.F3, RawInputModifiers.Control);
        Assert.Equal(25, w.Editor.SelectionStart);
        Press(w, Key.F3, RawInputModifiers.Control);
        Assert.Equal(0, w.Editor.SelectionStart);
        Press(w, Key.F3, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(25, w.Editor.SelectionStart);
        w.Close();
    }

    [AvaloniaFact]
    public void ALargeFile_IsSearchedAsYouType_AndF3_F4_MoveThroughIt_Quickly() => NoErrors(() =>
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "Environment.xml");
        var sb = new StringBuilder("<Environment>\r\n");
        for (int i = 0; i < 70_000; i++) sb.Append("  <Module Name=\"m").Append(i).Append("\" inc=\"").Append(i % 7).Append("\" path=\"C:\\x\\[y]\\(z).dll\"/>\r\n");
        sb.Append("  <Note text=\"Żółw\"/>\r\n").Append("</Environment>\r\n");
        File.WriteAllText(path, sb.ToString());
        var settings = new AppSettings { LargeFileThresholdMb = 1 };
        var w = Open(settings, path);
        Until(() => Files(w).FindByPath(path) is { } d && ReferenceEquals(Files(w).Active, d) && d.Document.TextLength > 0);
        var doc = Files(w).FindByPath(path)!;
        Assert.True(doc.IsLarge);
        Frames(3);

        var clock = Stopwatch.StartNew();
        w.RunCommand("search.find");
        var bar = w.FindBarControl!;
        bar.FindText = "inc=";
        Frames();
        Assert.Equal(2, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        Assert.Equal(Loc.T("Find.Position", 1, TextSearch.MaxHitsPerFile + "+"), bar.StatusText);

        // A word typed letter by letter: the last one is found at the end of the file.
        foreach (string typed in new[] { "ż", "żó", "żół", "żółw" }) { bar.FindText = typed; Frames(1); }
        Assert.Equal(70_002, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        Assert.Equal("Żółw", w.Editor.SelectedText);
        Assert.Equal(Loc.T("Find.Position", 1, "1"), bar.StatusText);

        // Brackets, backslashes and parentheses are found as written.
        bar.FindText = @"\[y]\(z)";
        Frames();
        Assert.Equal(@"\[y]\(z)", w.Editor.SelectedText);

        // F3 from match to match, then from the end of the file round to its start.
        bar.FindText = "inc=";
        Press(w, Key.Escape);
        w.Editor.CaretOffset = 0;
        for (int i = 0; i < 30; i++) { Press(w, Key.F3); Frames(1); }
        Assert.Equal(31, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        w.Editor.CaretOffset = doc.Document.TextLength;
        Press(w, Key.F3);
        Assert.Equal(2, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        Press(w, Key.F3, RawInputModifiers.Shift);
        Assert.Equal(70_001, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);

        // Find all stops at the limit; F4 goes through the results from the first.
        w.RunCommand("search.find");
        bar.HandleKey(new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Alt });
        Frames(3);
        Assert.Equal(TextSearch.MaxHitsPerFile, w.ResultsControl!.Current!.HitCount);
        for (int i = 0; i < 3; i++) { w.RunCommand("search.nextResult"); Frames(1); }
        Assert.Equal(4, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        w.RunCommand("search.prevResult");
        Frames(1);
        Assert.Equal(3, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        Assert.Equal("inc=", w.Editor.SelectedText);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"{clock.Elapsed}");
        w.Close();
    });

    [AvaloniaFact]
    public void MatchesFarIntoAVeryLongLine_AreSelected_AndDrawn_WithAndWithoutWrapping() => NoErrors(() =>
    {
        // Only the first 10 000 characters of a line are drawn; matches past them are still found and selected.
        string text = "{\"k\":\"" + new string('x', 150_000) + "NEEDLE" + new string('y', 150_000) + "needle\"}\nNEEDLE end";
        var at = AllIndexes(text, "needle");
        Assert.Equal(3, at.Count);
        var w = Open(new AppSettings());
        var doc = New(w, text);
        Frames(3);
        foreach (bool wrap in new[] { false, true })
        {
            w.Editor.WordWrap = wrap;
            Frames(2);
            w.Editor.Select(0, 0);
            w.RunCommand("search.find");
            var bar = w.FindBarControl!;
            bar.FindText = "";
            bar.FindText = "needle";
            Frames(2);
            Assert.Equal(at[0], w.Editor.SelectionStart);
            Assert.Equal(Loc.T("Find.Position", 1, "3"), bar.StatusText);
            Press(w, Key.Enter); Frames(2);
            Assert.Equal((at[1], "needle"), (w.Editor.SelectionStart, w.Editor.SelectedText));
            Press(w, Key.Enter); Frames(2);
            Assert.Equal(at[2], w.Editor.SelectionStart);
            Press(w, Key.Enter, RawInputModifiers.Shift); Frames(2);
            Assert.Equal(at[1], w.Editor.SelectionStart);

            // Find all and F4: each result selects its match, the long line's too.
            bar.HandleKey(new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Alt });
            Frames(2);
            var hits = w.ResultsControl!.Current!.Rows.Where(r => r.Hit is not null).Select(r => r.Hit!).ToList();
            Assert.Equal([(1, at[0] + 1), (1, at[1] + 1), (2, 1)], hits.Select(h => (h.Line, h.Column)));
            Assert.All(hits, h => Assert.Equal("needle", h.LineText.Substring(h.LineMatchStart, h.LineMatchLength), ignoreCase: true));
            foreach (int expected in at)
            {
                w.RunCommand("search.nextResult");
                Frames(2);
                Assert.Equal((expected, 6), (w.Editor.SelectionStart, w.Editor.SelectionLength));
            }
            Press(w, Key.Escape);
        }
        Assert.Equal(text, doc.Document.Text);
        w.Close();
    });

    [AvaloniaFact]
    public void FindAllInOpenFiles_ThenF4AndShiftF4_WalkThroughEveryFile_AndWrapAround() => NoErrors(() =>
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string a = Path.Combine(dir, "a.xml"), b = Path.Combine(dir, "b.xml");
        File.WriteAllText(a, "<a inc=\"1\"/>\r\n<a\tinc=\"2\"/>\r\n");
        File.WriteAllText(b, "<b inc=\"3\"/>\n");
        var w = Open(new AppSettings(), a, b);
        Until(() => Files(w).FindByPath(a) is not null && Files(w).FindByPath(b) is not null);
        var untitled = New(w, "x\n\ty inc=\"4\"");
        w.RunCommand("search.find");
        var bar = w.FindBarControl!;
        bar.FindText = "inc=";
        bar.Scope = SearchScope.OpenDocuments;
        bar.HandleKey(new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Alt });
        Frames(2);
        var set = w.ResultsControl!.Current!;
        Assert.Equal(4, set.HitCount);
        Assert.Equal(3, set.Rows.Count(r => r.FileHeader is not null));
        var hits = set.Rows.Where(r => r.Hit is not null).Select(r => r.Hit!).ToList();

        EditorDocument DocOf(SearchHit h) => h.DocumentKey as EditorDocument ?? Files(w).FindByPath(h.FilePath!)!;
        void At(SearchHit h)
        {
            Until(() => ReferenceEquals(Files(w).Active, DocOf(h)));
            Frames(1);
            var line = w.Editor.Document.GetLineByNumber(h.Line);
            Assert.Equal(line.Offset + h.Column - 1, w.Editor.SelectionStart);
            Assert.Equal("inc=", w.Editor.SelectedText);
        }
        foreach (var h in hits) { w.RunCommand("search.nextResult"); At(h); }
        EditorDocument docA = Files(w).FindByPath(a)!, docB = Files(w).FindByPath(b)!;
        Assert.Equal([docA, docA, docB, untitled], hits.Select(DocOf).ToList());
        w.RunCommand("search.nextResult"); At(hits[0]);              // wraps to the first
        w.RunCommand("search.prevResult"); At(hits[^1]);             // and back to the last
        w.RunCommand("search.prevResult"); At(hits[^2]);
        w.Close();
    });

    [AvaloniaFact]
    public void FindInFiles_FindsAWordInEveryEncoding_AndAResultOpensItsFileAtTheWord() => NoErrors(() =>
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        EelDitor.Core.Text.TextEncoding.EnsureInitialized();
        const string text = "Pierwsza linia.\r\nZażółć gęślą jaźń, żółw i żółwik.\r\n";
        File.WriteAllText(Path.Combine(dir, "utf8.txt"), text, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "utf16.txt"), text, Encoding.Unicode);
        File.WriteAllBytes(Path.Combine(dir, "cp1250.txt"), Encoding.GetEncoding(1250).GetBytes(string.Concat(Enumerable.Repeat(text, 10))));
        var w = Open(new AppSettings());
        w.RunCommand("search.findInFiles");
        Dispatcher.UIThread.RunJobs();
        var dlg = w.OwnedWindows.OfType<FindWindow>().Single();
        dlg.FindText = "ŻÓŁW";
        dlg.Scope = FilesScope.Folder;
        dlg.Directory = dir;
        dlg.GetVisualDescendants().OfType<CheckBox>().Single(c => (string?)c.Content == Loc.T("Find.WholeWord")).IsChecked = true;
        dlg.GetVisualDescendants().OfType<Button>().Single(b => (string?)b.Content == Loc.T("Find.FindAll"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Until(() => w.ResultsControl?.Current?.Summary is not null);
        var set = w.ResultsControl!.Current!;
        Assert.Equal(12, set.HitCount);
        Assert.Equal(3, set.Rows.Count(r => r.FileHeader is not null));

        // The first result of each file opens it with the word selected (its text decoded as it was searched).
        foreach (string name in new[] { "cp1250.txt", "utf16.txt", "utf8.txt" })
        {
            var hit = set.Rows.First(r => r.Hit?.FilePath is { } p && Path.GetFileName(p) == name).Hit!;
            Assert.Equal((2, 20), (hit.Line, hit.Column));
            _ = w.GoToHitAsync(hit);
            Until(() => Files(w).Active?.FilePath == hit.FilePath && w.Editor.SelectedText == "żółw");
            Assert.Equal(2, w.Editor.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
        }
        dlg.Close();
        w.Close();
    });

    [AvaloniaFact]
    public void ReplaceAllInTheBar_TakesSpecialCharactersAsWrittenOrAsEscapes_OneUndoStepEach()
    {
        const string original = "a.b a.b\nab a*b";
        var w = Open(new AppSettings());
        var doc = New(w, original);
        Press(w, Key.H, RawInputModifiers.Control);
        var bar = w.FindBarControl!;
        Assert.True(bar.ReplaceVisible);

        void ReplaceAll(string find, string replacement, string expected)
        {
            bar.FindText = find;
            bar.ReplaceText = replacement;
            Dispatcher.UIThread.RunJobs();
            Press(w, Key.A, RawInputModifiers.Alt);
            Assert.Equal(expected, doc.Document.Text);
            doc.Document.UndoStack.Undo();
            Assert.Equal(original, doc.Document.Text);
        }
        ReplaceAll("a.b", @"$1\t", @"$1\t $1\t" + "\nab a*b");       // Normal: all as written, "ab" left alone
        ReplaceAll("*", "$$", "a.b a.b\nab a$$b");
        Press(w, Key.X, RawInputModifiers.Alt);                       // Extended
        ReplaceAll(@"\n", @"\t", "a.b a.b\tab a*b");
        ReplaceAll(@"b\na", @"\\", "a.b a.\\b a*b");
        Press(w, Key.E, RawInputModifiers.Alt);                       // Regex
        ReplaceAll(@"(a)\.(b)", "$2.$1", "b.a b.a\nab a*b");
        ReplaceAll(@"a.b", "X", "X X\nab X");
        ReplaceAll(@"^a", @"\t", "\t.b a.b\n\tb a*b");
        w.Close();
    }
}
