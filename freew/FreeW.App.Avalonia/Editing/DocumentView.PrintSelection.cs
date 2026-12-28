using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal TextDocument? CreateSelectionPrintDocument()
    {
        var (source, ranges) = GetSelectionRichSnapshot();
        var table = GetTableClipboardSelection();
        var selected = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(
            source, ranges, wholeBody: false, preserveSectionBreaks: true);
        if (selected is null && table is null)
            return null;

        selected ??= new TextDocument();
        if (table is not null)
        {
            selected.Blocks.Clear();
            selected.Blocks.Add(table);
            foreach (var (id, style) in source.Styles)
                selected.Styles[id] = style;
            selected.DefaultRun = source.DefaultRun;
            selected.Theme = source.Theme;
            selected.ThemeScriptFonts = source.ThemeScriptFonts;
        }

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
        selected.DefaultParagraph = source.DefaultParagraph;
        selected.UseWordApplicationDefaultLineSpacing = source.UseWordApplicationDefaultLineSpacing;
        selected.UseWordApplicationDefaultRunFormatting = source.UseWordApplicationDefaultRunFormatting;
        // Selection output has no document headers or footers.
        return selected;
    }
}
