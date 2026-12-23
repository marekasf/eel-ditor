using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EelDitor.App.Documents;
using EelDitor.App.Services;
using EelDitor.App.Views;
using EelDitor.Core.Git;

namespace EelDitor.App.Tests;

/// <summary>The Git tab: files opened from it for a look, and how its lists are shown.</summary>
public class GitTabTests
{
    private static async Task Git(string dir, params string[] args)
    {
        var r = await GitService.Run(dir, args, CancellationToken.None);
        Assert.True(r.ExitCode == 0, $"git {string.Join(' ', args)}: {r.Error}");
    }

    /// <summary>A repository with a committed file in the root and two in folders, all changed, and one more in the root.</summary>
    private static async Task<string> Repository()
    {
        string root = Path.Combine(Path.GetTempPath(), "EelDitor.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "src", "views"));
        await Git(root, "init", "-q", "-b", "main");
        await Git(root, "config", "user.email", "t@example.invalid");
        await Git(root, "config", "user.name", "T");
        foreach (string file in new[] { "a.txt", "b.txt", "src/main.cs", "src/views/panel.cs" })
            File.WriteAllText(Path.Combine(root, file), "one\n");
        await Git(root, "add", ".");
        await Git(root, "commit", "-q", "-m", "init");
        foreach (string file in new[] { "a.txt", "b.txt", "src/main.cs", "src/views/panel.cs" })
            File.WriteAllText(Path.Combine(root, file), "two\n");
        return root;
    }

    private static MainWindow Open(AppSettings settings, params string[] files)
    {
        SettingsStore.UseDirectory(TestDirs.New());
        var w = new MainWindow(settings, files);
        w.Show();
        Until(() => w.StartupCompleted);
        w.SideTabs.SelectedItem = w.GitTab;
        return w;
    }

    private static void Until(Func<bool> done, int seconds = 30)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
        Assert.True(done(), "timed out");
    }

