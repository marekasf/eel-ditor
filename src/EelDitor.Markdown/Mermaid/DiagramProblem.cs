namespace EelDitor.Markdown.Mermaid;

public enum DiagramProblemKind
{
    /// <summary>A diagram type other than the ones drawn (Argument: the type).</summary>
    UnsupportedType,
    /// <summary>The fence holds no diagram.</summary>
    Empty,
    /// <summary>A line that is neither a setting nor a task (Argument: the line).</summary>
    UnknownStatement,
    /// <summary>A setting with a value that cannot be used (Argument: the value).</summary>
    BadValue,
    /// <summary>A date that does not match the dateFormat (Argument: the text).</summary>
    BadDate,
    /// <summary>An end that is neither a date nor a duration (Argument: the text).</summary>
    BadDuration,
    /// <summary>"after"/"until" naming no task (Argument: the id).</summary>
    UnknownTask,
    /// <summary>The first task has no start (Argument: the task).</summary>
    NoStart,
    /// <summary>A task without dates (Argument: what follows the colon).</summary>
    NoDates,
    /// <summary>More than tags, id, start and end (Argument: what follows the colon).</summary>
    TooManyValues,
    /// <summary>The end comes before the start (Argument: the task).</summary>
    EndBeforeStart,
    /// <summary>Tasks that wait for each other (Argument: the task).</summary>
    Circular,
    /// <summary>More tasks than are drawn (Argument: the limit).</summary>
    TooManyTasks,
    /// <summary>A name used before (or without) being defined (Argument: the name).</summary>
    UnknownName,
    /// <summary>More elements than are drawn (Argument: the limit).</summary>
    TooLarge,
    /// <summary>A diagram that could not be drawn (Argument: the type).</summary>
    NotDrawn,
}

/// <summary>Something in a diagram that could not be drawn: its document line (1-based), what, and the text concerned.</summary>
public sealed record DiagramProblem(int Line, DiagramProblemKind Kind, string Argument)
{
    /// <summary>The problem in English, for the export without a translation.</summary>
    public string English => Kind switch
    {
        DiagramProblemKind.UnsupportedType => $"Eel-ditor does not draw Mermaid diagrams of type \"{Argument}\".",
        DiagramProblemKind.Empty => "The diagram is empty.",
        DiagramProblemKind.UnknownStatement => $"Line {Line}: not understood: {Argument}",
        DiagramProblemKind.BadValue => $"Line {Line}: the value \"{Argument}\" cannot be used here.",
        DiagramProblemKind.BadDate => $"Line {Line}: \"{Argument}\" is not a date in the dateFormat.",
        DiagramProblemKind.BadDuration => $"Line {Line}: \"{Argument}\" is neither a date nor a duration (such as 3d, 12h, 1w).",
        DiagramProblemKind.UnknownTask => $"Line {Line}: there is no task with the id \"{Argument}\".",
        DiagramProblemKind.NoStart => $"Line {Line}: the first task needs a start date: {Argument}",
        DiagramProblemKind.NoDates => $"Line {Line}: the task has no dates.",
        DiagramProblemKind.TooManyValues => $"Line {Line}: too many values: {Argument}",
        DiagramProblemKind.EndBeforeStart => $"Line {Line}: the task ends before it starts: {Argument}",
        DiagramProblemKind.Circular => $"Line {Line}: the task waits for a task that waits for it: {Argument}",
        DiagramProblemKind.TooManyTasks => $"Line {Line}: only the first {Argument} tasks are drawn.",
        DiagramProblemKind.UnknownName => $"Line {Line}: \"{Argument}\" is not defined.",
        DiagramProblemKind.TooLarge => $"Line {Line}: only the first {Argument} elements are drawn.",
        DiagramProblemKind.NotDrawn => $"Line {Line}: the {Argument} diagram could not be drawn.",
        _ => $"Line {Line}: {Argument}",
    };
}
