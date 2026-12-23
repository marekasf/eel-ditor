using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using EelDitor.App.Services;

namespace EelDitor.App.Editor;

/// <summary>
/// Draws only the first <see cref="LongLines.ShownLength"/> characters of a line; the rest of the line is one mark
/// ("… more characters: 1 896 610"), as a fold is one mark for the lines it hides. Display only: the text is whole
/// (copied, searched, saved), only not drawn. See <see cref="LongLines"/> for why.
/// <para>A line transformer that runs before the colorizers, so that they colour the drawn part only. The Markdown
/// view's <see cref="LongLineGenerators"/>, which runs before it, builds the elements of the drawn part only.</para>
/// </summary>
internal sealed class LongLineCut : IVisualLineTransformer
{
    private LongLineCut() { }

    /// <summary>Puts the cut first among the editor's line transformers.</summary>
    public static void Attach(TextEditor editor) => editor.TextArea.TextView.LineTransformers.Insert(0, new LongLineCut());

    public void Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements)
    {
        var visual = context.VisualLine;
        var line = visual.FirstDocumentLine;
        if (line.Length <= LongLines.ShownLength || visual.LastDocumentLine != line || !LongLineGenerators.Supported) return;
        int i = 0;
        while (i < elements.Count && elements[i].RelativeTextOffset + elements[i].DocumentLength <= LongLines.ShownLength) i++;
        if (i >= elements.Count) return;
        var first = elements[i];
        var replacement = new List<VisualLineElement>(2);
        int cut = LongLines.ShownLength;
        if (first.RelativeTextOffset < cut)
        {
            // Plain text is cut where the drawn part ends; another element (a link, a hidden marker) is kept whole.
            if (first is VisualLineText) replacement.Add(new VisualLineText(visual, cut - first.RelativeTextOffset));
            else { replacement.Add(first); cut = first.RelativeTextOffset + first.DocumentLength; }
        }
        else cut = first.RelativeTextOffset;
        int rest = line.Length - cut;
        if (rest <= 0) return;
        var properties = new VisualLineElementTextRunProperties(first.TextRunProperties);
        if (properties.ForegroundBrush is ISolidColorBrush brush) properties.SetForegroundBrush(new SolidColorBrush(brush.Color, 0.55));
        properties.SetTypeface(new Typeface(properties.Typeface.FontFamily, FontStyle.Italic, properties.Typeface.Weight));
        var mark = new FormattedTextElement(" " + Loc.T("Editor.LineCut", rest.ToString("N0")) + " ", rest);
        foreach (var e in replacement)
            if (!ReferenceEquals(e, first)) LongLineGenerators.SetProperties(e, new VisualLineElementTextRunProperties(first.TextRunProperties));
        LongLineGenerators.SetProperties(mark, properties);
        replacement.Add(mark);
        visual.ReplaceElement(i, elements.Count - i, [.. replacement]);
    }
}
