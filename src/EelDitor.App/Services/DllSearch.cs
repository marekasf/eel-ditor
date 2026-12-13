using System.Runtime.InteropServices;

namespace EelDitor.App.Services;

/// <summary>Where Windows may look for the DLLs the program and its libraries load by name.</summary>
internal static partial class DllSearch
{
    /// <summary>
    /// Windows looks for a DLL that is in neither the program's nor the system's folders in the current folder too, and
    /// a program started for a file from Explorer has that file's folder as its current folder: a DLL put next to a
    /// document (an archive unpacked, a download folder) would be loaded by name into the editor. With an empty DLL
    /// directory the current folder is no longer searched.
    /// </summary>
    public static void LeaveOutCurrentFolder()
    {
        if (OperatingSystem.IsWindows()) SetDllDirectoryW("");
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetDllDirectoryW(string path);
}
