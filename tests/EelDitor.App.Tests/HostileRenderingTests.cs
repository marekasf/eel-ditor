using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EelDitor.App.Editor;
using EelDitor.App.Services;
using EelDitor.App.Views;
using EelDitor.Core.Html;

namespace EelDitor.App.Tests;

/// <summary>
/// Lines and paragraphs of thousands of pieces (styles, table pipes, "&lt;br&gt;", emoji): each piece cost a walk over
/// the whole line, minutes for one file. Shown in linear time now, and as before.
/// </summary>
public class HostileRenderingTests
{
    private static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    private static MainWindow Open(string text)
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "f.md");
        File.WriteAllText(path, text);
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(new AppSettings { WindowWidth = 900 }, [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    private static AvaloniaEdit.Rendering.VisualLineElement ElementAt(MainWindow w, int lineNumber, int column)
    {
        var tv = w.Editor.TextArea.TextView;
        var visual = tv.GetOrConstructVisualLine(w.Editor.Document.GetLineByNumber(lineNumber));
        return visual.Elements.First(e => e.RelativeTextOffset <= column && column < e.RelativeTextOffset + e.DocumentLength);
    }

    [AvaloniaFact]
    public void ALineOfThousandsOfStyles_IsBuiltQuickly_WithEachStyleInPlace()
    {
        var clock = Stopwatch.StartNew();
        // Line 1: as much markup as a line is shown with (911 pieces); line 3: far more, shown as written.
        var w = Open("**b** *i* `c` " + Rep("**b** *i* ", 150) + "\n**a 😀 b** 😀\n" + Rep("**b** *i* ", 10_000) + "\n");
        var tv = w.Editor.TextArea.TextView;
        tv.GetOrConstructVisualLine(w.Editor.Document.GetLineByNumber(1));
        tv.GetOrConstructVisualLine(w.Editor.Document.GetLineByNumber(3));
        Assert.True(clock.Elapsed.TotalSeconds < 15, $"{clock.Elapsed.TotalSeconds:F1} s"); // was minutes
        Assert.Equal(FontWeight.Bold, ElementAt(w, 1, 2).TextRunProperties.Typeface.Weight);
        Assert.Equal(FontStyle.Italic, ElementAt(w, 1, 7).TextRunProperties.Typeface.Style);
        Assert.Equal(FontWeight.Normal, ElementAt(w, 1, 7).TextRunProperties.Typeface.Weight);
        Assert.NotNull(ElementAt(w, 1, 11).BackgroundBrush); // code
        int far = 14 + 149 * 10 + 2; // the "b" of the last "**b** *i* "
        Assert.Equal("b", w.Editor.Document.GetText(far, 1));
        Assert.Equal(FontWeight.Bold, ElementAt(w, 1, far).TextRunProperties.Typeface.Weight);
        Assert.Equal(FontStyle.Italic, ElementAt(w, 1, far + 5).TextRunProperties.Typeface.Style);
        // Line 3 as written: its stars are shown, nothing is bold (and, 100 000 characters long, it is drawn only to
        // its shown length, then one mark: LongLineCut).
        var line3 = tv.GetOrConstructVisualLine(w.Editor.Document.GetLineByNumber(3));
        Assert.Equal(LongLines.ShownLength + 1, line3.VisualLength);
        Assert.Equal(FontWeight.Normal, ElementAt(w, 3, 2).TextRunProperties.Typeface.Weight);
        // Emoji in bold text stay at normal weight; outside it, nothing is cut for them.
        Assert.Equal(FontWeight.Bold, ElementAt(w, 2, 2).TextRunProperties.Typeface.Weight);
        Assert.Equal(FontWeight.Normal, ElementAt(w, 2, 4).TextRunProperties.Typeface.Weight);
        Assert.Equal(FontWeight.Bold, ElementAt(w, 2, 7).TextRunProperties.Typeface.Weight);
        w.Close();
    }

    [AvaloniaFact]
    public void ALineOfManyEmoji_OutsideBold_IsNotCutIntoPieces()
    {
        var w = Open(Rep("👨‍👩‍👧‍👦", 300) + "\n");
        var visual = w.Editor.TextArea.TextView.GetOrConstructVisualLine(w.Editor.Document.GetLineByNumber(1));
        Assert.True(visual.Elements.Count < 10, visual.Elements.Count.ToString()); // was one or more an emoji
        w.Close();
    }

    [AvaloniaFact]
    public void AParagraphOfThousandsOfLineBreaks_IsFewRuns_WithItsLines()
    {
        var preview = new HtmlPreview();
        var window = new Window { Width = 700, Height = 600, Content = preview };
        window.Show();
        preview.Show("<p>" + Rep("x<br>", 20_000) + "<b>end</b></p>", null, EditorPalette.Dark, 14, new FontFamily("Consolas"), PreviewSection.SourceLine);
        Dispatcher.UIThread.RunJobs();
        var block = preview.Content.GetVisualDescendants().OfType<SelectableTextBlock>().Single(b => b.Inlines is { Count: > 0 });
        Assert.True(block.Inlines!.Count <= 3, block.Inlines.Count.ToString()); // was 40 001: a quarter of a minute to lay out
        string text = block.Inlines.Text ?? "";
        // Drawn to the shown length (each "x" and break count), the rest one mark.
        Assert.Equal(LongLines.ShownLength / 2, text.Count(c => c == '\n'));
        Assert.EndsWith("x\n " + Loc.T("Editor.LineCut", (40_003 - LongLines.ShownLength).ToString("N0")), text);
        // A short paragraph keeps its breaks and styles.
        preview.Show("<p>" + Rep("x<br>", 2000) + "<b>end</b></p>", null, EditorPalette.Dark, 14, new FontFamily("Consolas"), PreviewSection.SourceLine);
        Dispatcher.UIThread.RunJobs();
        block = preview.Content.GetVisualDescendants().OfType<SelectableTextBlock>().Single(b => b.Inlines is { Count: > 0 });
        text = block.Inlines!.Text ?? "";
        Assert.Equal(2000, text.Count(c => c == '\n'));
        Assert.EndsWith("x\nend", text);
        Assert.Equal(FontWeight.Bold, block.Inlines.OfType<Avalonia.Controls.Documents.Run>().Last().FontWeight);
        window.Close();
    }

    private static HtmlPreview ShowPreview(string html, out Window window)
    {
        var preview = new HtmlPreview();
        window = new Window { Width = 700, Height = 600, Content = preview };
        window.Show();
        preview.Show(html, null, EditorPalette.Dark, 14, new FontFamily("Consolas"), PreviewSection.SourceLine);
        Dispatcher.UIThread.RunJobs();
        return preview;
    }

    [AvaloniaFact]
    public void AVeryLongParagraph_AndALongLineOfCode_ArePreviewedToTheirShownLength()
    {
        // One link of 200 000 characters kept the preview busy for minutes: as in the editor, the rest is one mark.
        var preview = ShowPreview("<p><a href=\"https://x\">" + Rep("www.", 50_000) + "</a></p><pre>" + Rep("c", 25_000) + "\nshort</pre>", out var window);
        var blocks = preview.Content.GetVisualDescendants().OfType<SelectableTextBlock>().ToList();
        string paragraph = blocks.Single(b => b.Inlines is { Count: > 0 }).Inlines!.Text ?? "";
        string cut = Loc.T("Editor.LineCut", (200_000 - LongLines.ShownLength).ToString("N0"));
        Assert.Equal(Rep("www.", LongLines.ShownLength / 4) + " " + cut, paragraph);
        string code = blocks.Single(b => b.Inlines is not { Count: > 0 } && (b.Text?.Contains("short") ?? false)).Text!;
        Assert.Equal(Rep("c", LongLines.ShownLength) + " " + Loc.T("Editor.LineCut", (25_000 - LongLines.ShownLength).ToString("N0")) + "\nshort", code);
        window.Close();
    }

    [AvaloniaFact]
    public void ATableOfThousandsOfColumns_IsPreviewedToItsShownColumns()
    {
        // 3 000 columns (66 000 cells) took the preview half a minute.
        string row = "<tr>" + string.Concat(Enumerable.Range(0, 3000).Select(i => $"<td>c{i}</td>")) + "</tr>";
        var preview = ShowPreview("<table>" + row + row + "</table>", out var window);
        var grid = preview.Content.GetVisualDescendants().OfType<Grid>().Single(g => g.ColumnDefinitions.Count > 10);
        Assert.Equal(HtmlRenderer.MaxTableColumns, grid.ColumnDefinitions.Count);
        Assert.Contains(preview.Content.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == Loc.T("Preview.ColumnsCut", (3000 - HtmlRenderer.MaxTableColumns).ToString("N0")));
        window.Close();
    }

    [AvaloniaFact]
    public void ALongList_IsPreviewedInParts_NumberedOn()
    {
        string html = "<ol start=\"3\">" + Rep("<li data-source-line=\"1\">item</li>", 100) + "</ol><ul>" + Rep("<li>b</li>", 60) + "</ul>";
        var sections = PreviewSection.SplitMarkdown(HtmlParser.Parse(html));
        var ordered = sections.Select(s => s.Root.Elements.Single()).Where(e => e.Name == "ol").ToList();
        Assert.Equal(["3", "27", "51", "75", "99"], ordered.Select(o => o.Attr("start")));
        Assert.Equal(100, ordered.Sum(o => o.Elements.Count()));
        // Only the last part is followed by the space under a list.
        Assert.Equal(4, ordered.Count(o => o.Attr(PreviewSection.ContinuedList) is not null));
        Assert.Equal(60, sections.Select(s => s.Root.Elements.Single()).Where(e => e.Name == "ul").Sum(u => u.Elements.Count()));
    }
}
