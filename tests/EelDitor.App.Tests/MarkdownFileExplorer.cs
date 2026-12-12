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
/// Hostile Markdown files: random texts of markup characters (emphasis, brackets, tables, HTML tags, entities, math,
/// emoji, combining marks, control characters) shown in the editor and the preview, the caret walked over every
/// character, a frame drawn after each step (exceptions of the renderer only show then). Nothing may throw. Slow, so
/// it runs only with EELDITOR_EXPLORE=1 (EELDITOR_EXPLORE_COUNT texts); what it finds goes to
/// %TEMP%\eel-md-explore.txt and gets a test of its own.
/// </summary>
public class MarkdownFileExplorer
{
    private static readonly string[] Tokens =
    [
        "*", "**", "***", "_", "__", "~", "~~", "==", "^", "`", "``", "```", "~~~", "[", "]", "(", ")", "![", "[^", "]:", "](",
        "<", ">", "</", "<br>", "<sub>", "</sub>", "<sup>", "</sup>", "<kbd>", "</kbd>", "<mark>", "</mark>", "<!--", "-->",
        "&amp;", "&#", ";", "&copy;", "&#0;", "&#xD800;", "&#99999999;", "$", "$$", "$`", "`$", "\\", "|", "| ", " |", "---",
        "===", "- ", "1. ", "> ", "#", "# ", " ", "  ", "    ", "\t", "a", "word", "http://x.y/z", "www.a.b", "<https://a.b>",
        "<details>", "</details>", "<summary>", "[ ] ", "[x] ", "́", "😀", "👍🏽", "‍", "\0", ":", "{", "}", "\\frac",
        "&", "[link](u)", "![img](a.png)", "![](b.png)", "[^1]", "[^1]: n", "| a | b |", "|---|---|", ":-:", "‮", "﻿",
        "\uD800", "\uDC00", "\r", "\v", "\f", ((char)0x85).ToString(), ((char)0x2028).ToString(),
    ];

    private static string RandomText(Random rnd)
    {
        var sb = new StringBuilder();
        int lines = rnd.Next(1, 12);
        for (int l = 0; l < lines; l++)
        {
            // Now and then a table, so that rows, separators and cells get their turn.
            if (rnd.Next(4) == 0) sb.Append("| a | b |\n|---|---|\n");
            int n = rnd.Next(0, 20);
            for (int t = 0; t < n; t++) sb.Append(Tokens[rnd.Next(Tokens.Length)]);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    [AvaloniaFact]
    public void HostileMarkdown_IsShownAndBrowsed_WithoutAnError()
    {
        if (Environment.GetEnvironmentVariable("EELDITOR_EXPLORE") != "1") return;
        int count = int.TryParse(Environment.GetEnvironmentVariable("EELDITOR_EXPLORE_COUNT"), out int c) ? c : 200;
        SettingsStore.UseDirectory(TestDirs.New());
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "x.md");
        File.WriteAllText(path, "# start\n");
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        var doc = ((OpenFilesModel)w.DataContext!).Documents.Single();

        var failures = new Dictionary<string, string>();
        Exception? thrown = null;
        Dispatcher.UIThread.UnhandledException += (_, e) => { thrown ??= e.Exception; e.Handled = true; };
        void Step(string what, string text, Action action)
        {
            try
            {
                action();
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
            }
            catch (Exception ex) { thrown ??= ex; }
            if (thrown is { } ex2)
            {
                string key = ex2.GetType().Name + " " + ex2.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("EelDitor"))?.Trim();
                if (!failures.TryGetValue(key, out var old) || text.Length < old.Length) failures[key] = text + "\n  after: " + what + "\n  " + ex2;
                thrown = null;
            }
        }
        void Press(Key key, RawInputModifiers mods = RawInputModifiers.None)
        {
            w.KeyPress(key, mods, PhysicalKey.None, null);
            w.KeyRelease(key, mods, PhysicalKey.None, null);
        }

        var rnd = new Random(1);
        for (int n = 0; n < count; n++)
        {
            string text = RandomText(rnd);
            Step("set text", text, () => doc.Document.Text = text);
            if (n % 3 == 0) Step("preview", text, () => w.RunCommand("view.preview"));
            if (n % 5 == 0) Step("wrap", text, () => w.RunCommand("view.wrap"));
            Step("caret to start", text, () => w.Editor.CaretOffset = 0);
            for (int k = 0; k < Math.Min(doc.Document.TextLength + 2, 300); k++)
                Step("Right #" + k, text, () => Press(Key.Right));
            Step("End", text, () => Press(Key.End));
            for (int k = 0; k < 15; k++) Step("Up", text, () => Press(Key.Up));
            for (int k = 0; k < 15; k++) Step("Shift+Down", text, () => Press(Key.Down, RawInputModifiers.Shift));
            Step("Home", text, () => Press(Key.Home));
            for (int k = 0; k < 40; k++) Step("Shift+Left", text, () => Press(Key.Left, RawInputModifiers.Shift));
            Step("select all", text, () => w.RunCommand("edit.selectAll"));
            Step("Ctrl+End", text, () => Press(Key.End, RawInputModifiers.Control));
        }
        w.Close();

        string report = string.Join("\n\n", failures.Select(f => f.Key + "\n  " + System.Text.Json.JsonSerializer.Serialize(f.Value)));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "eel-md-explore.txt"), report);
        Assert.True(failures.Count == 0, report);
    }
}
