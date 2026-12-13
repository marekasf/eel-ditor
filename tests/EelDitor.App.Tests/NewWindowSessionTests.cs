using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>A --new-window window beside the main one neither reads nor writes the session (docs/CODE_REVIEW.md, 5).</summary>
public class NewWindowSessionTests
{
    private static void Until(Func<bool> done, int seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    /// <summary>Holds the main window's mutex on a thread of its own (a mutex belongs to the thread that took it).</summary>
    private sealed class MainWindowStandIn : IDisposable
    {
        private readonly ManualResetEventSlim _taken = new(), _release = new();
        private readonly Thread _thread;

        public MainWindowStandIn()
        {
            string name = SingleInstance.MainWindowMutexName;
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(initiallyOwned: false, name, out _);
                mutex.WaitOne();
                _taken.Set();
                _release.Wait();
                mutex.ReleaseMutex();
            }) { IsBackground = true };
            _thread.Start();
            _taken.Wait();
        }

        public void Dispose()
        {
            _release.Set();
            _thread.Join();
        }
    }

    [AvaloniaFact]
    public void ANewWindowBesideTheMainOne_LeavesTheSessionAlone_UntilItIsTheOnlyWindow()
    {
        // Each window wrote its own list of files into one session.json: the last to write decided what came back.
        SettingsStore.UseDirectory(TestDirs.New());
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string sessionFile = Path.Combine(dir, "session.md"), own = Path.Combine(dir, "own.md");
        File.WriteAllText(sessionFile, "of the main window\n");
        File.WriteAllText(own, "of the new window\n");
        SettingsStore.SaveSession(new Session { ActivePath = sessionFile, Files = [new SessionFile { Path = sessionFile }] });
        string saved = File.ReadAllText(Path.Combine(SettingsStore.Directory, "session.json"));

        var main = new MainWindowStandIn();
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [SingleInstance.NewWindowSwitch, own]);
        w.Show();
        Until(() => w.StartupCompleted, 30);
        var docs = ((OpenFilesModel)w.DataContext!).Documents;
        Assert.DoesNotContain(docs, d => d.FilePath == sessionFile); // open in the main window already
        Assert.Contains(docs, d => d.FilePath == own);
        w.RunCommand("file.new");
        Until(() => false, 2); // the session is saved a second after a change
        Assert.Equal(saved, File.ReadAllText(Path.Combine(SettingsStore.Directory, "session.json")));

        main.Dispose(); // the main window is closed: this one is the only one now
        w.RunCommand("file.new");
        Until(() => SettingsStore.LoadSession().Files.Any(f => f.Path == own), 5);
        Assert.Contains(SettingsStore.LoadSession().Files, f => f.Path == own);
        w.Close();
    }
}
