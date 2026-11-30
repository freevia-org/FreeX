using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private enum FooterFloatingFlowStatus
    {
        PositionedTextAnchor,
        MultipleFloatingRootsUnsupported,
        NestedFloatingTableUnsupported,
        FrameRootUnsupported,
        PositionGeometryUnsupported,
        MissingRegularAnchor,
    }

    // Diagnostic state belongs to the current render, never to authored source. A bounded fallback
    // keeps the entire story on its old flow; it must not report successful floating placement.
    private readonly Dictionary<(HeaderFooterSlotKind Slot, int Page), FooterFloatingFlowStatus> _footerFloatingFlowStatus = [];
    private sealed record FooterFloatingFlow(Table Table, Paragraph Anchor, double OffsetDip);

    private FooterFloatingFlow? PlanFooterFloatingFlow(IReadOnlyList<Block> roots, HeaderFooterSlotKind slot, int page)
    {
        if (!HeaderFooterDialogPlanner.IsFooterSlot(slot)) return null;
        var floats = roots.OfType<Table>().Where(table => table.FloatingPosition is not null).ToArray();
        var nested = roots.OfType<Table>().Any(HasNestedFloatingTable);
        if (floats.Length == 0 && !nested) return null;
        var key = (slot, page);
        if (nested) return Fallback(FooterFloatingFlowStatus.NestedFloatingTableUnsupported);
        if (floats.Length != 1) return Fallback(FooterFloatingFlowStatus.MultipleFloatingRootsUnsupported);
        // Frame layout itself is a separate consumer. Do not partially reflow a story whose frame
        // occupancy is still on the legacy path, or silently choose a frame as a logical anchor.
        if (roots.OfType<Paragraph>().Any(paragraph => !IsRegularFooterAnchor(paragraph)))
            return Fallback(FooterFloatingFlowStatus.FrameRootUnsupported);
        var table = floats[0];
        var position = table.FloatingPosition!;
        if (position.VerticalAnchor != TableVerticalAnchor.Text
            || position.VerticalOffsetPt is not { } offset || !double.IsFinite(offset)
            || position.VerticalAlignment is not null || position.HorizontalAnchor is not null
            || position.HorizontalOffsetPt is not null || position.HorizontalAlignment is not null
            || position.TopFromTextPt is not null || position.BottomFromTextPt is not null)
            return Fallback(FooterFloatingFlowStatus.PositionGeometryUnsupported);
        var tableIndex = roots.ToList().IndexOf(table);
        var anchor = roots.Skip(tableIndex + 1).OfType<Paragraph>().FirstOrDefault(IsRegularFooterAnchor);
        if (anchor is null) return Fallback(FooterFloatingFlowStatus.MissingRegularAnchor);
        _footerFloatingFlowStatus[key] = FooterFloatingFlowStatus.PositionedTextAnchor;
        return new FooterFloatingFlow(table, anchor, offset * PxPerPoint);

        FooterFloatingFlow? Fallback(FooterFloatingFlowStatus status)
        {
            _footerFloatingFlowStatus[key] = status;
            return null;
        }
    }

    private static bool IsRegularFooterAnchor(Paragraph paragraph) => paragraph.Frame is null
        && paragraph.LegacyTextBoxFrame is null && paragraph.FrameHorizontalAlignment is null;

    private static bool HasNestedFloatingTable(Table table) => table.Rows.SelectMany(row => row.Cells)
        .SelectMany(cell => cell.NestedTables).Any(nested => nested.FloatingPosition is not null || HasNestedFloatingTable(nested));
}
