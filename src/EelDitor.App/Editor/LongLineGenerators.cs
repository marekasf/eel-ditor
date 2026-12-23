using System.Reflection;
using AvaloniaEdit.Rendering;

namespace EelDitor.App.Editor;

/// <summary>
/// AvaloniaEdit builds lines longer than <see cref="VisualLine.LENGTH_LIMIT"/> (3000 characters) as plain text, without
/// running the element generators: no hidden Markdown markers, no table padding, no table grid. Tables written by tools
/// often have such rows (long cells). This line transformer, which runs first, builds the elements of those lines
/// itself, with the same rules as AvaloniaEdit's own construction, and puts them in with the public
/// <see cref="VisualLine.ReplaceElement(int, int, VisualLineElement[])"/>.
/// <para>New elements need their text run properties, which AvaloniaEdit sets through an internal method; when that
/// method is missing (another AvaloniaEdit version), nothing is done and the colorizer's fallback applies.</para>
/// </summary>
internal sealed class LongLineGenerators(TextView textView) : IVisualLineTransformer
{
    private static readonly MethodInfo? SetTextRunProperties =
        typeof(VisualLineElement).GetMethod("SetTextRunProperties", BindingFlags.Instance | BindingFlags.NonPublic,
            [typeof(VisualLineElementTextRunProperties)]);

    /// <summary>Long lines get their generated elements (false: AvaloniaEdit's plain text).</summary>
    public static bool Supported => SetTextRunProperties is not null;

    /// <summary>Gives a new element its text run properties (see <see cref="Supported"/>).</summary>
    public static void SetProperties(VisualLineElement element, VisualLineElementTextRunProperties properties) =>
        SetTextRunProperties!.Invoke(element, [properties]);

    public void Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements)
    {
        var visual = context.VisualLine;
        var line = visual.FirstDocumentLine;
        if (!Supported || line.Length <= VisualLine.LENGTH_LIMIT || elements.Count == 0) return;
        var generators = textView.ElementGenerators.ToArray();
        if (generators.Length == 0) return;
        var built = new List<VisualLineElement>();
        foreach (var g in generators) g.StartGeneration(context);
        try
        {
            // AvaloniaEdit's VisualLine.PerformVisualElementConstruction, for one document line; only for its drawn
            // part (LongLineCut makes the rest one mark).
            int offset = line.Offset, end = line.Offset + Math.Min(line.Length, LongLines.ShownLength), ask = 0;
            // A generator is asked again only when its last answer is behind: an answer is the first offset it wants
            // from where it was asked, so it stands until that point (as in AvaloniaEdit's own loop). Asked again at
            // every piece, a generator that looks ahead to the line's end took time by the square of the pieces.
            var interest = new int[generators.Length];
            Array.Fill(interest, int.MinValue);
            while (offset + ask <= end)
            {
                int pieceEnd = end;
                for (int i = 0; i < generators.Length; i++)
                {
                    if (interest[i] != -1 && interest[i] < offset + ask) interest[i] = generators[i].GetFirstInterestedOffset(offset + ask);
                    if (interest[i] >= offset && interest[i] < pieceEnd) pieceEnd = interest[i];
                }
                if (pieceEnd > offset)
                {
                    built.Add(new VisualLineText(visual, pieceEnd - offset));
                    offset = pieceEnd;
                }
                ask = 1;
                for (int i = 0; i < generators.Length; i++)
                {
                    if (interest[i] != offset || generators[i].ConstructElement(offset) is not { } element) continue;
                    // An element reaching past the line (a fold) would change the visual line: not supported here.
                    if (offset + element.DocumentLength > line.EndOffset) return;
                    built.Add(element);
                    if (element.DocumentLength > 0)
                    {
                        ask = 0;
                        offset += element.DocumentLength;
                        break;
                    }
                }
            }
        }
        finally
        {
            foreach (var g in generators) g.FinishGeneration();
        }
        // The part that is not drawn, as plain text for LongLineCut.
        int builtEnd = line.Offset + built.Sum(e => e.DocumentLength);
        if (builtEnd < line.EndOffset) built.Add(new VisualLineText(visual, line.EndOffset - builtEnd));
        if (built.Sum(e => e.DocumentLength) != elements.Sum(e => e.DocumentLength)) return;
        var properties = elements[0].TextRunProperties;
        foreach (var e in built) SetTextRunProperties!.Invoke(e, [new VisualLineElementTextRunProperties(properties)]);
        visual.ReplaceElement(0, elements.Count, [.. built]);
    }
}
