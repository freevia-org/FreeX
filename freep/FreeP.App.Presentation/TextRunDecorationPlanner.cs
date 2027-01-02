namespace FreeP.App.Compositor;

public enum TextRunDecorationKind
{
    Underline,
    Strike
}

public readonly record struct TextRunDecoration(TextRunDecorationKind Kind, double? OffsetEm);

public static class TextRunDecorationPlanner
{
    public static IReadOnlyList<TextRunDecoration> Plan(ResolvedRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var decorations = new List<TextRunDecoration>();
        if (run.Underline)
            decorations.Add(new(TextRunDecorationKind.Underline, null));
        if (run.Strikethrough)
        {
            decorations.Add(new(TextRunDecorationKind.Strike, null));
            if (run.DoubleStrikethrough)
                decorations.Add(new(TextRunDecorationKind.Strike, 0.12));
        }
        return decorations;
    }
}
