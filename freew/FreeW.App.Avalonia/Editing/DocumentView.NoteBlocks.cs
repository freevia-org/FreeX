namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public void ReplaceNoteBlocks(int id, bool footnote, IReadOnlyList<FreeW.Core.Model.Block> blocks) =>
        ReferenceEdits.ReplaceNoteBlocks(id, footnote, blocks);
}
