namespace FreeW.App.Host.Editing;

public sealed partial class DocumentView
{
    public void ReplaceNoteBlocks(int id, bool footnote, IReadOnlyList<FreeW.Core.Model.Block> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks); CommitToModel();
        ReferenceEdits.ReplaceNoteBlocks(id, footnote, blocks);
    }
}
