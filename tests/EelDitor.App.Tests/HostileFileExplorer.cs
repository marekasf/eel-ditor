using System.Diagnostics;
using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>
/// Files no one writes but anyone can open: one line of megabytes, a line with no place to break it, markup that never
/// closes, 50 000 columns, millions of lines. Each goes through the editor's features (opening, typing, word wrap,
/// whitespace, the map, the preview, search, a comparison, the word view, the second pane), and no step may keep the
/// window busy for long: a 1.9 MB JSON file in the Git tab froze it for tens of seconds (user's report), and this test
/// then found steps of minutes (see <see cref="Editor.LongLines"/>). Slow, so it runs only with EELDITOR_EXPLORE=1; a
/// step over the limit goes to %TEMP%\eel-hostile-files.txt and gets a test of its own.
/// <para>Headless text layout is a stub (no real shaping): it shows the editor's own costs, not all of Avalonia's. Check
/// what it finds in the real app.</para>
/// </summary>
public class HostileFileExplorer
{
    /// <summary>
    /// The longest the window may stay busy at one step (headless; the real app has more to shape). Not a few seconds:
    /// opening a CSV file of 200 000 rows or a text of 3 million lines takes that long, by their size (a Debug build);
    /// this looks for the steps of minutes, which take time by the square of something.
    /// </summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    private static string Rep(string s, int n) => new StringBuilder(s.Length * n).Insert(0, s, n).ToString();

    private static readonly (string Name, Func<string> Text)[] Files =
    [
        ("one-line-1.9M.json", () => "[" + Rep("{\"id\": 12345, \"name\": \"item\"}, ", 60_000) + "0]"),
        ("lines-of-19k.json", () => string.Join("\n", Enumerable.Range(0, 100).Select(_ => "[" + Rep("{\"a\":1,\"b\":\"x\"},", 1150) + "0]"))),
        ("lines-of-19k.py", () => string.Join("\n", Enumerable.Range(0, 100).Select(_ => "x = (" + Rep("a+'s'+", 3000) + "1)"))),
        ("words-1.9M.txt", () => Rep("lorem ipsum dolor ", 105_000)),
        ("letters-600k.txt", () => Rep("ACGTTGCA", 75_000)),
        ("nested-1.4M.xml", () => Rep("<a>", 200_000) + Rep("</a>", 200_000)),
        ("paragraph-1M.md", () => "# T\n\n" + Rep("lorem ipsum dolor ", 55_000) + "\n"),
        ("emphasis.md", () => Rep("**a_ *b__ ", 20_000) + "\n"),
        ("backticks.md", () => string.Concat(Enumerable.Range(1, 600).Select(i => new string('`', i) + " a ")) + "\n"),
        ("brackets.md", () => Rep("[", 100_000) + "x" + Rep("](u)", 1000) + "\n"),
        ("quote-20k.md", () => Rep(">", 20_000) + " text\n"),
        ("nested-list.md", () => string.Concat(Enumerable.Range(0, 1000).Select(i => new string(' ', 2 * i) + "- item\n"))),
        ("table-3000-columns.md", () => "|" + Rep(" a |", 3000) + "\n|" + Rep("---|", 3000) + "\n" + Rep("|" + Rep(" b |", 3000) + "\n", 20)),
        ("table-100k-rows.md", () => "| a | b | c | d | e |\n|---|---|---|---|---|\n" + Rep("| 1 | 2 | 3 | 4 | 5 |\n", 100_000)),
        ("links-50k.md", () => Rep("http://a.b/x ", 50_000) + "\n"),
        ("www.md", () => Rep("www.", 50_000) + "\n"),
        ("math.md", () => "$" + Rep("\\frac{", 3000) + "1" + Rep("}{2}", 3000) + "$\n"),
        ("headings.md", () => Rep("# h\n\ntext\n\n", 100_000)),
        ("columns-50k.csv", () => string.Join(",", Enumerable.Range(0, 50_000)) + "\n" + Rep(Rep("x,", 50_000) + "\n", 20)),
        ("rows-200k.csv", () => "a,b,c,d,e,f,g,h\n" + Rep("1,2,3,4,5,6,7,8\n", 200_000)),
        ("open-quote.csv", () => "a,b\n\"" + Rep("x,y\n", 100_000)),
        ("whitespace-1M.txt", () => Rep(" \t", 500_000) + "\n"),
        ("combining-marks.txt", () => "a" + Rep("\u0301", 100_000) + "\n"),
        ("emoji-100k.txt", () => Rep("😀", 100_000) + "\n"),
        ("empty-lines-3M.txt", () => Rep("\n", 3_000_000)),
        ("short-lines-500k.txt", () => Rep("x\n", 500_000)),
    ];

