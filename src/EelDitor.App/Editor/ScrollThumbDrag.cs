using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace EelDitor.App.Editor;

/// <summary>
/// Dragging the thumb of any scrollbar puts it where the pointer is. Avalonia's track adds up the movements instead,
/// each measured from the thumb as last laid out: when a frame takes long (a large file) and several movements come
/// before the next one, the thumb drifts away from the pointer, and so it does when the range changes under it.
/// </summary>
internal static class ScrollThumbDrag
{
    private static Thumb? _thumb;
    private static Point _grab; // where in the thumb it was taken

    /// <summary>A thumb is held: background work that would change the scrollbar's range waits.</summary>
    public static bool Active => _thumb is not null;

    static ScrollThumbDrag()
    {
        InputElement.PointerPressedEvent.AddClassHandler<Thumb>(Pressed, RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerMovedEvent.AddClassHandler<Thumb>(Moved, RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<Thumb>((t, _) => Release(t), RoutingStrategies.Bubble, handledEventsToo: true);
        InputElement.PointerCaptureLostEvent.AddClassHandler<Thumb>((t, _) => Release(t), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Registers the handlers (once, by the static constructor).</summary>
    public static void Register() { }

    private static void Pressed(Thumb thumb, PointerPressedEventArgs e)
    {
        if (thumb.GetVisualParent() is not Track track || track.TemplatedParent is not ScrollBar) return;
        if (!e.GetCurrentPoint(thumb).Properties.IsLeftButtonPressed) return;
        track.IgnoreThumbDrag = true;
        _thumb = thumb;
        _grab = e.GetPosition(thumb);
    }

    private static void Moved(Thumb thumb, PointerEventArgs e)
    {
        if (thumb != _thumb) return;
        if (thumb.GetVisualParent() is not Track { TemplatedParent: ScrollBar bar } track
            || !e.GetCurrentPoint(thumb).Properties.IsLeftButtonPressed)
        {
            Release(thumb);
            return;
        }
        bool vertical = bar.Orientation == Orientation.Vertical;
        var at = e.GetPosition(track) - _grab;
        double room = vertical ? track.Bounds.Height - thumb.Bounds.Height : track.Bounds.Width - thumb.Bounds.Width;
        if (room <= 0) return;
        double part = Math.Clamp((vertical ? at.Y : at.X) / room, 0, 1);
        bar.SetCurrentValue(RangeBase.ValueProperty, bar.Minimum + part * (bar.Maximum - bar.Minimum));
    }

    private static void Release(Thumb thumb)
    {
        if (thumb == _thumb) _thumb = null;
    }
}
