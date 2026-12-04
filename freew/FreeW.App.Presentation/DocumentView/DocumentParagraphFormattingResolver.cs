using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Resolves effective paragraph formatting through the complete based-on style chain and document
/// defaults. This public renderer-facing facade delegates policy to the neutral model cascade.
/// </summary>
public static class DocumentParagraphFormattingResolver
{
    public static ParagraphFormatting Resolve(TextDocument document, Paragraph paragraph) =>
        ParagraphStyleCascade.Resolve(document, paragraph);
}

public sealed record DocumentEffectiveFormatting(
    RunFormatting Run,
    ParagraphFormatting Paragraph);

/// <summary>Builds the effective formatting state at a renderer-supplied model paragraph/offset.</summary>
public static class DocumentFormattingProbePlanner
{
    public static DocumentEffectiveFormatting Resolve(
        TextDocument document,
        Paragraph paragraph,
        int offset)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);

        var run = RevisionEditPlanner.RunAtOffset(paragraph, offset);
        var rawRun = run?.Formatting ?? RunFormatting.Default;
        return new DocumentEffectiveFormatting(
            DocumentRunFormattingResolver.Resolve(document, paragraph, rawRun, run?.StyleId),
            DocumentParagraphFormattingResolver.Resolve(document, paragraph));
    }
}
