using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace EelDitor.App.Editor;

/// <summary>
/// The last line transformer of the editor: symbols and emoji are never bold, whoever made the text bold (the Markdown
/// view, a TextMate theme in raw mode or in code files). See <see cref="SymbolText"/>.
/// </summary>
internal sealed class SymbolWeight : BatchedColorizer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        var bold = new List<(int Start, int End)>();
        foreach (var e in CurrentContext.VisualLine.Elements)
            if (e.TextRunProperties.Typeface.Weight != FontWeight.Normal)
            {
                int start = e.RelativeTextOffset, end = start + e.DocumentLength;
                if (bold.Count > 0 && bold[^1].End == start) bold[^1] = (bold[^1].Start, end);
                else bold.Add((start, end));
            }
        foreach (var (start, end) in BoldSymbols(CurrentContext.Document.GetText(line), bold))
            Change(line.Offset + start, line.Offset + end, Unbold);
    }

    public static void Unbold(VisualLineElement el)
    {
        var tf = el.TextRunProperties.Typeface;
        if (tf.Weight != FontWeight.Normal)
            el.TextRunProperties.SetTypeface(new Typeface(tf.FontFamily, tf.Style, FontWeight.Normal, tf.Stretch));
    }

    /// <summary>
    /// The runs of symbols of <paramref name="text"/> within the <paramref name="bold"/> ranges (in order, not
    /// overlapping). Only these are changed: each change cuts the line into more pieces for the text layout, and a line
    /// of 20 000 emoji, none of them bold, took minutes to show.
    /// </summary>
    public static IEnumerable<(int Start, int End)> BoldSymbols(string text, IReadOnlyList<(int Start, int End)> bold)
    {
        if (bold.Count == 0 || !SymbolText.HasSymbol(text)) yield break;
        int b = 0;
        foreach (var (start, length, symbols) in SymbolText.Runs(text))
        {
            if (!symbols) continue;
            int end = start + length;
            while (b < bold.Count && bold[b].End <= start) b++;
            for (int k = b; k < bold.Count && bold[k].Start < end; k++)
                yield return (Math.Max(start, bold[k].Start), Math.Min(end, bold[k].End));
        }
    }

    /// <summary>
    /// Adds it after TextMate's colorizer (installed first). The Markdown view's colorizer, added later, keeps its
    /// symbols at normal weight itself.
    /// </summary>
    public static void Install(TextView view) => view.LineTransformers.Add(new SymbolWeight());
}
