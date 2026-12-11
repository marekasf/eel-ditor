using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>The keyboard in the read-only secondary pane: its keys act on what it shows, never on the main editor out of sight.</summary>
public class SecondaryPaneKeysTests
{
    private static void Pump(int ms = 100)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    private static (MainWindow W, EditorDocument Main, EditorDocument Shown) Open()
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string a = Path.Combine(dir, "a.txt"), b = Path.Combine(dir, "b.txt");
        File.WriteAllText(a, "alpha line\nsecond alpha\n");
        File.WriteAllText(b, "beta line\nsecond beta\n");
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 1200 }, [b, a]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        var docs = ((OpenFilesModel)w.DataContext!).Documents;
        var main = docs.Single(d => d.FilePath == a);
        var shown = docs.Single(d => d.FilePath == b);
        w.Activate(main);
        w.OpenSecondaryPane(shown);
        Pump();
        w.SecondaryEditor!.TextArea.Focus();
        w.SecondaryEditor.Select(0, 4); // "beta"
        Pump();
        return (w, main, shown);
    }

    [AvaloniaFact]
    public void KeysInTheSecondaryPane_ActOnIt_NeverOnTheMainEditorOutOfSight()
    {
        var (w, main, _) = Open();
        string mainText = main.Document.Text;
        w.Editor.CaretOffset = 0;

        // Copy and select all: what the pane shows.
        w.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, "c");
        Pump();
        Assert.Equal("beta", w.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult());
        w.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
        Pump();
        Assert.Equal(w.SecondaryEditor!.Document.TextLength, w.SecondaryEditor.SelectionLength);
        Assert.Equal(0, w.Editor.SelectionLength);

        // Editing keys: nothing happens to the main document (it used to: a line duplicated, commented).
        foreach (var (key, physical) in new[] { (Key.D, PhysicalKey.D), (Key.Q, PhysicalKey.Q), (Key.L, PhysicalKey.L) })
        {
            w.KeyPress(key, RawInputModifiers.Control, physical, null);
            Pump();
            Assert.Equal(mainText, main.Document.Text);
        }
        Assert.False(w.CommandCanExecute("edit.duplicate"));

        // Undo: refused in the pane, not done to the main document.
        main.Document.Insert(0, "X");
        w.SecondaryEditor.TextArea.Focus();
        w.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
        Pump();
        Assert.StartsWith("X", main.Document.Text);

        // Back in the main editor, everything works as before.
        w.Editor.TextArea.Focus();
        Pump();
        Assert.True(w.CommandCanExecute("edit.duplicate"));
        w.Close();
    }

    [AvaloniaFact]
    public void SwappingThePanes_TakesThePanesSelection_NotAnOldOneOfTheDocument()
    {
        var (w, main, shown) = Open();
        // An old selection of the shown document, from when it was last in the main editor.
        w.Activate(shown);
        w.Editor.Select(5, 4); // "line"
        w.Activate(main);
        w.SecondaryEditor!.TextArea.Focus();
        w.SecondaryEditor.Select(0, 4); // "beta"
        Pump();

        w.RunCommand("view.swapPanes");
        Pump(300);

        Assert.Same(shown, ((OpenFilesModel)w.DataContext!).Active);
        Assert.Equal("beta", w.Editor.SelectedText);
        Assert.Equal(4, w.Editor.CaretOffset);
        w.Close();
    }
}
