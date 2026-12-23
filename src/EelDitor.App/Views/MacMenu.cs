using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EelDitor.App.Views;

/// <summary>
/// The window's menu as macOS shows menus: in the bar at the top of the screen (reported by a macOS user: the menu
/// sat inside the window). A mirror of the window's own menu, so both have the same items, labels, shortcuts and
/// commands: a native item clicks its menu item, and before a submenu opens it is built again from its menu item,
/// after that item's own preparation (enabled and checked states, the encodings, recent files).
/// </summary>
internal static class MacMenu
{
    public static NativeMenu Mirror(Menu menu)
    {
        var root = new NativeMenu();
        foreach (var top in menu.Items.OfType<MenuItem>()) root.Add(SubmenuOf(top));
        return root;
    }

    private static NativeMenuItem SubmenuOf(MenuItem item)
    {
        var native = new NativeMenuItem(Header(item)) { Menu = new NativeMenu() };
        Fill(native.Menu, item);
        native.Menu.NeedsUpdate += (_, _) =>
        {
            // What the window's menu does as it opens (a top menu refreshes the commands' states; the encodings and
            // indentation fill themselves in).
            item.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, item));
            Fill(native.Menu, item);
            native.IsEnabled = item.IsEnabled;
        };
        native.IsEnabled = item.IsEnabled;
        return native;
    }

    private static void Fill(NativeMenu target, MenuItem source)
    {
        target.Items.Clear();
        foreach (var child in source.Items)
        {
            if (child is Separator) target.Add(new NativeMenuItemSeparator());
            else if (child is MenuItem m && (m.Items.Count > 0 || m.Tag as string == SubmenuTag)) target.Add(SubmenuOf(m));
            else if (child is MenuItem leaf) target.Add(LeafOf(leaf));
        }
    }

    /// <summary>Marks a menu item that is a submenu filled only as it opens (it can be empty before).</summary>
    public const string SubmenuTag = "submenu";

    private static NativeMenuItem LeafOf(MenuItem item)
    {
        var native = new NativeMenuItem(Header(item))
        {
            Gesture = item.InputGesture,
            IsEnabled = item.IsEnabled,
            ToggleType = item.ToggleType switch
            {
                MenuItemToggleType.CheckBox => NativeMenuItemToggleType.CheckBox,
                MenuItemToggleType.Radio => NativeMenuItemToggleType.Radio,
                _ => NativeMenuItemToggleType.None,
            },
            IsChecked = item.IsChecked,
        };
        // Lists whose current choice is marked by a ✓ icon (the encodings, the line ends).
        if (item.ToggleType == MenuItemToggleType.None && item.Icon is TextBlock { Text: "✓" })
        {
            native.ToggleType = NativeMenuItemToggleType.CheckBox;
            native.IsChecked = true;
        }
        if (ToolTip.GetTip(item) is string tip) native.ToolTip = tip;
        native.Click += (_, _) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        return native;
    }

    /// <summary>The label without access-key underscores (macOS menus have none); "a__b" is a literal underscore.</summary>
    internal static string Header(MenuItem item) =>
        (item.Header?.ToString() ?? "").Replace("__", "\u0001").Replace("_", "").Replace("\u0001", "_");
}
