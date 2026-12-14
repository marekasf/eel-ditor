using EelDitor.Core.Files;

namespace EelDitor.Core.Tests;

public sealed class FileMonitorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "EelDitor.MonitorTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void AFileWhoseFolderComesBack_IsWatched()
    {
        // The path was taken before its folder was checked: with the folder missing, no watcher was made, and every
        // later call returned early, so the file was never watched (docs/CODE_REVIEW.md, 9).
        string path = Path.Combine(_root, "later", "a.txt");
        using var monitor = new FileMonitor(TimeSpan.FromMilliseconds(50));
        using var changed = new ManualResetEventSlim();
        monitor.Changed += p => { if (FileMonitor.PathComparer.Equals(p, path)) changed.Set(); };

        monitor.Watch(path);
        Assert.False(monitor.HasWatcher(path));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        monitor.WatchFoldersBack();
        Assert.True(monitor.HasWatcher(path));
        File.WriteAllText(path, "x");
        Assert.True(changed.Wait(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void WatchedAgain_MakesTheMissingWatcher_AndUnwatchedFilesStayUnwatched()
    {
        string path = Path.Combine(_root, "dir", "a.txt");
        using var monitor = new FileMonitor();
        monitor.Watch(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        monitor.Watch(path);
        Assert.True(monitor.HasWatcher(path));

        monitor.Unwatch(path);
        Assert.False(monitor.HasWatcher(path));
        monitor.WatchFoldersBack();
        Assert.False(monitor.HasWatcher(path));
    }
}
