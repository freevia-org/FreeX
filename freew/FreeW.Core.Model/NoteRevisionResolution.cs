namespace FreeW.Core.Model;

public sealed partial class NoteOrderedStory
{
    // Revision resolution mutates the canonical storage first; Content remains an alias projection.
    internal void RefreshRevisionAliases()
    {
        _structure.EnsureValidStructure();
        _aliases.EnsureCapacity(_structure.Paragraphs.Count);
        _aliases.Clear();
        _aliases.AddRange(_structure.Paragraphs);
        EnsureValidStructure();
    }
}
