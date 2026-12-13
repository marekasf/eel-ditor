using System.Runtime.InteropServices;

namespace EelDitor.App.Tests;

public class DllSearchTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string name);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr module);

    [Fact]
    public void ADllPutInTheCurrentFolder_IsNotLoadedByName()
    {
        if (!OperatingSystem.IsWindows()) return;
        // The current folder of a program started for a file from Explorer is that file's folder.
        string folder = Path.Combine(Path.GetTempPath(), "EelDitor.DllTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string system = Path.Combine(Environment.SystemDirectory, "version.dll");
        File.Copy(system, Path.Combine(folder, "eel_planted_before.dll"));
        File.Copy(system, Path.Combine(folder, "eel_planted_after.dll"));
        string previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = folder;
            IntPtr before = LoadLibraryW("eel_planted_before.dll");
            Assert.NotEqual(IntPtr.Zero, before); // what Windows does by itself
            FreeLibrary(before);

            EelDitor.App.Services.DllSearch.LeaveOutCurrentFolder();
            IntPtr after = LoadLibraryW("eel_planted_after.dll");
            if (after != IntPtr.Zero) FreeLibrary(after);
            Assert.Equal(IntPtr.Zero, after);
        }
        finally
        {
            Environment.CurrentDirectory = previous;
            try { Directory.Delete(folder, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
