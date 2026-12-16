using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

public class SideScrollBarTests
{
    /// <summary>
    /// The list's scrollbar was thin until hovered and then grew over the rows, hiding the close button. It has one
    /// width all the time, beside the rows.
    /// </summary>
    [AvaloniaFact]
    public void The_scrollbar_of_the_open_files_never_covers_the_rows()
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var dir = Directory.CreateDirectory(TestDirs.New()).FullName;
        var paths = Enumerable.Range(0, 30).Select(i => Path.Combine(dir, $"file{i:00}.txt")).ToArray();
        foreach (var path in paths) File.WriteAllText(path, "x");
        var window = new MainWindow(new AppSettings { WindowWidth = 900, WindowHeight = 300 }, paths);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var tree = window.FindControl<TreeView>("FilesTree")!;
        var bar = tree.GetVisualDescendants().OfType<ScrollBar>().First(b => b.Orientation == Orientation.Vertical);
        var rows = tree.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First();
        // The files of the command line are read in the background.
        for (var wait = 0; wait < 1000 && !bar.IsVisible; wait++)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        Assert.True(bar.IsVisible);
        Assert.False(bar.AllowAutoHide);
        Assert.Equal(16, bar.Bounds.Width); // the theme's default
        Assert.True(rows.Bounds.Right <= bar.Bounds.Left, $"rows end at {rows.Bounds.Right}, the bar starts at {bar.Bounds.Left}");
        window.Close();
    }
}
