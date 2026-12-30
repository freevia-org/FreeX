using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal TextDocument? CreateSelectionPrintDocument()
    {
        var (source, ranges) = GetSelectionRichSnapshot();
        var labels = BuildSelectionPrintListLabels(source);
        void PreserveLabel(Paragraph original, Paragraph copy)
        {
            if (!labels.TryGetValue(original, out var label)) return;
            // This is a print-only snapshot. A literal marker preserves the complete outline
            // label even when its ancestor paragraphs were not selected.
            copy.Formatting = copy.Formatting with
            {
                ListKind = ListKind.Number,
                ListLevel = label.Level,
                ListMarkerText = label.Text,
                ListStartOverride = null
            };
            copy.PreservedNumbering = null;
        }
        var table = GetTableClipboardSelection(PreserveLabel);
        var selected = table is not null
            ? FreeWClipboardApplicationWorkflow.BuildTableSelectionNativeDocument(source, table)
            : FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(
                source, ranges, wholeBody: false, preserveSectionBreaks: true, preserveParagraphLayout: true,
                paragraphCloned: PreserveLabel);
        if (selected is null)
            return null;

        // Selection snapshots must use the source's layout compatibility rules as well as its page size.
        DocumentModelCloner.CopyShellBase(source, selected);
        selected.Preserved.OriginalNumbering = source.Preserved.OriginalNumbering is { } numbering
            ? new System.Xml.Linq.XElement(numbering) : null;

        // The last selected block owns the final output section, regardless of selection direction.
        var last = ranges.Count == 0 ? null : ranges[^1].Paragraph;
        var blockIndex = last is null ? -1 : source.Blocks.FindIndex(block => block switch
        {
            Paragraph paragraph => ReferenceEquals(paragraph, last),
            Table tableBlock => TableContentProjection.Paragraphs(tableBlock).Any(p => ReferenceEquals(p, last)),
            _ => false
        });
        var sectionIndex = blockIndex < 0 ? CurrentPageSettingsSectionIndex()
            : PageSettingsSectionResolver.ResolveSectionIndex(source, blockIndex);
        SetPageSettingsCommand.CopyTo(PageSettingsSectionResolver.Resolve(source, sectionIndex), selected.Page);
        selected.UseWordApplicationDefaultLineSpacing = source.UseWordApplicationDefaultLineSpacing;
        selected.UseWordApplicationDefaultRunFormatting = source.UseWordApplicationDefaultRunFormatting;
        selected.IsWordPackageImport = source.IsWordPackageImport;
        // Selection output has no document headers or footers.
        return selected;
    }

    private static IReadOnlyDictionary<Paragraph, PreservedNumberingMarkerPlan> BuildSelectionPrintListLabels(TextDocument source)
    {
        var labels = new Dictionary<Paragraph, PreservedNumberingMarkerPlan>();
        var imported = PreservedNumberingMarkerPlanner.BuildByParagraph(source);
        var native = new DocumentListMarkerSequencePlanner(source.MultiLevelList.NumberFormats, source.MultiLevelList.LevelTexts);
        foreach (var paragraph in TextDocumentStoryTraversal.EnumerateBlockParagraphs(source.Blocks,
                     TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs))
        {
            if (paragraph.Formatting.ListKind is ListKind.Number or ListKind.MultiLevel)
            {
                var marker = native.Advance(paragraph);
                if (marker.MarkerText is { Length: > 0 } text)
                    labels[paragraph] = new PreservedNumberingMarkerPlan(text, marker.Level);
            }
            else if (paragraph.Formatting.ListKind == ListKind.Bullet)
                native.Advance(paragraph);
            else if (imported.TryGetValue(paragraph, out var marker))
                labels[paragraph] = marker;
        }
        return labels;
    }
}
