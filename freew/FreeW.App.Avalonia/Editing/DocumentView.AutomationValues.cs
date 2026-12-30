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
        if (node.IsLegacyFormField)
            return paragraph.Runs[node.RunIndex].ComplexField?.FormField is { } legacy
                && (legacy.Kind == LegacyFormFieldKind.Text
                    || legacy.Kind == LegacyFormFieldKind.DropDown && legacy.DropDownEntries.Count > 0)
                && LegacyFormFieldInteractionPlanner.CanFill(legacy, RestrictEditingPolicy);
        if (paragraph.Runs[node.RunIndex].Control is { Kind: ContentControlKind.DropDownList } list)
            return list.Items.Count > 0 && ContentControlInteractionPlanner.CanEditExistingContentControl(
                paragraph.Runs[node.RunIndex], RestrictEditingPolicy);
        if (paragraph.Runs[node.RunIndex].Control is { Kind: ContentControlKind.DatePicker })
            return ContentControlInteractionPlanner.CanEditExistingContentControl(
                paragraph.Runs[node.RunIndex], RestrictEditingPolicy);
        return ContentControlInteractionPlanner.CanEditContentControlText(
            paragraph.Runs[node.RunIndex], RestrictEditingPolicy);
    }

    internal bool SetAutomationControlValue(DocumentAccessibilityNode node, string value)
    {
        if (!CanSetAutomationControlValue(node) || AutomationValueParagraph(node) is not { } paragraph)
            return false;
        if (node.IsLegacyFormField)
        {
            var run = paragraph.Runs[node.RunIndex];
            var field = run.ComplexField!;
            var legacy = field.FormField!;
            if (legacy.Kind == LegacyFormFieldKind.DropDown)
            {
                if (legacy.SelectedIndex >= 0 && legacy.DropDownEntries[legacy.SelectedIndex] == value)
                    return true;
                var matches = Enumerable.Range(0, legacy.DropDownEntries.Count)
                    .Where(i => legacy.DropDownEntries[i] == value).ToArray();
                if (matches.Length != 1 || LegacyFormFieldInteractionPlanner.SelectDropDownEntry(legacy, matches[0]) is not { } picked)
                    return false;
                MutationBus.Execute(new SetLegacyFormFieldCommand(field, picked.Text, picked.Field));
                InvalidateLayoutAndVisual();
                return true;
            }
            if (legacy.MaxLength is { } max && value.Length > max)
                return false;
            var exit = LegacyFormFieldInteractionPlanner.FormatOnExit(legacy,
                value.Length == 0 ? LegacyFormField.BlankTextResult : value);
            if (!exit.IsValid)
                return false;
            MutationBus.Execute(new SetLegacyFormFieldCommand(field, exit.Text, legacy));
            InvalidateLayoutAndVisual();
            return true;
        }
        var span = ContentControlSpans(paragraph).FirstOrDefault(s => s.FirstRunIndex == node.RunIndex);
        if (span.RunCount == 0)
            return false;
        var source = paragraph.Runs[node.RunIndex];
        var oldText = string.Concat(paragraph.Runs.Skip(node.RunIndex).Take(span.RunCount).Select(r => r.Text));
        if (oldText == value)
            return true;
        Run? updated;
        if (source.Control is { Kind: ContentControlKind.DropDownList } list)
        {
            var index = -1;
            for (var i = 0; i < list.Items.Count; i++)
                if (list.Items[i].DisplayText == value)
                {
                    index = i;
                    break;
                }
            updated = ContentControlInteractionPlanner.SelectItem(source, index);
        }
        else if (source.Control is { Kind: ContentControlKind.DatePicker } dateControl)
            updated = ContentControlInteractionPlanner.CurrentDate(dateControl, value) is { } date
                ? ContentControlInteractionPlanner.SelectDate(source, date)
                : null;
        else
            updated = ContentControlInteractionPlanner.WithText(source, value);
        if (updated is null)
            return false;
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
            MutationBus.Execute(new ReplaceHeaderFooterContentControlRunSpanCommand(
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
            MutationBus.Execute(new ReplaceNestedContentControlRunSpanCommand(
                node.BlockIndex, address, node.RunIndex, span.RunCount, [updated]));
        }
        else if (node.RowIndex >= 0)
            MutationBus.Execute(new ReplaceCellContentControlRunSpanCommand(
                node.BlockIndex, node.RowIndex, node.ColumnIndex, node.ParagraphIndex,
                node.RunIndex, span.RunCount, [updated]));
        else
            MutationBus.Execute(new ReplaceContentControlRunSpanCommand(node.BlockIndex, node.RunIndex, span.RunCount, [updated]));
        InvalidateLayoutAndVisual();
        return true;
    }
}
