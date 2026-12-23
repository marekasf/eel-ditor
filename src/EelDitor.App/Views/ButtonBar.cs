using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace EelDitor.App.Views;

/// <summary>
/// A mini toolbar: small, low buttons a little apart, on a strip across the whole panel with the window's chrome
/// colour and a line above and below, so it separates what is above it from what is below (like the main toolbar).
/// The Git tab's actions. (How a list is shown is a row of options, <see cref="OptionBar"/>, not buttons.)
/// </summary>
internal static class ButtonBar
{
    public const double Height = 22;

    /// <summary>
    /// Styles the buttons and puts them into <paramref name="panel"/> (a new one when null); returns the strip that
    /// holds the panel, to be placed across the whole width. A wrap panel puts buttons that do not fit on a next row.
    /// </summary>
    public static Border Strip(IReadOnlyList<Button> buttons, Panel? panel = null)
    {
        panel ??= new StackPanel();
        if (panel is StackPanel stack)
        {
            stack.Orientation = Orientation.Horizontal;
            stack.Spacing = 4;
        }
        foreach (var b in buttons)
        {
            b.FontSize = 12;
            b.Padding = new Thickness(10, 0);
            b.MinHeight = 0;
            b.Height = Height;
            b.VerticalContentAlignment = VerticalAlignment.Center;
            b.CornerRadius = new CornerRadius(3);
            if (panel is WrapPanel) b.Margin = new Thickness(0, 2, 4, 2);
            panel.Children.Add(b);
        }
        return new Border { Child = panel, Padding = new Thickness(6, panel is WrapPanel ? 2 : 4), BorderThickness = new Thickness(0, 1) }
            .Res(Border.BackgroundProperty, "ChromeBrush").Res(Border.BorderBrushProperty, "BorderSubtleBrush");
    }
}

/// <summary>
/// How a list is shown (by folder, by name, by date): a choice, not buttons, since choosing one does nothing but show
/// the list another way (buttons are actions). Radio buttons (a small circle before each word, a dot in the chosen
/// one), so one visibly excludes the others and the row does not look like a second row of tabs (user's request:
/// the segments of a framed group did). The first row of the Open files and the Git tabs, so the choice is at the same
/// place in both.
/// </summary>
internal static class OptionBar
{
    /// <summary>
    /// Styles the options (class <c>option</c>) and puts them into <paramref name="panel"/>, which wraps them to a next
    /// row in a narrow panel; returns the row that holds it. Radio buttons in one panel exclude one another.
    /// </summary>
    public static Border Row(IReadOnlyList<RadioButton> options, WrapPanel panel)
    {
        panel.Orientation = Orientation.Horizontal;
        foreach (var option in options)
        {
            option.Classes.Add("option");
            option.Focusable = false;
            panel.Children.Add(option);
        }
        return new Border { Child = panel, Padding = new Thickness(7, 5, 2, 1) };
    }
}
