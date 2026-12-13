namespace EelDitor.Core.Files;

/// <summary>
/// Programs the editor starts, found where they are installed: in the folders of PATH given in full. Started by name
/// alone, a program is looked for in the current folder first (Windows does so, and .NET as Windows), and the editor's
/// current folder can be one a file was opened from: a git.exe put next to a downloaded document would have run in
/// place of git. A relative PATH entry (".") is the current folder as well and is skipped.
/// </summary>
public static class Executables
{
    /// <summary>The full path of <paramref name="name"/> (e.g. "git.exe") in a folder of <paramref name="path"/> (PATH), or null.</summary>
    public static string? Find(string name, string? path = null)
    {
        path ??= Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = entry.Trim().Trim('"');
            try
            {
                if (!Path.IsPathFullyQualified(dir)) continue;
                string candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>A program of Windows itself, by its full path (System32, or the Windows folder).</summary>
    public static string System(string name)
    {
        string inSystem = Path.Combine(Environment.SystemDirectory, name);
        return File.Exists(inSystem) ? inSystem : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), name);
    }
}
