using EelDitor.App.Services;

namespace EelDitor.App.Tests;

public class SettingsStoreTests
{
    [Fact]
    public void TwoWindows_KeepEachOthersChanges()
    {
        // Each window wrote its whole copy, loaded at its start: a theme set in one window was undone when another
        // (a solution window, a --new-window) saved, and so were the recent files (docs/CODE_REVIEW.md, 5).
        SettingsStore.UseDirectory(TestDirs.New());
        var first = new AppSettings { FontSize = 15 };
        first.RecentFiles.Add("old.md");
        SettingsStore.Save(first); // what both windows start from
        var main = SettingsStore.Load();
        var solution = SettingsStore.Load();

        main.Theme = AppTheme.Light;
        main.RecentFiles.Insert(0, "main.md");
        SettingsStore.Save(main);
        solution.FindHistory.Insert(0, "needle");
        solution.RecentFiles.Insert(0, "solution.md");
        solution.RecentFiles.Remove("old.md");
        SettingsStore.Save(solution);
        main.FontSize = 16;
        SettingsStore.Save(main); // writes its font size only: the solution window's changes stay

        var next = SettingsStore.Load();
        Assert.Equal(AppTheme.Light, next.Theme);
        Assert.Equal(16, next.FontSize);
        Assert.Equal(["needle"], next.FindHistory);
        Assert.Equal(["solution.md", "main.md"], next.RecentFiles); // "old.md" was removed by the solution window
        Assert.Empty(Directory.GetFiles(SettingsStore.Directory, "*.tmp"));
    }
}
