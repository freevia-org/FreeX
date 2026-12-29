using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal TextDocument? CreateSelectionPrintDocument()
    {
        var (source, ranges) = GetSelectionRichSnapshot();
        var table = GetTableClipboardSelection();
        var selected = table is not null
            ? FreeWClipboardApplicationWorkflow.BuildTableSelectionNativeDocument(source, table)
            : FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(
                source, ranges, wholeBody: false, preserveSectionBreaks: true, preserveParagraphLayout: true);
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
        // Selection output has no document headers or footers.
        return selected;
    }
}
