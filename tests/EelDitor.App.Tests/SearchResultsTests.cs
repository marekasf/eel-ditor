using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

public class SearchResultsTests
{
    private static void Frames(int n)
    {
        for (int i = 0; i < n; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void GoingThroughThousandsOfResults_ThrowsNothing_WhileTheListScrolls()
    {
        // F4 through the results of "Find all" in a big XML file: the list, scrolled, gave a container it took back no
        // row, its template threw during layout, and the frames left half done drew the window as garbage (user's report:
        // text over text in the editor and in the results, then the app went down).
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "Environment.xml");
        var text = new StringBuilder("<Environment>\n");
        for (int i = 0; i < 3000; i++) text.Append("  <Module Name=\"m").Append(i).Append("\" inc=\"").Append(i % 7).Append("\"/>\n");
        File.WriteAllText(path, text.Append("</Environment>\n").ToString());
        SettingsStore.UseDirectory(TestDirs.New());
        var errors = new List<Exception>();
        DispatcherUnhandledExceptionEventHandler handler = (_, e) => { errors.Add(e.Exception); e.Handled = true; };
        Dispatcher.UIThread.UnhandledException += handler;
        try
        {
            var w = new MainWindow(new AppSettings(), [path]);
            w.Show();
            var until = DateTime.UtcNow.AddSeconds(30);
            while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
            Frames(10);
            w.RunCommand("search.find");
            var bar = w.FindBarControl!;
            bar.FindText = "inc=";
            Frames(5);
            bar.HandleKey(new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Alt }); // Find all
            Frames(5);
            for (int i = 0; i < 40; i++)
            {
                w.RunCommand("search.nextResult");
                Frames(3);
            }
            Assert.Empty(errors);
            // The results still lead to their lines: the 40th hit is on the 40th module.
            var doc = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path);
            Assert.Equal(41, doc.Document.GetLineByOffset(w.Editor.SelectionStart).LineNumber);
            Assert.Equal("inc=", w.Editor.SelectedText);
            w.Close();
        }
        finally { Dispatcher.UIThread.UnhandledException -= handler; }
    }
}