    private static void Pump(int times = 20)
    {
        for (int i = 0; i < times; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    }

    private static GitPanel Panel(MainWindow w) => w.GetVisualDescendants().OfType<GitPanel>().Single();

    private static ListBox Unstaged(MainWindow w) => Panel(w).GetVisualDescendants().OfType<ListBox>().First();

    private static OpenFilesModel Files(MainWindow w) => (OpenFilesModel)w.DataContext!;

    private static IEnumerable<EditorDocument> Listed(MainWindow w) => Files(w).TopItems.SelectMany(Flatten);

    private static IEnumerable<EditorDocument> Flatten(object item) => item switch
    {
        EditorDocument doc => [doc],
        FileGroup group => group.Items.SelectMany(Flatten),
        _ => [],
    };

    [AvaloniaFact]
    public async Task FilesOpenedFromTheGitTab_AreForALook_UntilEditedOrAddedToOpenFiles()
    {
        if (!GitService.IsAvailable) return;
        string root = await Repository();
        string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.txt"), main = Path.Combine(root, "src", "main.cs");
        string mine = Path.Combine(root, "src", "views", "panel.cs");
        var w = Open(new AppSettings(), mine);
        var panel = Panel(w);
        Until(() => GitPanel.AllRows(Unstaged(w)).Count() == 4);
        EditorDocument Doc(string path) => Files(w).FindByPath(path)!;

        // A click on a row: the comparison of a file opened for a look, not added to Open files.
        panel.SelectRows(staged: false, r => r.Name == "a.txt");
        Until(() => w.CurrentDiffView is not null && Files(w).FindByPath(a) is not null);
        Assert.True(Doc(a).Temporary);
        Assert.Same(Doc(a), Files(w).Active);
        Assert.DoesNotContain(Doc(a), Listed(w));
        Assert.Contains(Doc(mine), Listed(w));
        Assert.DoesNotContain(Files(w).MostRecentlyUsed(), d => d.FilePath == a);

        // The next row's file takes its place: the first one is closed.
        var first = Doc(a);
        panel.SelectRows(staged: false, r => r.Name == "b.txt");
        Until(() => Files(w).FindByPath(b) is not null && first.IsClosed);
        Assert.Null(Files(w).FindByPath(a));
        Assert.True(Doc(b).Temporary);

        // "Open file" from the Git tab is for a look too.
        panel.RequestOpen(GitPanel.AllRows(Unstaged(w)).Single(r => r.Name == "main.cs"));
        Until(() => Files(w).FindByPath(main) is { } opened && ReferenceEquals(opened, Files(w).Active) && w.CurrentDiffView is null);
        Pump();
        Assert.True(Doc(main).Temporary);
        Assert.Null(Files(w).FindByPath(b));
        Assert.DoesNotContain(Doc(main), Listed(w));

        // Edited, it is the user's: listed, and kept when another file is shown.
        Doc(main).Document.Insert(0, "edited ");
        Pump();
        Assert.False(Doc(main).Temporary);
        Assert.Contains(Doc(main), Listed(w));

        // "Add to Open files" keeps a file without editing it.
        panel.SelectRows(staged: false, r => r.Name == "b.txt");
        Until(() => Files(w).FindByPath(b) is { Temporary: true } && w.CurrentDiffView is not null);
        panel.RequestKeep(GitPanel.AllRows(Unstaged(w)).Single(r => r.Name == "b.txt"));
        Until(() => Files(w).FindByPath(b) is { Temporary: false });
        Assert.NotNull(w.CurrentDiffView); // the comparison of it stays
        Assert.Contains(Doc(b), Listed(w));

        // A file shown for a look is not in the session.
        panel.SelectRows(staged: false, r => r.Name == "a.txt");
        Until(() => Files(w).FindByPath(a) is { Temporary: true });
        Assert.Equal([mine, main, b], w.SessionFilesForTests());
        Doc(main).Document.UndoStack.MarkAsOriginalFile();
        w.Close();
    }

    [AvaloniaFact]
    public async Task TheGitLists_ByFolder_AreATreeThatFolds_ByNameAndByDate_FlatLists()
    {
        if (!GitService.IsAvailable) return;
        string root = await Repository();
        File.SetLastWriteTimeUtc(Path.Combine(root, "src", "main.cs"), DateTime.UtcNow.AddHours(1));
        var settings = new AppSettings();
        var w = Open(settings, Path.Combine(root, "a.txt"));
        var panel = Panel(w);
        Until(() => GitPanel.AllRows(Unstaged(w)).Count() == 4);

        static string Item(object item) => item switch
        {
            GitFolderRow f => $"{new string(' ', f.Depth)}[{f.Display}]",
            GitRow r => $"{new string(' ', Math.Max(0, r.Depth))}{r.Name}",
            _ => "?",
        };
        string[] Shown() => ((System.Collections.IEnumerable)Unstaged(w).ItemsSource!).Cast<object>().Select(Item).ToArray();

        // By folder (the default): folders first, nested, then the files of the root.
        Assert.Equal(FileListMode.Folders, panel.ListMode);
        Assert.Equal(["[src]", " [views]", "  panel.cs", " main.cs", "a.txt", "b.txt"], Shown());

        // A click on a folder folds it (it is not selected), another unfolds it.
        var src = ((System.Collections.IEnumerable)Unstaged(w).ItemsSource!).OfType<GitFolderRow>().First();
        Unstaged(w).SelectedItems!.Add(src);
        Pump();
        Assert.Equal(["[src]", "a.txt", "b.txt"], Shown());
        Assert.Empty(Unstaged(w).SelectedItems!);
        Assert.Null(w.CurrentDiffView);
        Assert.Equal(2, ((System.Collections.IEnumerable)Unstaged(w).ItemsSource!).OfType<GitFolderRow>().Single().Count);
        Unstaged(w).SelectedItems!.Add(((System.Collections.IEnumerable)Unstaged(w).ItemsSource!).OfType<GitFolderRow>().Single());
        Pump();
        Assert.Equal(6, Shown().Length);

        // By name and by date: one list, each file with its folder.
        var modes = panel.ListModes.Children.OfType<ToggleButton>().ToList();
        Assert.Equal(3, modes.Count);
        modes[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(["a.txt", "b.txt", "main.cs", "panel.cs"], Shown());
        Assert.Equal([false, true, false], modes.Select(m => m.IsChecked == true));
        modes[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("main.cs", Shown()[0]);
        Assert.Equal("Modified", settings.GitListMode);
        w.Close();
    }

    [AvaloniaFact]
    public async Task ARightClickOnAFile_SelectsItForItsMenu_AndShowsNothing()
    {
        // The first right click on a file showed its changes, which took the focus and closed the menu as it opened
        // (user's report).
        if (!GitService.IsAvailable) return;
        string root = await Repository();
        string a = Path.Combine(root, "a.txt");
        var w = Open(new AppSettings(), Path.Combine(root, "b.txt"));
        Until(() => GitPanel.AllRows(Unstaged(w)).Count() == 4);
        w.UpdateLayout();
        var list = Unstaged(w);
        var row = GitPanel.AllRows(list).Single(r => r.Name == "a.txt");
        var item = (Control)list.ContainerFromItem(row)!;
        var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), w)!.Value;
        w.MouseDown(point, MouseButton.Right);
        w.MouseUp(point, MouseButton.Right);
        Pump();
        Assert.Contains(row, list.SelectedItems!.OfType<GitRow>());
        Assert.Null(w.CurrentDiffView);
        Assert.Null(Files(w).FindByPath(a));

        // Its menu: "Preview file" (for a look) and "Open file" (one of the open files).
        var menu = list.ContextMenu!;
        menu.Open(list);
        Pump();
        var headers = menu.Items.OfType<MenuItem>().Select(m => m.Header as string).ToList();
        Assert.Contains(Loc.T("Git.PeekFile"), headers);
        Assert.Contains(Loc.T("Git.OpenFile"), headers);
        Assert.True(headers.IndexOf(Loc.T("Git.PeekFile")) < headers.IndexOf(Loc.T("Git.OpenFile")));
        menu.Close();

        // A left click shows its changes, as before.
        list.SelectedItems!.Clear();
        Pump();
        w.MouseDown(point, MouseButton.Left);
        w.MouseUp(point, MouseButton.Left);
        Until(() => w.CurrentDiffView is not null);
        w.Close();
    }

    [AvaloniaFact]
    public async Task TheTwoLists_ShareTheHeight_AsTheSplitterBetweenThemIsMoved()
    {
        if (!GitService.IsAvailable) return;
        string root = await Repository();
        var settings = new AppSettings();
        var w = Open(settings, Path.Combine(root, "a.txt"));
        Until(() => GitPanel.AllRows(Unstaged(w)).Any());
        var panel = Panel(w);
        Assert.InRange(panel.ListsSplit, 0.49, 0.51);
        Assert.True(panel.ListsSplitter.IsVisible);
        Assert.NotEqual(Avalonia.Media.Brushes.Transparent, panel.ListsSplitter.Background);
        w.UpdateLayout();
        double before = Unstaged(w).Bounds.Height;
        panel.ListsSplit = 0.75;
        panel.ListsSplitter.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragCompletedEvent });
        w.UpdateLayout();
        Assert.True(Unstaged(w).Bounds.Height > before + 20, $"{before} -> {Unstaged(w).Bounds.Height}");
        Assert.InRange(settings.GitListsSplit, 0.74, 0.76);
        w.Close();

