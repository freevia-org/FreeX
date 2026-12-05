using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>
/// Projects only effective flow axes for formats whose existing paragraph writer consumes direct
/// formatting. Other properties and the source style/default graph remain untouched.
/// </summary>
internal static class ParagraphFlowExport
{
    public static ParagraphFormatting Resolve(TextDocument document, Paragraph paragraph)
        => Apply(paragraph.Formatting, ParagraphStyleCascade.Resolve(document, paragraph));

    internal static ParagraphFormatting Apply(ParagraphFormatting source, ParagraphFormatting effective)
        => source with
        {
            PageBreakBefore = effective.PageBreakBefore,
            PageBreakBeforeIsSet = effective.PageBreakBeforeIsSet,
            KeepWithNext = effective.KeepWithNext,
            KeepWithNextIsSet = effective.KeepWithNextIsSet,
            KeepLinesTogether = effective.KeepLinesTogether,
            KeepLinesTogetherIsSet = effective.KeepLinesTogetherIsSet,
        };
}
