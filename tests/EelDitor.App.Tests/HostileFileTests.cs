using System.IO.Compression;
using System.Text;
using Avalonia.Headless.XUnit;
using EelDitor.App.Editor;
using EelDitor.Markdown;

namespace EelDitor.App.Tests;

/// <summary>Files made to harm whoever opens them: images of enormous size, addresses of other computers.</summary>
public class HostileFileTests
{
    /// <summary>A PNG that says it is <paramref name="width"/> × <paramref name="height"/> pixels, with a few rows of data.</summary>
    internal static byte[] Png(int width, int height)
    {
        static byte[] Chunk(string type, byte[] data)
        {
            var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
            crc ^= 0xFFFFFFFF;
            static byte[] Be(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
            return [.. Be((uint)data.Length), .. body, .. Be(crc)];
        }
        static byte[] Be32(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        var rows = new MemoryStream();
        using (var z = new ZLibStream(rows, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(new byte[Math.Min(height, 4) * (width + 1)]); // greyscale, filter byte + one byte a pixel
        return
        [
            0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A,
            .. Chunk("IHDR", [.. Be32(width), .. Be32(height), 8, 0, 0, 0, 0]),
            .. Chunk("IDAT", rows.ToArray()),
            .. Chunk("IEND", []),
        ];
    }

    [AvaloniaFact]
    public void AnImageOfEnormousSize_IsNotDecoded()
    {
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "bomb.png"), Png(100_000, 100_000));
        File.WriteAllBytes(Path.Combine(dir, "small.png"), Png(40, 4));
        // Decoded, it would take 40 GB: an OutOfMemoryException, which ended the editor.
        Assert.Null(ImageCache.Load(dir, "bomb.png"));
        Assert.NotNull(ImageCache.Load(dir, "small.png"));
    }

    [AvaloniaFact]
    public void AnImageOnAnotherComputer_IsNotLoaded_ButOneOnTheDocumentsOwnShareIs()
    {
        if (!OperatingSystem.IsWindows()) return; // paths of another computer (\\server\share) are Windows' own
        Assert.True(ImageCache.ElsewhereOnTheNetwork(@"\\attacker\share\x.png", @"C:\docs"));
        Assert.True(ImageCache.ElsewhereOnTheNetwork(@"\\attacker\share\x.png", @"\\server\share\docs"));
        Assert.False(ImageCache.ElsewhereOnTheNetwork(@"\\server\share\img\x.png", @"\\server\share\docs"));
        Assert.False(ImageCache.ElsewhereOnTheNetwork(@"C:\docs\x.png", @"C:\docs"));
        // The paths written in the file that lead there.
        foreach (string path in new[] { @"\\attacker\share\x.png", "//attacker/share/x.png", "file://attacker/share/x.png", "%5C%5Cattacker%5Cs%5Cx.png" })
            Assert.True(ImageCache.Resolve(@"C:\docs", path) is not { } full || ImageCache.ElsewhereOnTheNetwork(full, @"C:\docs"), path);
    }

    [AvaloniaFact]
    public void ALinkToAnotherComputer_IsOpenedOnlyAfterAQuestion()
    {
        if (!OperatingSystem.IsWindows()) return; // paths of another computer (\\server\share) are Windows' own
        EelDitor.App.Services.SettingsStore.UseDirectory(TestDirs.New());
        string dir = TestDirs.New();
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "a.md");
        File.WriteAllText(path, "[report](\\\\attacker.invalid\\share\\report.md)\n");
        var w = new EelDitor.App.Views.MainWindow(new EelDitor.App.Services.AppSettings(), [path]);
        w.Show();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!w.StartupCompleted && DateTime.UtcNow < until) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }

        var asked = new List<string>();
        void Answer(Avalonia.Controls.Window dialog) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            asked.Add(string.Join(" | ", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dialog).OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text)));
            var cancel = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dialog).OfType<Avalonia.Controls.Button>()
                .First(b => (string?)b.Content == EelDitor.App.Services.Loc.T("Button.Cancel"));
            cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        });
        EelDitor.App.Views.Dialogs.DialogOpened += Answer;
        try
        {
            var opening = w.OpenLinkAsync(@"\\attacker.invalid\share\report.md", dir);
            until = DateTime.UtcNow.AddSeconds(10);
            while (!opening.IsCompleted && DateTime.UtcNow < until) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
            Assert.True(opening.IsCompleted);
        }
        finally { EelDitor.App.Views.Dialogs.DialogOpened -= Answer; }
        // Asked before anything touched the path (Windows connects already to look whether the file is there).
        Assert.Contains(EelDitor.App.Services.Loc.T("Link.OtherComputer", @"\\attacker.invalid\share\report.md"), Assert.Single(asked));
        Assert.Single(((EelDitor.App.Documents.OpenFilesModel)w.DataContext!).Documents);
        w.Close();
    }

    [AvaloniaFact]
    public void AnExportedPage_HasNoScriptLinks_NorImagesOfOtherComputers()
    {
        string html = MarkdownHtml.Body(
            "[a](javascript:alert(1)) [b](JaVa\tScRiPt:x) [c](vbscript:x) [d](data:text/html,x) [e](https://ok.example) [f](notes.md)\n\n" +
            @"![g](\\attacker\s\x.png) ![h](//attacker/x.png) ![i](file://attacker/x.png) ![j](file:///C:/ok.png) ![k](ok.png) ![l](data:image/png;base64,AA==)" +
            // Addresses Windows hands to programs (Follina: ms-msdt: from a pasted document); a picture from the network,
            // which the clipboard's copy (no page policy there) would make Word or a mail program fetch.
            "\n\n[m](ms-msdt:/id%20PCWDiagnostic) [n](search-ms:query=x) [o](mailto:a@example.com) ![p](https://attacker/pixel.png) [q](C:/docs/a.md)");
        Assert.DoesNotContain("ms-msdt", html);
        Assert.DoesNotContain("search-ms", html);
        Assert.Contains("href=\"mailto:a@example.com\"", html);
        Assert.Contains("href=\"C:/docs/a.md\"", html);
        Assert.DoesNotContain("script:", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:text", html);
        Assert.DoesNotContain("attacker", html);
        Assert.Contains("href=\"https://ok.example\"", html);
        Assert.Contains("href=\"notes.md\"", html);
        Assert.Contains("src=\"file:///C:/ok.png\"", html);
        Assert.Contains("src=\"ok.png\"", html);
        Assert.Contains("src=\"data:image/png;base64,AA==\"", html);
        Assert.Contains("<p>a ", html); // the text of a refused link stays
    }
}
