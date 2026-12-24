using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;
using EelDitor.Core.Search;

namespace EelDitor.App.Tests;

/// <summary>What people do to their files around the editor: delete, lock, rename, change them elsewhere.</summary>
public class UserScenarioTests
{
    private static void Until(Func<bool> done, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    private static void Pump(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    private static (MainWindow W, EditorDocument Doc, string Path) Open(byte[] bytes, string name = "a.txt")
    {
        SettingsStore.UseDirectory(TestDirs.New());
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [path]);
        w.Show();
        Until(() => w.StartupCompleted, 30);
        Pump(100);
        return (w, ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path), path);
    }

    private static (MainWindow W, EditorDocument Doc, string Path) Open(string text, string name = "a.txt") => Open(Encoding.UTF8.GetBytes(text), name);

    /// <summary>Answers every dialog with the button labelled <paramref name="answer"/> (or the last one), noting its text.</summary>
    private sealed class DialogAnswerer : IDisposable
    {
        public readonly List<string> Messages = [];
        public string? Answer;

        public DialogAnswerer(string? answer = null)
        {
            Answer = answer;
            Dialogs.DialogOpened += Opened;
        }

        private void Opened(Window dialog) => Dispatcher.UIThread.Post(() =>
        {
            Messages.Add(string.Join(" | ", dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
            var buttons = dialog.GetVisualDescendants().OfType<Button>().ToList();
            var button = buttons.FirstOrDefault(b => (string?)b.Content == Answer) ?? buttons.Last();
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        });

        public void Dispose() => Dialogs.DialogOpened -= Opened;
    }

    private static bool Save(MainWindow w, EditorDocument doc)
    {
        var saving = w.SaveToAsync(doc, doc.FilePath!);
        Until(() => saving.IsCompleted);
        return saving.IsCompleted && saving.Result;
    }

    [AvaloniaFact]
    public async Task AFileDeletedAndWrittenBackTheSame_IsAsBeforeTheDeletion()
    {
        // A branch switched away and back, or a program saving by deleting and creating: the file came back with
        // the same content and kept the "changed on disk" bar (docs/CODE_REVIEW.md, 7).
        var (w, doc, path) = Open("text\n");
        File.Delete(path);
        await w.CheckDiskStateAsync(doc);
        Assert.Equal(DiskState.Deleted, doc.DiskState);
        File.WriteAllText(path, "text\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        await w.CheckDiskStateAsync(doc);
        Assert.Equal(DiskState.Normal, doc.DiskState);

        // Changed on disk before the deletion, and back with that changed content: still changed.
        doc.Document.Insert(0, "mine ");
        File.WriteAllText(path, "theirs\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
        await w.CheckDiskStateAsync(doc);
        Assert.Equal(DiskState.ChangedOnDisk, doc.DiskState);
        File.Delete(path);
        await w.CheckDiskStateAsync(doc);
        File.WriteAllText(path, "theirs\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(3));
        await w.CheckDiskStateAsync(doc);
        Assert.Equal(DiskState.ChangedOnDisk, doc.DiskState);
        w.Close();
    }

    [AvaloniaFact]
    public void AChangeDuringACheckOfTheFile_IsCheckedWhenItEnds()
    {
        // A second change came while the first was being read: it was dropped, and the document stayed on the older
        // content until the window was activated again (docs/CODE_REVIEW.md, 8).
        var (w, doc, path) = Open("one\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1)); // touched: same content
        using var read = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        bool first = true;
        w.ReadForDiskCheck = p =>
        {
            var bytes = File.ReadAllBytes(p);
            if (first) { first = false; read.Set(); gate.Wait(TimeSpan.FromSeconds(20)); }
            return bytes;
        };
        var checking = w.CheckDiskStateAsync(doc);
        Assert.True(read.Wait(TimeSpan.FromSeconds(20)));
        File.WriteAllText(path, "three\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
        var again = w.CheckDiskStateAsync(doc);       // the watcher's event for the second write
        Assert.True(again.IsCompleted);
        gate.Set();
        // The check asked for meanwhile is part of the running one: done when it is done. (The folder's watcher
        // reports the write too, but only later: waiting for the text would let it hide the bug.)
        Until(() => checking.IsCompleted);
        Assert.Equal("three\n", doc.Document.Text);
        Assert.Equal(DiskState.Normal, doc.DiskState);
        w.Close();
    }

    [AvaloniaFact]
    public async Task AFileDeletedElsewhere_IsWrittenAgainBySave()
    {
        var (w, doc, path) = Open("text\n");
        File.Delete(path);
        await w.CheckDiskStateAsync(doc);
        Assert.Equal(DiskState.Deleted, doc.DiskState);
        doc.Document.Insert(0, "more ");
        Assert.True(Save(w, doc));
        Assert.Equal("more text\n", File.ReadAllText(path));
        Assert.Equal(DiskState.Normal, doc.DiskState);
        Assert.False(doc.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public void AFileWhoseFolderWasDeleted_IsWrittenWithItsFolderAgain()
    {
        var (w, doc, path) = Open("text\n");
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        doc.Document.Insert(0, "more ");
        using (var dialogs = new DialogAnswerer())
        {
            Assert.True(Save(w, doc));
            Assert.Empty(dialogs.Messages);
        }
        Assert.Equal("more text\n", File.ReadAllText(path));
        Assert.False(doc.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public async Task TheSameFileOpenedWithOtherLetterCase_IsTheSameDocument()
    {
        var (w, doc, path) = Open("text\n");
        var again = await w.OpenFileAsync(path.ToUpperInvariant());
        Assert.Same(doc, again);
        var viaDots = await w.OpenFileAsync(Path.Combine(Path.GetDirectoryName(path)!, ".", "..", Path.GetFileName(Path.GetDirectoryName(path)!), "a.txt"));
        Assert.Same(doc, viaDots);
        Assert.Single(((OpenFilesModel)w.DataContext!).Documents);
        w.Close();
    }

    [AvaloniaFact]
    public void AFileLockedByAnotherProgram_IsNotSaved_UntilItIsFree()
    {
        var (w, doc, path) = Open("text\n");
        doc.Document.Insert(0, "more ");
        using (var dialogs = new DialogAnswerer())
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(Save(w, doc));
            Assert.Single(dialogs.Messages);
            Assert.True(doc.IsDirty);
        }
        Assert.True(Save(w, doc));
        Assert.Equal("more text\n", File.ReadAllText(path));
        Assert.False(doc.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public async Task ASaveThatFailed_DoesNotTakeTheSameTextWrittenAgainForAChange()
    {
        var (w, doc, path) = Open("text\n");
        doc.Document.Insert(0, "more ");
        using (new DialogAnswerer())
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(Save(w, doc));
        // Another program writes the file again with the same text (a checkout, a sync).
        File.WriteAllText(path, "text\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        await w.CheckDiskStateAsync(doc);
        Assert.Equal(DiskState.Normal, doc.DiskState); // was ChangedOnDisk: the failed save had taken the unsaved text for the disk's
        Assert.True(doc.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public void ARegexThatTakesTooLong_IsReportedInTheBar_AndChangesNothing()
    {
        string text = new string('x', 40) + "\n";
        var (w, doc, _) = Open(text);
        w.Editor.CaretOffset = 0;
        Press(w, Avalonia.Input.Key.H, Avalonia.Input.RawInputModifiers.Control);
        var bar = w.FindBarControl!;
        Press(w, Avalonia.Input.Key.E, Avalonia.Input.RawInputModifiers.Alt);
        Assert.Equal(EelDitor.Core.Search.SearchMode.Regex, bar.Options.Mode);
        bar.FindText = "(x+x+)+y";
        bar.ReplaceText = "z";
        Press(w, Avalonia.Input.Key.A, Avalonia.Input.RawInputModifiers.Alt); // threw out of the command: the app's "unexpected error"
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(bar.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Loc.T("Find.Timeout"));
        Assert.Equal(text, doc.Document.Text);
        w.Close();
    }

    private static void Press(MainWindow w, Avalonia.Input.Key key, Avalonia.Input.RawInputModifiers modifiers)
    {
        Avalonia.Headless.HeadlessWindowExtensions.KeyPress(w, key, modifiers, Avalonia.Input.PhysicalKey.None, null);
        Avalonia.Headless.HeadlessWindowExtensions.KeyRelease(w, key, modifiers, Avalonia.Input.PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ABomAndMixedLineEndings_AreKeptBySave()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        var (w, doc, path) = Open([.. bom, .. Encoding.UTF8.GetBytes("a\r\nb\nc\r\n")]);
        int b = doc.Document.Text.IndexOf('b');
        doc.Document.Replace(b, 1, "B");
        Assert.True(Save(w, doc));
        Assert.Equal([.. bom, .. Encoding.UTF8.GetBytes("a\r\nB\nc\r\n")], File.ReadAllBytes(path));
        w.Close();
    }

    [AvaloniaFact]
    public async Task UndoAfterAReload_BringsBackTheOldText_AsUnsaved()
    {
        var (w, doc, path) = Open("old\n");
        File.WriteAllText(path, "new\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        await w.CheckDiskStateAsync(doc);
        Until(() => doc.Document.Text == "new\n");
        Assert.False(doc.IsDirty);
        doc.Document.UndoStack.Undo();
        Pump(800);
        Assert.Equal("old\n", doc.Document.Text);
        Assert.True(doc.IsDirty);
        doc.Document.UndoStack.Redo();
        Pump(800);
        Assert.False(doc.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public void TextTypedIntoAFileChangedElsewhere_AsksBeforeWritingOverTheChange()
    {
        var (w, doc, path) = Open("one\n");
        doc.Document.Insert(0, "mine ");
        File.WriteAllText(path, "theirs\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        // Saved before the editor noticed the change (no bar yet).
        using var dialogs = new DialogAnswerer(Loc.T("Button.Cancel"));
        bool saved = Save(w, doc);
        Assert.Equal("theirs\n", File.ReadAllText(path)); // not written over without a word
        Assert.False(saved);
        Assert.Contains(Loc.T("Save.ChangedElsewhere", "a.txt"), Assert.Single(dialogs.Messages));
        Assert.Equal(DiskState.ChangedOnDisk, doc.DiskState); // the bar: reload, compare, merge

        // Announced by the bar, the change was seen: saving now is the user's choice, without a question.
        Assert.True(Save(w, doc));
        Assert.Equal("mine one\n", File.ReadAllText(path));
        Assert.Single(dialogs.Messages);

        // Changed elsewhere again, unnoticed: "Save my version" writes over it.
        doc.Document.Insert(0, "more ");
        File.WriteAllText(path, "theirs again\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
        dialogs.Answer = Loc.T("Save.Mine");
        Assert.True(Save(w, doc));
        Assert.Equal("more mine one\n", File.ReadAllText(path));
        Assert.Equal(2, dialogs.Messages.Count);
        w.Close();
    }

    [AvaloniaFact]
    public async Task RenamingOnlyTheLetterCase_RenamesTheFile()
    {
        var (w, doc, path) = Open("text\n", "notes.txt");
        Assert.True(await w.RenameOpenFileAsync(doc, "Notes.txt"));
        Assert.Equal("Notes.txt", Path.GetFileName(Directory.GetFiles(Path.GetDirectoryName(path)!).Single()));
        Assert.Equal("Notes.txt", doc.FileName);
        w.Close();
    }

    [AvaloniaFact]
    public void AFileOfTheLastSessionDeletedSince_DoesNotStopTheStart()
    {
        var (w, doc, path) = Open("text\n");
        string other = Path.Combine(Path.GetDirectoryName(path)!, "b.txt");
        File.WriteAllText(other, "b\n");
        var opening = w.OpenFileAsync(other);
        Until(() => opening.IsCompleted);
        w.Close(); // the session lists both
        File.Delete(path);

        using var dialogs = new DialogAnswerer();
        var again = new MainWindow(new AppSettings { WindowWidth = 900 }, []);
        again.Show();
        Until(() => again.StartupCompleted, 30);
        Pump(300);
        var docs = ((OpenFilesModel)again.DataContext!).Documents;
        Assert.Contains(docs, d => d.FilePath == other);
        Assert.DoesNotContain(docs, d => d.FilePath == path);
        Assert.Empty(dialogs.Messages);
        again.Close();
    }

    [AvaloniaFact]
    public void LineCommands_AtTheLastLineWithoutALineBreak_KeepTheLinesApart()
    {
        var (w, doc, _) = Open("first\r\nsecond\r\nlast");
        void Caret(string at) => w.Editor.CaretOffset = doc.Document.Text.IndexOf(at, StringComparison.Ordinal) + 1;

        Caret("last");
        w.RunCommand("edit.moveUp");
        Assert.Equal("first\r\nlast\r\nsecond", doc.Document.Text);
        w.RunCommand("edit.moveDown");
        Assert.Equal("first\r\nsecond\r\nlast", doc.Document.Text);

        Caret("last");
        w.RunCommand("edit.duplicate");
        Assert.Equal("first\r\nsecond\r\nlast\r\nlast", doc.Document.Text);

        w.RunCommand("edit.deleteLine");
        Assert.Equal("first\r\nsecond\r\nlast", doc.Document.Text);

        // Several lines selected, the last one included.
        int second = doc.Document.Text.IndexOf("second", StringComparison.Ordinal);
        w.Editor.Select(second, doc.Document.TextLength - second);
        w.RunCommand("edit.moveUp");
        Assert.Equal("second\r\nlast\r\nfirst", doc.Document.Text);
        w.Close();
    }

    [AvaloniaFact]
    public void PastedText_TakesTheLineBreaksOfTheFile()
    {
        var (w, doc, _) = Open("a\r\nb\r\n");
        w.Editor.CaretOffset = 1;
        w.Clipboard!.SetTextAsync("x\ry\nz").GetAwaiter().GetResult();
        w.RunCommand("edit.paste");
        Pump(300);
        Assert.Equal("ax\r\ny\r\nz\r\nb\r\n", doc.Document.Text);
        w.Close();
    }

    [AvaloniaFact]
    public void CtrlSPressedTwiceQuickly_SavesWithoutAnError()
    {
        var (w, doc, path) = Open(string.Concat(Enumerable.Repeat(new string('x', 99) + "\n", 30_000)));
        doc.Document.Insert(0, "first ");
        using var dialogs = new DialogAnswerer();
        w.RunCommand("file.save");
        doc.Document.Insert(0, "second ");
        w.RunCommand("file.save");
        // Read once no save is under way: a read while the file is replaced makes the save fail (as another program's would).
        Until(() => !doc.IsDirty && doc.SaveGate.CurrentCount == 1 && File.ReadAllText(path).StartsWith("second first ", StringComparison.Ordinal), 30);
        Pump(500);
        Assert.Empty(dialogs.Messages);
        Assert.StartsWith("second first ", File.ReadAllText(path));
        Assert.False(doc.IsDirty);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp", SearchOption.AllDirectories));
        w.Close();
    }

    [AvaloniaFact]
    public void SavesStartedWhileOthersAreWriting_WaitForThem_AndTheLastTextIsOnDisk()
    {
        // Two saves at once replaced the file at the same moment, and under load the second failed ("Cannot save the
        // file": the first one held it), found by the double Ctrl+S test in a full run.
        var (w, doc, path) = Open(string.Concat(Enumerable.Repeat(new string('x', 99) + "\n", 30_000)));
        using var dialogs = new DialogAnswerer();
        for (int round = 0; round < 10; round++)
        {
            for (int n = 0; n < 4; n++)
            {
                doc.Document.Insert(0, $"{round}.{n} ");
                w.RunCommand("file.save");
            }
            string expected = doc.Document.Text;
            // Read once no save is under way: a read while the file is replaced makes the save fail.
            Until(() => !doc.IsDirty && doc.SaveGate.CurrentCount == 1 && File.ReadAllText(path) == expected, 30);
        }
        Pump(300);
        Assert.Empty(dialogs.Messages);
        Assert.StartsWith("9.3 9.2 9.1 9.0 8.3 ", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp", SearchOption.AllDirectories));
        w.Close();
    }

    [AvaloniaFact]
    public void AnEmptyFile_GetsWhatIsTyped_WithoutABom()
    {
        var (w, doc, path) = Open([]);
        doc.Document.Insert(0, "zażółć\n");
        Assert.True(Save(w, doc));
        Assert.Equal(Encoding.UTF8.GetBytes("zażółć\n"), File.ReadAllBytes(path));
        w.Close();
    }

    [AvaloniaFact]
    public void ReplaceInFiles_ARegexTimeoutInOneFile_FailsThatFileOnly()
    {
        // The timeout left the loop: the files after it were not changed, and the message said only "Timeout",
        // not which files had already been changed on disk.
        var (w, _, _) = Open("unrelated\n");
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string a = Path.Combine(dir, "a.txt"), b = Path.Combine(dir, "b.txt"), c = Path.Combine(dir, "c.txt");
        File.WriteAllText(a, "x\n");
        File.WriteAllText(b, "x" + new string('a', 40) + "b\n"); // "(a+)+$" backtracks for ever there
        File.WriteAllText(c, "x\n");

        var replacing = w.ReplaceInEachFileAsync([a, b, c], new SearchOptions("x|(a+)+$", Mode: SearchMode.Regex), "Y");
        Until(() => replacing.IsCompleted, 60);
        Assert.Equal((2, 1), replacing.Result);
        Assert.Equal("Y\n", File.ReadAllText(a));
        Assert.Equal("Y\n", File.ReadAllText(c));
        Assert.StartsWith("xaaa", File.ReadAllText(b));
        w.Close();
    }

    [AvaloniaFact]
    public void SaveAsWithOnlyTheCaseChanged_IsARename_WhereTheFileSystemTellsCase()
    {
        // The check was case-insensitive everywhere: on Linux "notes.txt" saved as "Notes.txt" (another file there)
        // was not taken for a rename, and the recent files kept only one of the two.
        SettingsStore.UseDirectory(TestDirs.New());
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "notes.txt"), other = Path.Combine(dir, "Notes.txt");
        File.WriteAllText(path, "text\n");
        var settings = new AppSettings { WindowWidth = 900 };
        var w = new MainWindow(settings, [path]);
        w.Show();
        Until(() => w.StartupCompleted, 30);
        var doc = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path);
        settings.RecentFiles.Clear();
        settings.RecentFiles.Add(path);

        var saving = w.SaveToAsync(doc, other);
        Until(() => saving.IsCompleted);
        Assert.True(saving.Result);
        bool caseSensitive = !OperatingSystem.IsWindows();
        Assert.Equal(caseSensitive ? [other, path] : [path], settings.RecentFiles);
        w.Close();
    }

    [AvaloniaFact]
    public void ANewDocumentSavedAsMarkdown_IsShownAsMarkdown()
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, []);
        w.Show();
        Until(() => w.StartupCompleted, 30);
        var doc = ((OpenFilesModel)w.DataContext!).Active!;
        doc.Document.Insert(0, "# Title\n\nSome **bold** text.\n");
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        var saving = w.SaveToAsync(doc, Path.Combine(dir, "notes.md"));
        Until(() => saving.IsCompleted);
        Assert.True(saving.Result);
        Assert.True(doc.IsMarkdown);
        Assert.NotNull(w.MarkdownViewForTests);
        w.Close();
    }
}
