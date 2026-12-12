using AvaloniaEdit.Rendering;

namespace EelDitor.App.Editor;

/// <summary>
/// A colorizer whose changes to parts of a line (<see cref="Change"/>) are made at once, when the line is done.
/// AvaloniaEdit's <see cref="DocumentColorizingTransformer.ChangeLinePart"/> walks all the line's elements for each
/// part and cuts them there: a line of thousands of styles, table pipes, "&lt;br&gt;" or emoji took that many times the
/// whole line, minutes for one line. Here the elements are cut once at every edge, then each change, in the order
/// asked, goes to the elements within its part, as <see cref="ColorizingTransformer.ChangeVisualElements"/> would.
/// </summary>
internal abstract class BatchedColorizer : DocumentColorizingTransformer
{
    private readonly List<(int Start, int End, Action<VisualLineElement> Action)> _changes = [];

    /// <summary>Changes the document range [<paramref name="start"/>, <paramref name="end"/>) when the line is done.</summary>
    protected void Change(int start, int end, Action<VisualLineElement> action)
    {
        if (end > start) _changes.Add((start, end, action));
    }

    protected override void Colorize(ITextRunConstructionContext context)
    {
        _changes.Clear();
        base.Colorize(context);
        if (_changes.Count == 0) return;
        try { Apply(context.VisualLine, CurrentElements); }
        finally { _changes.Clear(); }
    }

    private void Apply(VisualLine line, IList<VisualLineElement> elements)
    {
        int first = line.FirstDocumentLine.Offset;
        // Document offsets to visual columns, as VisualLine.GetVisualColumn: the first element whose text reaches it.
        int Column(int offset)
        {
            int relative = offset - first, lo = 0, hi = elements.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (elements[mid].RelativeTextOffset + elements[mid].DocumentLength >= relative) { found = mid; hi = mid - 1; }
                else lo = mid + 1;
            }
            return found >= 0 && elements[found].RelativeTextOffset <= relative ? elements[found].GetVisualColumn(relative) : line.VisualLength;
        }
        var parts = _changes.Select(c => (Start: Column(c.Start), End: Column(c.End), c.Action)).Where(p => p.Start < p.End).ToList();
        if (parts.Count == 0) return;

        // Cut the elements that can be cut at every edge of a part.
        var cuts = parts.SelectMany(p => new[] { p.Start, p.End }).Distinct().Order().ToArray();
        var cut = new List<VisualLineElement>(elements.Count + cuts.Length);
        int c = 0;
        foreach (var element in elements)
        {
            var piece = element;
            while (c < cuts.Length && cuts[c] <= piece.VisualColumn) c++;
            while (c < cuts.Length && cuts[c] < piece.VisualColumn + piece.VisualLength && piece.CanSplit)
            {
                var two = new List<VisualLineElement> { piece };
                piece.Split(cuts[c], two, 0);
                cut.Add(two[0]);
                piece = two[1];
                c++;
            }
            cut.Add(piece);
        }
        elements.Clear();
        foreach (var e in cut) elements.Add(e);

        // Each change to the elements that start in its part and end within it.
        foreach (var (start, end, action) in parts)
        {
            int lo = 0, hi = cut.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (cut[mid].VisualColumn < start) lo = mid + 1; else hi = mid;
            }
            for (int k = lo; k < cut.Count && cut[k].VisualColumn < end; k++)
                if (cut[k].VisualColumn + cut[k].VisualLength <= end) action(cut[k]);
        }
    }
}
