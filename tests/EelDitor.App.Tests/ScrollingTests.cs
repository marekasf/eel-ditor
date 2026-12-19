using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using EelDitor.App.Services;
using EelDitor.App.Views;

namespace EelDitor.App.Tests;

public class ScrollingTests
{
    private static MainWindow Open(string name, string text, AppSettings settings)
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var path = Path.Combine(Directory.CreateDirectory(TestDirs.New()).FullName, name);
        File.WriteAllText(path, text);
        var window = new MainWindow(settings, [path]);
        window.Show();
        return window;
    }

    private static TextEditor Editor(MainWindow window) => window.FindControl<TextEditor>("Editor")!;

    private static void Wait(MainWindow window, Func<bool> done, int seconds = 30)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until)
        {
            Thread.Sleep(5);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        Assert.True(done());
    }

    /// <summary>
    /// The thumb drifted from the pointer when several movements came before the next frame, as they do while a large
    /// file scrolls slowly.
    /// </summary>
    [AvaloniaFact]
    public void The_dragged_thumb_stays_under_the_pointer()
    {
        var window = Open("long.txt", string.Join('\n', Enumerable.Range(0, 3000).Select(i => "line " + i)),
            new AppSettings { WindowWidth = 900, WindowHeight = 600 });
        ScrollBar Bar() => Editor(window).GetVisualDescendants().OfType<ScrollBar>().First(b => b.Orientation == Orientation.Vertical);
        Wait(window, () => Editor(window).Document.LineCount == 3000 && Bar().Maximum > 10_000);
        var bar = Bar();
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().First();
        double Top() => thumb.TranslatePoint(default, window)!.Value.Y;
        var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, 5), window)!.Value;

        window.MouseDown(start, MouseButton.Left);
        // Raised on the thumb itself: the headless window lays itself out after every movement of its own.
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        void Move(double down) => thumb.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, thumb, pointer, window,
            start + new Vector(0, down), 0, new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other),
            KeyModifiers.None));
        void Frame() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
        for (var frame = 1; frame <= 5; frame++)
        {
            for (var move = 1; move <= 4; move++) Move((frame - 1) * 40 + move * 10);
            Frame();
            Assert.Equal(start.Y + frame * 40 - 5, Top(), 1.0);
        }
        // Past the end and back: the thumb is where the pointer is, not behind by the way past the end.
        Move(2000);
        Move(100);
        Frame();
        Assert.Equal(start.Y + 100 - 5, Top(), 1.0);
        window.MouseUp(start + new Vector(0, 100), MouseButton.Left);
        window.Close();
    }

    /// <summary>
    /// The lines built to measure their heights were kept until the last one, and each was looked up among them all:
    /// a CSV file of thousands of rows took minutes, its scrollbar wrong all that time.
    /// </summary>
    [AvaloniaFact]
    public void The_heights_of_a_long_csv_table_are_measured_soon()
    {
        const int rows = 4000;
        var text = "a,b,c\n" + string.Join('\n', Enumerable.Range(1, rows - 1).Select(i => $"{i},word{i},other"));
        var window = Open("long.csv", text, new AppSettings { WordWrap = true, WindowWidth = 900, WindowHeight = 600 });
        // Every row of the grid has a border below it: two lines.
        Wait(window, () => Editor(window) is var e && e.Document.LineCount == rows
            && e.TextArea.TextView.DocumentHeight > rows * 1.9 * e.TextArea.TextView.DefaultLineHeight, seconds: 20);
        window.Close();
    }
}
