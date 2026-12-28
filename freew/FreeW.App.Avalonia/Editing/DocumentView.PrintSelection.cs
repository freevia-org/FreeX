using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal TextDocument? CreateSelectionPrintDocument()
    {
        var (source, ranges) = GetSelectionRichSnapshot();
        var table = GetTableClipboardSelection();
        var selected = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(source, ranges);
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

        SetPageSettingsCommand.CopyTo(CurrentSectionPageSettings(), selected.Page);
        selected.DefaultParagraph = source.DefaultParagraph;
        selected.UseWordApplicationDefaultLineSpacing = source.UseWordApplicationDefaultLineSpacing;
        selected.UseWordApplicationDefaultRunFormatting = source.UseWordApplicationDefaultRunFormatting;
        // Selection output has no document headers or footers.
        return selected;
    }
}