    [AvaloniaFact]
    public void HostileFiles_KeepTheWindowResponsive()
    {
        if (Environment.GetEnvironmentVariable("EELDITOR_EXPLORE") != "1") return;
        string only = Environment.GetEnvironmentVariable("EELDITOR_EXPLORE_ONLY") ?? "";
        SettingsStore.UseDirectory(TestDirs.New());
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();
        var slow = new List<string>();
        Exception? thrown = null;
        Dispatcher.UIThread.UnhandledException += (_, e) => { thrown ??= e.Exception; e.Handled = true; };

        foreach (var (name, make) in Files.Where(f => only.Length == 0 || f.Name.Contains(only)))
        {
            string text = make();
            string path = Path.Combine(dir, name);
            File.WriteAllText(path, text);
            report.AppendLine($"{name}: {text.Length:N0} characters");
            MainWindow? w = null;
            void Step(string what, Action action, int frames = 20)
            {
                var longest = TimeSpan.Zero;
                var clock = Stopwatch.StartNew();
                try
                {
                    action();
                    longest = clock.Elapsed;
                    for (int i = 0; i < frames; i++)
                    {
                        clock.Restart();
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Dispatcher.UIThread.RunJobs();
                        if (clock.Elapsed > longest) longest = clock.Elapsed;
                        Thread.Sleep(2);
                    }
                }
                catch (Exception ex) { thrown ??= ex; }
                report.AppendLine($"  {what,-16} {longest.TotalMilliseconds,8:0} ms");
                if (longest > Limit) slow.Add($"{name}: {what} kept the window busy for {longest.TotalSeconds:0.0} s");
                if (thrown is { } e) { slow.Add($"{name}: {what} threw {e}"); thrown = null; }
            }
            Step("open", () =>
            {
                w = new MainWindow(new AppSettings { WindowWidth = 1200, WindowHeight = 800 }, [path]);
                w.Show();
                var until = DateTime.UtcNow.AddSeconds(120);
                while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(2); }
            }, 40);
            if (w is null) continue;
            var doc = ((OpenFilesModel)w.DataContext!).Documents.Single(d => d.FilePath == path);
            void Press(Key key, RawInputModifiers mods = RawInputModifiers.None)
            {
                w.KeyPress(key, mods, PhysicalKey.None, null);
                w.KeyRelease(key, mods, PhysicalKey.None, null);
            }
            Step("Ctrl+End", () => Press(Key.End, RawInputModifiers.Control));
            Step("type at end", () => w.Editor.TextArea.PerformTextInput("z"));
            Step("Ctrl+Home", () => Press(Key.Home, RawInputModifiers.Control));
            Step("type at start", () => w.Editor.TextArea.PerformTextInput("z"));
            Step("wrap", () => w.RunCommand("view.wrap"));
            Step("wrap back", () => w.RunCommand("view.wrap"));
            Step("whitespace", () => w.RunCommand("view.whitespace"));
            Step("whitespace off", () => w.RunCommand("view.whitespace"));
            Step("map", () => w.RunCommand("view.map"));
            Step("map off", () => w.RunCommand("view.map"));
            if (doc.IsMarkdown || doc.IsCsv)
            {
                Step("preview", () => w.RunCommand("view.preview"), 60);
                Step("preview off", () => w.RunCommand("view.preview"));
                Step("raw", () => w.RunCommand("md.raw"));
                Step("raw off", () => w.RunCommand("md.raw"));
            }
            Step("search", () => { w.RunCommand("search.find"); w.FindBarControl!.FindText = "a"; });
            Step("search next", () => { for (int i = 0; i < 5; i++) Press(Key.Enter); });
            Step("search back", () => { for (int i = 0; i < 5; i++) Press(Key.Enter, RawInputModifiers.Shift); });
            Step("search word", () => { Press(Key.W, RawInputModifiers.Alt); Press(Key.Enter); });
            Step("search regex", () => { Press(Key.W, RawInputModifiers.Alt); Press(Key.E, RawInputModifiers.Alt); w.FindBarControl!.FindText = "^.*a.*$"; });
            Step("search plain", () => { Press(Key.E, RawInputModifiers.Alt); w.FindBarControl!.FindText = "a"; });
            Step("find all", () => w.FindBarControl!.HandleKey(new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Alt }), 30);
            Step("results", () => { for (int i = 0; i < 5; i++) w.RunCommand("search.nextResult"); w.RunCommand("search.prevResult"); });
            Step("search off", () => { w.RunCommand("search.find"); Press(Key.Escape); });
            Step("F3", () => { for (int i = 0; i < 5; i++) Press(Key.F3); Press(Key.F3, RawInputModifiers.Shift); });
            Step("diff", () => w.OpenDiff("HEAD", "q" + text[..(text.Length / 2)] + "Q" + text[(text.Length / 2)..], "working",
                doc.Document, true, path), 40);
            Step("diff words", () => w.RunCommand("diff.words"), 30);
            Step("diff close", () => w.CloseDiff());
            Step("second pane", () => w.RunCommand("view.secondary"), 30);
            Step("second off", () => w.RunCommand("view.secondary"));
            doc.Document.UndoStack.MarkAsOriginalFile();
            Step("close", () => w.Close());
            // The next file without this one's megabytes (a run of all the files once ran the machine out of memory).
            w = null;
            File.Delete(path);
            Dispatcher.UIThread.RunJobs();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eel-hostile-files.txt"), report + "\n" + string.Join("\n", slow));
        Assert.True(slow.Count == 0, string.Join("\n", slow));
    }
}
