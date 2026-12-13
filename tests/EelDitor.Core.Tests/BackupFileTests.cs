using System.Text;
using EelDitor.Core.Files;
using EelDitor.Core.Text;
using Xunit;

namespace EelDitor.Core.Tests;

public class BackupFileTests
{
    private static string NewDir() => Path.Combine(Path.GetTempPath(), "EelDitor.Tests", Guid.NewGuid().ToString("N"), "backup");

    [Fact]
    public void Backup_RoundTripsTextAndHeaderExactly()
    {
        string dir = NewDir();
        // Line endings of every kind, a tab, Polish letters, an emoji and a lone surrogate all come back as they were.
        string text = "a\r\nb\nc\rż\t😀" + '\uD800' + "end";
        var header = new BackupHeader
        {
            Id = BackupFile.NewId(), Instance = "abc", Path = @"C:\x\notes.md", CodePage = 1250, Bom = false,
            Eol = EolKind.Lf, MetadataDirty = true, BaseHash = "FF00", ChangedOnDisk = true, CaretOffset = 3,
        };
        BackupFile.Write(dir, header, text);
        var back = BackupFile.Read(BackupFile.PathOf(dir, header.Id));
        Assert.Equal(text, back.Text);
        Assert.Equal(header.Path, back.Header.Path);
        Assert.Equal(new TextEncoding(1250, false), back.Header.Encoding);
        Assert.Equal(EolKind.Lf, back.Header.Eol);
        Assert.True(back.Header.MetadataDirty);
        Assert.True(back.Header.ChangedOnDisk);
        Assert.Equal("FF00", back.Header.BaseHash);
        Assert.Equal(3, back.Header.CaretOffset);
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
    }

    [Fact]
    public void Backup_OnWindows_IsEncryptedForTheUser()
    {
        if (!OperatingSystem.IsWindows()) return;
        string dir = NewDir();
        string secret = "password: hunter2 — tajne hasło";
        var header = new BackupHeader { Id = BackupFile.NewId(), Path = @"C:\secret\file.txt" };
        BackupFile.Write(dir, header, secret);
        byte[] raw = File.ReadAllBytes(BackupFile.PathOf(dir, header.Id));
        foreach (var bytes in new[] { Encoding.Unicode.GetBytes("hunter2"), Encoding.UTF8.GetBytes("hunter2"), Encoding.UTF8.GetBytes("secret") })
            Assert.True(raw.AsSpan().IndexOf(bytes) < 0, "plain text found in the backup file");
        Assert.Equal(secret, BackupFile.Read(BackupFile.PathOf(dir, header.Id)).Text);
    }

    [Fact]
    public void DamagedOrForeignFile_IsRejected()
    {
        string dir = NewDir();
        var header = new BackupHeader { Id = BackupFile.NewId() };
        BackupFile.Write(dir, header, "text");
        string path = BackupFile.PathOf(dir, header.Id);
        File.WriteAllBytes(path, File.ReadAllBytes(path)[..11]); // cut short, as by a full disk
        var ex = Record.Exception(() => BackupFile.Read(path));
        Assert.True(ex is InvalidDataException or System.Security.Cryptography.CryptographicException, ex?.ToString());

        string other = Path.Combine(dir, "other" + BackupFile.Extension);
        File.WriteAllText(other, "hello");
        Assert.Throws<InvalidDataException>(() => BackupFile.Read(other));
    }

    [Fact]
    public void TwoWritesOfOneBackupAtOnce_BothSucceed()
    {
        // Both used "<id>.eelbak.tmp" opened without sharing: the close-time write beside a background one failed,
        // and the document was reported as unprotected.
        string dir = NewDir();
        var header = new BackupHeader { Id = BackupFile.NewId() };
        BackupFile.Write(dir, header, "first");
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            try { BackupFile.Write(dir, header, "text " + i); }
            catch (Exception ex) { errors.Add(ex); }
        });
        // Replacing the file can still be refused while another write moves its own over it (Windows); the
        // temporary file never is.
        Assert.DoesNotContain(errors, e => e.Message.Contains(".tmp", StringComparison.Ordinal));
        Assert.StartsWith("text ", BackupFile.Read(BackupFile.PathOf(dir, header.Id)).Text);
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
    }

    [Fact]
    public void TemporaryFilesLeftByACrash_AreDeletedWhenOld()
    {
        string dir = NewDir();
        Directory.CreateDirectory(dir);
        string old = Path.Combine(dir, BackupFile.NewId() + BackupFile.Extension + ".tmp");
        string oldNew = Path.Combine(dir, BackupFile.NewId() + BackupFile.Extension + ".1234abcd.tmp");
        string recent = Path.Combine(dir, BackupFile.NewId() + BackupFile.Extension + ".5678abcd.tmp"); // being written
        foreach (var f in new[] { old, oldNew, recent }) File.WriteAllText(f, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        File.SetLastWriteTimeUtc(oldNew, DateTime.UtcNow.AddDays(-1));
        BackupFile.DeleteStaleTemporaries(dir, TimeSpan.FromHours(1));
        Assert.Equal([recent], Directory.GetFiles(dir));
    }

    [Fact]
    public void BadId_CannotLeaveTheFolder()
    {
        Assert.Throws<InvalidDataException>(() => BackupFile.PathOf(NewDir(), @"..\..\evil"));
    }

    [Fact]
    public void InstanceLock_IsAliveWhileHeld_AndFreeAfterwards()
    {
        string dir = NewDir();
        var held = BackupInstanceLock.Acquire(dir);
        Assert.True(BackupInstanceLock.IsAlive(dir, held.Id));
        held.Dispose();
        Assert.False(BackupInstanceLock.IsAlive(dir, held.Id));
        Assert.False(BackupInstanceLock.IsAlive(dir, BackupFile.NewId()));
    }
}
