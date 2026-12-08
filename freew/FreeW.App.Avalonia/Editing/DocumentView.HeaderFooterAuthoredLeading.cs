using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // ResolveParagraphFmt has already applied direct/style/document-default precedence. An
    // unauthored model 1.15 placeholder must retain the established natural header band.
    private static bool HeaderFooterHasAuthoredLeading(ParagraphFormatting formatting) =>
        formatting.LineSpacingIsSet || formatting.LineRule is LineSpacingRule.Exact or LineSpacingRule.AtLeast
        || Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) > .0001;

    private bool EmitHeaderFooterAuthoredLeadingParagraph(Paragraph paragraph, double y, double width,
        HfTarget? target, HeaderFooterSlotKind slot, bool tableBold, out double reservation)
    {
        reservation = 0;
        var formatting = ResolveParagraphFmt(paragraph);
        if (!HeaderFooterHasAuthoredLeading(formatting) || !HeaderFooterUsesSharedLiteralLayout(paragraph)) return false;
        // This is the existing source-aware layout used by H/F cells: paint, caret, hit, selection
        // and PDF all read its SAME positioned lines. It also supplies the real story flow extent
        // consumed by header-body stabilization; keep pagination invents no separate header height.
        var layout = BuildHeaderFooterTableParagraphLayout(paragraph, width, false, tableBold);
        var runFormatting = paragraph.Runs.Count > 0
            ? ResolveHeaderFooterTableRunFmt(paragraph.Runs[0], paragraph, tableBold)
            : ResolveRunFmt(paragraph.MarkFormatting ?? RunFormatting.Default, paragraph, null);
        var item = new HfRenderItem
        {
            Text = paragraph.PlainText, Fmt = runFormatting, Slot = slot,
            X = _contentLeft, Y = y, AvailableWidth = width, Alignment = formatting.Alignment,
            Target = target, OwnerTarget = target, LineHeight = layout.Height, Height = layout.Height,
            Width = layout.Layout.WidthIncludingTrailingWhitespace, ModelStartOffset = 0,
        };
        _headerFooterItems.Add(item);
        _headerFooterTableParagraphs.Add(item, layout);
        reservation = layout.Height;
        return true;
    }
}