        // The next window has them so.
        var next = Open(settings, Path.Combine(root, "a.txt"));
        Assert.InRange(Panel(next).ListsSplit, 0.74, 0.76);
        next.Close();
    }

    [AvaloniaFact]
    public void TheChosenSideTab_IsOnePieceWithThePanelBelowIt()
    {
        // The tabs were set apart from the panel by a line under the chosen one too, and in another colour (user's report).
        var w = Open(new AppSettings());
        w.UpdateLayout();
        double Bottom(TabItem tab) => tab.TranslatePoint(new Point(0, tab.Bounds.Height), w)!.Value.Y;
        // A tab of the row next to the panel (the test's text shaper makes the words wider, and the tabs can wrap).
        var tabs = w.SideTabs.Items.OfType<TabItem>().Where(t => t.IsVisible).ToList();
        var chosen = tabs.MaxBy(Bottom)!;
        var other = tabs.Where(t => t != chosen).MaxBy(Bottom)!;
        w.SideTabs.SelectedItem = chosen;
        w.UpdateLayout();
        var host = w.SideTabs.GetVisualDescendants().OfType<ContentPresenter>().Single(c => c.Name == "PART_SelectedContentHost");
        double hostTop = host.TranslatePoint(default, w)!.Value.Y;
        Assert.Equal(1, host.BorderThickness.Top);
        Assert.True(Bottom(chosen) >= hostTop + host.BorderThickness.Top - 0.01, $"tab bottom {Bottom(chosen)}, panel top {hostTop}");
        Assert.True(Bottom(other) <= hostTop + 0.01, $"other tab bottom {Bottom(other)}, panel top {hostTop}");
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)host.Background!).Color, ((Avalonia.Media.ISolidColorBrush)chosen.Background!).Color);
        // The chosen tab is drawn over the panel's line.
        var strip = w.SideTabs.GetVisualDescendants().OfType<ItemsPresenter>().First();
        Assert.True(strip.ZIndex > host.ZIndex);
        w.Close();
    }

    [AvaloniaFact]
    public async Task TheListOptions_AreTheFirstRow_OfBothTabs_AsWordsNotButtons()
    {
        if (!GitService.IsAvailable) return;
        string root = await Repository();
        var w = Open(new AppSettings(), Path.Combine(root, "a.txt"));
        Until(() => GitPanel.AllRows(Unstaged(w)).Any());
        w.UpdateLayout();
        var git = Panel(w).ListModes;
        double gitTop = git.TranslatePoint(default, w)!.Value.Y;
        w.SideTabs.SelectedItem = w.FilesTab;
        Pump();
        w.UpdateLayout();
        double filesTop = w.FileListModes.TranslatePoint(default, w)!.Value.Y;
        Assert.InRange(gitTop, filesTop - 0.5, filesTop + 0.5);
        Assert.All(git.Children.Concat(w.FileListModes.Children), option => Assert.Contains("option", option.Classes));

        // One framed group, the chosen option filled and the others not: one excludes the others (user's request).
        foreach (var options in new[] { git, w.FileListModes })
        {
            var group = Assert.IsType<Border>(options.Parent);
            Assert.Contains("optionGroup", group.Classes);
            Assert.Equal(1, group.BorderThickness.Left);
            var buttons = options.Children.OfType<ToggleButton>().ToList();
            Assert.Single(buttons, b => b.IsChecked == true);
            Avalonia.Media.IBrush? Fill(ToggleButton b) =>
                b.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter").Background;
            var chosen = Fill(buttons.Single(b => b.IsChecked == true));
            Assert.True(chosen is Avalonia.Media.ISolidColorBrush { Color.A: > 0 }, "the chosen option is filled");
            Assert.All(buttons.Where(b => b.IsChecked != true), b => Assert.NotEqual(chosen, Fill(b)));
        }
        w.Close();
    }
}
