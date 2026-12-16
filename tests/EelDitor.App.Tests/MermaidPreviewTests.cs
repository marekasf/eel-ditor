using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EelDitor.App.Editor;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

/// <summary>Mermaid diagrams in the preview: drawn by the editor, in the theme's colours, following the text.</summary>
public class MermaidPreviewTests
{
    private const string Plan = """
        # Plan

        ```mermaid
        gantt
            title Release
            dateFormat YYYY-MM-DD
            section Work
                Parser :p, 2024-01-01, 3d
                Preview :after p, 2d
        ```

        After.
        """;

    private static DiagramView? Diagram(MainWindow w) => w.Preview!.GetVisualDescendants().OfType<DiagramView>().FirstOrDefault();

    private static DiagramView WaitForDiagram(MainWindow w, Func<DiagramView, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            if (Diagram(w) is { } d && done(d)) return d;
            Thread.Sleep(10);
        }
        var last = Diagram(w);
        Assert.Fail("diagram: " + (last is null ? "none" : string.Join(" | ", last.Texts)));
        return null!;
    }

    [AvaloniaFact]
    public void AGanttFence_IsDrawnInThePreview_AndFitsItsWidth()
    {
        var (w, _) = HtmlPreviewTests.Open("plan.md", Plan);
        try
        {
            w.RunCommand("view.preview");
            var diagram = WaitForDiagram(w, d => d.Texts.Contains("Parser"));
            Assert.Contains("Release", diagram.Texts);
            Assert.Contains("Work", diagram.Texts);
            Assert.Contains("Preview", diagram.Texts);
            Assert.True(diagram.ShapeCount > 10);
            Assert.True(diagram.Bounds.Width > 100 && diagram.Bounds.Width <= w.Preview!.Bounds.Width, $"{diagram.Bounds.Width} in {w.Preview!.Bounds.Width}");
            // No code block for it: the fence is the diagram.
            Assert.DoesNotContain(w.Preview!.GetVisualDescendants().OfType<SelectableTextBlock>(), b => (b.Text ?? "").Contains("dateFormat"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void EditingALineOfTheFence_DrawsTheDiagramAgain()
    {
        var (w, doc) = HtmlPreviewTests.Open("plan.md", Plan);
        try
        {
            w.RunCommand("view.preview");
            WaitForDiagram(w, d => d.Texts.Contains("Parser"));
            // A plain change of one line inside the fence (the preview patches lines of code blocks in place).
            int at = doc.Document.Text.IndexOf("Parser", StringComparison.Ordinal);
            doc.Document.Replace(at, "Parser".Length, "Lexer");
            WaitForDiagram(w, d => d.Texts.Contains("Lexer") && !d.Texts.Contains("Parser"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Problems_AreSaidUnderTheDiagram_InTheUsersLanguage()
    {
        var (w, _) = HtmlPreviewTests.Open("plan.md", Plan.Replace("Preview :after p, 2d", "Preview :after nothing, 2d"));
        try
        {
            w.RunCommand("view.preview");
            WaitForDiagram(w, d => d.Texts.Contains("Parser"));
            var deadline = DateTime.UtcNow.AddSeconds(10);
            string expected = EelDitor.App.Services.Loc.T("Diagram.UnknownTask", 9, "nothing");
            while (DateTime.UtcNow < deadline && !w.Preview!.GetVisualDescendants().OfType<SelectableTextBlock>().Any(b => b.Inlines?.Text == expected))
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            Assert.Contains(w.Preview!.GetVisualDescendants().OfType<SelectableTextBlock>(), b => b.Inlines?.Text == expected);
            Assert.NotEqual("Diagram.UnknownTask", EelDitor.App.Services.Loc.T("Diagram.UnknownTask"));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void TheDarkTheme_ColoursTheBands_NotThePagesWhite()
    {
        var svg = EelDitor.Core.Html.HtmlParser.Parse(EelDitor.Markdown.MarkdownHtml.Body(Plan)).Descendants().First(e => e.Name == "svg");
        Assert.True(DiagramView.IsDiagram(svg));
        var view = new DiagramView(svg, EditorPalette.Dark);
        view.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        var window = new Window { Width = 1000, Height = 400, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.Equal(860, view.Bounds.Width, 0.5);
            // Drawn without exceptions.
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
        finally { window.Close(); }
    }

    private static string ExamplesFile([System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(source)!); dir is not null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "docs", "mermaid-examples.md");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("docs/mermaid-examples.md");
    }

    [AvaloniaFact]
    public void AFlowchart_IsDrawnInThePreview()
    {
        var (w, _) = HtmlPreviewTests.Open("flow.md", "# Flow\n\n```mermaid\nflowchart LR\n    A[Start] -->|go| B((End))\n```\n");
        try
        {
            w.RunCommand("view.preview");
            var diagram = WaitForDiagram(w, d => d.Texts.Contains("Start"));
            Assert.Contains("End", diagram.Texts);
            Assert.Contains("go", diagram.Texts);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void EveryExample_IsDrawnByTheView_InBothThemes()
    {
        // Paths, circles, ellipses, polylines and turned text: all of them parsed and drawn without exceptions.
        string html = EelDitor.Markdown.MarkdownHtml.Body(File.ReadAllText(ExamplesFile()));
        var svgs = EelDitor.Core.Html.HtmlParser.Parse(html).Descendants().Where(e => e.Name == "svg").ToList();
        Assert.True(svgs.Count >= 33, svgs.Count.ToString());
        foreach (var palette in new[] { EditorPalette.Light, EditorPalette.Dark })
        {
            var panel = new StackPanel();
            foreach (var svg in svgs)
            {
                Assert.True(DiagramView.IsDiagram(svg));
                var view = new DiagramView(svg, palette) { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
                Assert.True(view.ShapeCount > 0);
                Assert.NotEmpty(view.Texts);
                panel.Children.Add(view);
            }
            var window = new Window { Width = 900, Height = 700, Content = new ScrollViewer { Content = panel } };
            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.All(panel.Children, c => Assert.True(c.Bounds.Width > 0 && c.Bounds.Width <= 900, c.Bounds.ToString()));
                Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
            }
            finally { window.Close(); }
        }
    }

    [AvaloniaFact]
    public void TheDarkTheme_TurnsThePagesWhiteIntoItsBackground_AndDarkTextLight()
    {
        var map = new DiagramView.ThemeMap(EditorPalette.Dark);
        var background = ((ISolidColorBrush)EditorPalette.Dark.Background).Color;
        var white = ((ISolidColorBrush)map.Brush("#ffffff", 1)!).Color;
        Assert.True(Math.Abs(white.R - background.R) + Math.Abs(white.G - background.G) + Math.Abs(white.B - background.B) < 30, $"{white} vs {background}");
        var ink = ((ISolidColorBrush)map.Brush("#1f2328", 1)!).Color;
        Assert.True(ink.R + ink.G + ink.B > 3 * 150, ink.ToString());
        // A strong colour keeps its hue.
        var blue = ((ISolidColorBrush)map.Brush("#3b7ddd", 1)!).Color;
        Assert.True(blue.B > blue.R && blue.B > blue.G, blue.ToString());
        // In a light theme the colours stay, but white is the theme's background (labels' boxes do not stand out).
        var light = new DiagramView.ThemeMap(EditorPalette.Light);
        Assert.Equal(((ISolidColorBrush)EditorPalette.Light.Background).Color, ((ISolidColorBrush)light.Brush("#fff", 1)!).Color);
        Assert.Equal(Color.Parse("#3b7ddd"), ((ISolidColorBrush)light.Brush("#3b7ddd", 1)!).Color);
        // CSS colours: #rgb, #rrggbbaa (alpha last), rgb(), names; none.
        Assert.Equal(0x80, ((ISolidColorBrush)new DiagramView.ThemeMap(EditorPalette.Light).Brush("#ff000080", 1)!).Color.A);
        Assert.NotNull(map.Brush("rgb(10, 20, 30)", 1));
        Assert.NotNull(map.Brush("red", 1));
        Assert.Null(map.Brush("none", 1));
        Assert.Null(map.Brush("url(#x)", 1));
    }
}
