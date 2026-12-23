using Avalonia.Input;

namespace EelDitor.App.Services;

/// <summary>
/// The modifier keys of this system. The commands are written with Ctrl (Windows and Linux); on macOS Ctrl means Cmd,
/// as in every Mac program (reported by a macOS user: 241 shortcuts wanted Ctrl). Words are moved over and deleted
/// with Option there, and a dragged selection is copied with Option.
/// </summary>
internal static class Shortcuts
{
    /// <summary>Pretends to be (or not to be) on macOS in tests; null: as the system is.</summary>
    internal static bool? MacForTests { get; set; }

    public static bool IsMac => MacForTests ?? OperatingSystem.IsMacOS();

    /// <summary>The modifier of the commands: Cmd on macOS, Ctrl elsewhere.</summary>
    public static KeyModifiers Command => IsMac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Moving over and deleting by words; copying a dragged selection: Option on macOS, Ctrl elsewhere.</summary>
    public static KeyModifiers Word => IsMac ? KeyModifiers.Alt : KeyModifiers.Control;

    /// <summary>Whether the command modifier (Cmd on macOS, Ctrl elsewhere) is held.</summary>
    public static bool HasCommand(KeyModifiers modifiers) => modifiers.HasFlag(Command);

    /// <summary>A gesture written for Windows (Ctrl+…) as it is pressed on this system: on macOS Ctrl is Cmd.</summary>
    public static KeyGesture ForSystem(KeyGesture gesture) =>
        IsMac && gesture.KeyModifiers.HasFlag(KeyModifiers.Control)
            ? new KeyGesture(gesture.Key, (gesture.KeyModifiers & ~KeyModifiers.Control) | KeyModifiers.Meta)
            : gesture;

    /// <summary>The name of a modifier as written in a shortcut (Ctrl, Alt, Shift), as this system names it.</summary>
    public static string ModifierName(string name) => !IsMac ? name : name switch
    {
        "Ctrl" => "⌘",
        "Alt" => "⌥",
        "Shift" => "⇧",
        _ => name,
    };
}
