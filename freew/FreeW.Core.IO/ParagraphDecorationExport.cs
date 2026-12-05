using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>
/// A read-only effective decoration projection for interchange writers. Resolved palette colours
/// belong to the outgoing representation, never the source paragraph/default/style graph.
/// </summary>
internal static class ParagraphDecorationExport
{
    public static ParagraphFormatting Resolve(TextDocument document, Paragraph paragraph)
    {
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        return ParagraphFlowExport.Apply(paragraph.Formatting, effective) with
        {
            Shading = effective.Shading,
            BorderDefinition = effective.BorderDefinition,
        };
    }
}
