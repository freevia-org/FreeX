namespace FreeW.Core.Model;

/// <summary>
/// Shared command-bus entry point for outline mutations used by both document renderers.
/// The coordinator owns validation, style mapping, no-op suppression, subtree reordering,
/// and moved-index recovery so WPF and Avalonia cannot drift in their editing semantics.
/// </summary>
public static class OutlineMutationCoordinator
{
    public static bool Promote(DocumentCommandBus commandBus, TextDocument document, int blockIndex)
    {
        if (!TryParagraph(document, blockIndex, out var paragraph)
            || ParagraphOutlineResolver.ResolveLevel(paragraph, document) is not > 0) return false;
        var level = ParagraphOutlineResolver.ResolveLevel(paragraph, document)!.Value - 1;
        return SetLevel(commandBus, document, blockIndex, level, OutlineTools.Promote(paragraph.StyleId));
    }

    public static bool Demote(DocumentCommandBus commandBus, TextDocument document, int blockIndex)
    {
        if (!TryParagraph(document, blockIndex, out var paragraph)) return false;
        var current = ParagraphOutlineResolver.ResolveLevel(paragraph, document);
        var maximum = IsCustom(document, paragraph) ? DocumentOutline.MaxOutlineLevel : OutlineTools.MaxHeadingLevel;
        return SetLevel(commandBus, document, blockIndex, current is { } level ? Math.Min(level + 1, maximum) : 1,
            OutlineTools.Demote(paragraph.StyleId));
    }

    public static bool PromoteToHeading1(DocumentCommandBus commandBus, TextDocument document, int blockIndex) =>
        SetLevel(commandBus, document, blockIndex, 1, "Heading1");

    public static bool SetHeadingLevel(DocumentCommandBus commandBus, TextDocument document, int blockIndex, int level)
    {
        if (!TryParagraph(document, blockIndex, out var paragraph)) return false;
        var bounded = level < 0 ? -1 : Math.Min(level, IsCustom(document, paragraph) ? DocumentOutline.MaxOutlineLevel : OutlineTools.MaxHeadingLevel);
        var styleId = bounded < 0 ? "Normal" : bounded == 0 ? "Title" : "Heading" + bounded;
        return SetLevel(commandBus, document, blockIndex, bounded, styleId);
    }

    public static OutlineMoveResult MoveHeading(
        DocumentCommandBus commandBus,
        TextDocument document,
        int blockIndex,
        bool moveUp,
        Action? beforeExecute = null)
    {
        ArgumentNullException.ThrowIfNull(commandBus);
        ArgumentNullException.ThrowIfNull(document);

        if (blockIndex < 0 || blockIndex >= document.Blocks.Count)
            return OutlineMoveResult.NoChange(blockIndex);

        var reordered = OutlineTools.MoveSubtree(document, blockIndex, moveUp);
        if (ReferenceEquals(reordered, document.Blocks))
            return OutlineMoveResult.NoChange(blockIndex);

        var heading = document.Blocks[blockIndex];
        for (var currentIndex = 0; currentIndex < reordered.Count; currentIndex++)
        {
            if (ReferenceEquals(reordered[currentIndex], heading))
            {
                beforeExecute?.Invoke();
                commandBus.Execute(new ReorderBlocksCommand(reordered));
                return new OutlineMoveResult(blockIndex, currentIndex, WasMoved: true);
            }
        }

        // OutlineTools preserves block instances, so this is defensive only and must not create history.
        return OutlineMoveResult.NoChange(blockIndex);
    }

    private static bool IsCustom(TextDocument document, Paragraph paragraph) =>
        paragraph.StyleId is { } id && document.Styles.ContainsKey(id)
        && !string.Equals(id, "Normal", StringComparison.Ordinal)
        && !DocumentOutline.TryGetLevel(id, out _);

    private static bool TryParagraph(TextDocument document, int index, out Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(document);
        paragraph = null!;
        if (index < 0 || index >= document.Blocks.Count || document.Blocks[index] is not Paragraph found) return false;
        paragraph = found; return true;
    }

    private static bool SetLevel(DocumentCommandBus commandBus, TextDocument document, int index, int level, string? legacyStyleId)
    {
        ArgumentNullException.ThrowIfNull(commandBus);
        if (!TryParagraph(document, index, out var paragraph)) return false;
        var expected = level < 0 ? (int?)null : level;
        if (ParagraphOutlineResolver.ResolveLevel(paragraph, document) == expected) return false;
        var custom = IsCustom(document, paragraph) && level != 0;
        var styleId = custom ? paragraph.StyleId : legacyStyleId;
        // A custom named style remains itself. A direct body/heading override must not survive as
        // stale metadata after an explicit outline action. Legacy style-only edits remain compatible.
        var outline = custom || paragraph.Formatting.OutlineLevel.HasValue
            ? level < 0 ? (int?)9 : level == 0 ? null : level - 1
            : null;
        var formatting = paragraph.Formatting with { OutlineLevel = outline };
        var probe = new Paragraph { StyleId = styleId, Formatting = formatting };
        if (ParagraphOutlineResolver.ResolveLevel(probe, document) != expected && level != 0)
            formatting = formatting with { OutlineLevel = level < 0 ? 9 : level - 1 };
        var commands = new List<IDocumentCommand>();
        if (!string.Equals(styleId, paragraph.StyleId, StringComparison.Ordinal)) commands.Add(new SetParagraphStyleCommand(index, styleId));
        if (formatting != paragraph.Formatting) commands.Add(new SetParagraphFormattingCommand(index, formatting));
        if (commands.Count == 0) return false;
        commandBus.Execute(commands.Count == 1 ? commands[0] : new CompositeDocumentCommand("Outline Level", commands));
        return true;
    }

}

public readonly record struct OutlineMoveResult(
    int OriginalBlockIndex,
    int CurrentBlockIndex,
    bool WasMoved)
{
    public static OutlineMoveResult NoChange(int blockIndex) =>
        new(blockIndex, blockIndex, WasMoved: false);
}
