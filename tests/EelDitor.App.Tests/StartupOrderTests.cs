using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;
using Xunit.Abstractions;

namespace EelDitor.App.Tests;

/// <summary>A file opened from Explorer while the last session has many files.</summary>
public class StartupOrderTests(ITestOutputHelper output)
{
    private static void Pump(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    /// <summary>A saved session of <paramref name="count"/> files in a few folders; returns their paths.</summary>
    private static List<string> SessionOf(int count)
    {
        string dir = TestDirs.New();
        var paths = new List<string>();
        for (int i = 0; i < count; i++)
        {
            string folder = Path.Combine(dir, "folder" + i % 8);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"file{i}.md");
            File.WriteAllText(path, string.Join("\n", Enumerable.Range(1, 400).Select(n => $"Line {n} of file {i}, with some **text**.")));
            paths.Add(path);
        }
        SettingsStore.UseDirectory(TestDirs.New());
        var first = new MainWindow(new AppSettings(), [.. paths]);
        first.Show();
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!first.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Pump(1500); // the session is saved after a second
        first.Close();
        Pump(100);
        return paths;
    }

    [AvaloniaFact]
    public void AFileFromExplorer_IsShownBeforeTheLastSessionIsRead()
    {
        var session = SessionOf(40);
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, "new.txt");
        File.WriteAllText(target, "the file the user wants");

        var clock = Stopwatch.StartNew();
        var w = new MainWindow(new AppSettings(), [target]);
        var model = (OpenFilesModel)w.DataContext!;
        int readWhenShown = -1;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OpenFilesModel.Active) && readWhenShown < 0 && model.Active?.FilePath == target)
                readWhenShown = model.Documents.Count;
        };
        w.Show();
        long shown = -1;
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!w.StartupCompleted && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            if (shown < 0 && ((OpenFilesModel)w.DataContext!).Active?.FilePath == target)
                shown = clock.ElapsedMilliseconds;
            Thread.Sleep(1);
        }
        long all = clock.ElapsedMilliseconds;
        Pump(50);
        output.WriteLine($"target shown after {shown} ms, session read after {all} ms");

        var docs = ((OpenFilesModel)w.DataContext!).Documents;
        Assert.True(shown >= 0, "the file was not shown during the start");
        Assert.Equal(1, readWhenShown); // shown before any file of the session was read
        Assert.Equal(target, ((OpenFilesModel)w.DataContext!).Active?.FilePath);
        Assert.Equal(session.Count + 1, docs.Count(d => d.FilePath is not null));
        // Opened last: first in the list by Recent.
        Assert.Equal(target, docs[^1].FilePath);
        w.Close();
    }
}
