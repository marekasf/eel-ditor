using System.Reflection;
using Avalonia;
using Avalonia.Controls.Primitives;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace EelDitor.App.Editor;

/// <summary>
/// The main editor: an AvaloniaEdit editor whose scrolling range can reach <see cref="Tail"/> pixels below the last
/// line. The HTML preview follows the editor's scrolling and has none of its own; when the page is taller than what
/// the editor's last lines map to (a tall diagram at the end, a short file with a long page), this room lets the
/// editor scroll on until the end of the page is in view. It is 0 otherwise: the last line stops at the bottom edge.
/// AvaloniaEdit's <c>AllowScrollBelowDocument</c> adds a whole view, whatever is needed (rejected, see DESIGN.md).
/// </summary>
public sealed class TailTextEditor : TextEditor
{
    private sealed class TailTextArea(TailTextView view) : TextArea(view)
    {
        protected override Type StyleKeyOverride => typeof(TextArea);
    }

    /// <summary>
    /// A text view whose extent is AvaloniaEdit's plus the tail. Only <see cref="IScrollable.Extent"/> is implemented
    /// again: the interface's other members map to the inherited explicit implementations. AvaloniaEdit limits the
    /// offset to its private extent in <c>ArrangeOverride</c> and <c>MakeVisible</c>, so the private extent holds
    /// the tail during those two calls (and only then: its measure compares it with what it computes itself).
    /// </summary>
    private sealed class TailTextView : TextView, ILogicalScrollable
    {
        private static readonly FieldInfo? ExtentField =
            typeof(TextView).GetField("_scrollExtent", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static bool Supported => ExtentField?.FieldType == typeof(Size);

        protected override Type StyleKeyOverride => typeof(TextView);

        public double Tail;
        private bool _tailInExtent; // the private extent holds the tail now

        private Size BaseExtent => ExtentField?.GetValue(this) is Size size ? size : new Size(0, DocumentHeight);

        Size IScrollable.Extent
        {
            get
            {
                var extent = BaseExtent;
                return Tail > 0 && !_tailInExtent ? WithTailHeight(extent) : extent;
            }
        }

        /// <summary>The room is below the view's bottom edge when the text is shorter than the view.</summary>
        private Size WithTailHeight(Size extent) =>
            new(extent.Width, Math.Max(extent.Height, ((ILogicalScrollable)this).Viewport.Height) + Tail);

        private T WithTail<T>(Func<T> call)
        {
            if (Tail <= 0 || !Supported) return call();
            var extent = BaseExtent;
            ExtentField!.SetValue(this, WithTailHeight(extent));
            _tailInExtent = true;
            try { return call(); }
            finally
            {
                _tailInExtent = false;
                ExtentField.SetValue(this, extent);
            }
        }

        protected override Size ArrangeOverride(Size finalSize) => WithTail(() => base.ArrangeOverride(finalSize));

        public override void MakeVisible(Rect rectangle) => WithTail(() => { base.MakeVisible(rectangle); return 0; });
    }

    private readonly TailTextView _view;

    public TailTextEditor() : this(new TailTextView()) { }

    private TailTextEditor(TailTextView view) : base(new TailTextArea(view)) => _view = view;

    protected override Type StyleKeyOverride => typeof(TextEditor);

    /// <summary>Room below the last line, in pixels (0: the last line stops at the bottom edge).</summary>
    public double Tail
    {
        get => _view.Tail;
        set
        {
            value = double.IsFinite(value) ? Math.Max(0, Math.Round(value)) : 0;
            if (Math.Abs(value - _view.Tail) < 0.5) return;
            _view.Tail = value;
            var scrollable = (ILogicalScrollable)_view;
            scrollable.RaiseScrollInvalidated(EventArgs.Empty);
            // A shorter tail than the offset already in it: back to the new end.
            double last = Math.Max(0, scrollable.Extent.Height - scrollable.Viewport.Height);
            if (_view.VerticalOffset > last + 0.5) this.SetVerticalOffset(last);
        }
    }

    /// <summary>The largest offset without the tail: the last line at the bottom edge.</summary>
    public double TextEnd
    {
        get
        {
            var scrollable = (ILogicalScrollable)_view;
            return Math.Max(0, scrollable.Extent.Height - Tail - scrollable.Viewport.Height);
        }
    }
}
