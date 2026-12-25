using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private Paragraph? AutomationValueParagraph(DocumentAccessibilityNode node) =>
        node.StoryKind == DocumentAccessibilityStoryKind.Body && node.TablePath is { Count: > 0 }
            ? AutomationNestedParagraph(node)
            : AutomationNodeParagraph(node);

    internal bool CanSetAutomationControlValue(DocumentAccessibilityNode node)
    {
        if (node.Kind != DocumentAccessibilityNodeKind.ContentControl
            || AutomationValueParagraph(node) is not { } paragraph
            || node.RunIndex < 0 || node.RunIndex >= paragraph.Runs.Count
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl))
            return false;
        return ContentControlInteractionPlanner.CanEditContentControlText(
            paragraph.Runs[node.RunIndex], RestrictEditingPolicy);
    }

    internal bool SetAutomationControlValue(DocumentAccessibilityNode node, string value)
    {
        if (!CanSetAutomationControlValue(node) || AutomationValueParagraph(node) is not { } paragraph)
            return false;
        var span = ContentControlSpans(paragraph).FirstOrDefault(s => s.FirstRunIndex == node.RunIndex);
        if (span.RunCount == 0)
            return false;
        var source = paragraph.Runs[node.RunIndex];
        var oldText = string.Concat(paragraph.Runs.Skip(node.RunIndex).Take(span.RunCount).Select(r => r.Text));
        if (oldText == value)
            return true;
        var updated = ContentControlInteractionPlanner.WithText(source, value)!;
        if (updated.Control?.WordMetadata is { ShowingPlaceholder: true } metadata)
            updated.Control = updated.Control with { WordMetadata = metadata with { ShowingPlaceholder = false } };

        if (node.StoryKind != DocumentAccessibilityStoryKind.Body)
        {
            if (AutomationHeaderFooterContext(node) is not { } story)
                return false;
            var flatIndex = story.Story.Paragraphs.IndexOf(paragraph);
            if (flatIndex < 0)
                return false;
            var target = MakeHfTarget(story.Store, story.Slot, flatIndex);
            _bus.Execute(new ReplaceHeaderFooterContentControlRunSpanCommand(
                target.SectionIndex, target.UseFinalSectionStore,
                HeaderFooterDialogPlanner.CommandSlotIndexFor(target.Slot), target.ParaIdx,
                node.RunIndex, span.RunCount, [updated]));
        }
        else if (node.TablePath is { Count: > 0 } path)
        {
            if (_doc.Blocks[node.BlockIndex] is not Table table)
                return false;
            foreach (var step in path)
                table = table.Rows[step.RowIndex].Cells[step.CellIndex].NestedTables[step.TableIndex];
            if (TableGridProjection.At(table, node.RowIndex, node.ColumnIndex) is not { } cell)
                return false;
            var address = new TableParagraphAddress(node.RowIndex, cell.CellIndex, node.ParagraphIndex);
            for (var i = path.Count - 1; i >= 0; i--)
                address = new TableParagraphAddress(path[i].RowIndex, path[i].CellIndex, -1, path[i].TableIndex, address);
            _bus.Execute(new ReplaceNestedContentControlRunSpanCommand(
                node.BlockIndex, address, node.RunIndex, span.RunCount, [updated]));
        }
        else if (node.RowIndex >= 0)
            _bus.Execute(new ReplaceCellContentControlRunSpanCommand(
                node.BlockIndex, node.RowIndex, node.ColumnIndex, node.ParagraphIndex,
                node.RunIndex, span.RunCount, [updated]));
        else
            _bus.Execute(new ReplaceContentControlRunSpanCommand(node.BlockIndex, node.RunIndex, span.RunCount, [updated]));
        InvalidateLayoutAndVisual();
        return true;
    }
}
