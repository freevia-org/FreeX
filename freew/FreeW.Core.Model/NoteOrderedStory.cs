namespace FreeW.Core.Model;

/// <summary>An invalid ordered note graph or detached compatibility projection.</summary>
public sealed class NoteStoryIntegrityException(string message, object owner, Exception? inner = null)
    : InvalidOperationException(message, inner)
{
    public object Owner { get; } = owner;
}

/// <summary>
/// Canonical paragraph/table roots of a footnote or endnote. Content aliases the same paragraph
/// objects; structural mutation must be published through a typed story operation, not a flat list.
/// Editing/binding/layout adapters are migrated separately from this model/IO foundation.
/// </summary>
public sealed partial class NoteOrderedStory
{
    // Reuse the proven ordered graph mechanics only. This private storage is never assigned to
    // a header/footer slot and never participates in header links, source XML, or page policy.
    private readonly HeaderFooter _structure;
    private readonly List<Paragraph> _aliases;
    private readonly object _owner;

    internal NoteOrderedStory(object owner, IEnumerable<Block> roots, List<Paragraph> aliases)
    {
        ArgumentNullException.ThrowIfNull(roots);
        _owner = owner; _aliases = aliases;
        try { _structure = HeaderFooter.FromOrderedBlocks(roots); }
        catch (HeaderFooterIntegrityException error) { throw new NoteStoryIntegrityException(error.Message, owner, error); }
        aliases.EnsureCapacity(_structure.Paragraphs.Count);
        aliases.Clear(); aliases.AddRange(_structure.Paragraphs);
    }

    public IReadOnlyList<Block> OrderedBlocks
    {
        get { EnsureValidStructure(); return _structure.OrderedBlocks!; }
    }

    internal IEnumerable<Paragraph> EnumerateParagraphs(bool includeNestedTables)
    {
        EnsureValidStructure();
        return Walk(_structure.OrderedBlocks!);

        IEnumerable<Paragraph> Walk(IEnumerable<Block> blocks)
        {
            foreach (var block in blocks)
            {
                if (block is Paragraph paragraph) { yield return paragraph; continue; }
                foreach (var cell in ((Table)block).Rows.SelectMany(row => row.Cells))
                {
                    var nested = 0;
                    for (var index = 0; index < cell.Paragraphs.Count; index++)
                    {
                        while (nested < cell.NestedTables.Count
                            && (nested < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[nested] : 0) == index)
                        {
                            var table = cell.NestedTables[nested++];
                            if (includeNestedTables)
                                foreach (var child in Walk(new Block[] { table })) yield return child;
                        }
                        yield return cell.Paragraphs[index];
                    }
                }
            }
        }
    }

    public void EnsureValidStructure()
    {
        try { _structure.EnsureValidStructure(); }
        catch (HeaderFooterIntegrityException error) { throw new NoteStoryIntegrityException(error.Message, _owner, error); }
        if (_aliases.Count != _structure.Paragraphs.Count
            || !_aliases.Zip(_structure.Paragraphs).All(pair => ReferenceEquals(pair.First, pair.Second)))
            throw new NoteStoryIntegrityException("The note paragraph aliases no longer match their canonical ordered owners.", _owner);
    }
}

public sealed partial class Footnote
{
    public NoteOrderedStory? OrderedStory { get; private set; }
    internal void PublishOrderedStory(NoteOrderedStory? story) => OrderedStory = story;
    public bool HasOrderedBlocks => OrderedStory is not null;
    public IReadOnlyList<Block>? OrderedBlocks => OrderedStory?.OrderedBlocks;
    public void EnsureValidStructure() => OrderedStory?.EnsureValidStructure();

    /// <summary>Adopts the supplied nodes after validation; callers clone first when copying a note.</summary>
    public static Footnote FromOrderedBlocks(int id, IEnumerable<Block> roots)
    {
        var note = new Footnote(id);
        note.OrderedStory = new NoteOrderedStory(note, roots, note._content);
        return note;
    }
}

public sealed partial class Endnote
{
    public NoteOrderedStory? OrderedStory { get; private set; }
    internal void PublishOrderedStory(NoteOrderedStory? story) => OrderedStory = story;
    public bool HasOrderedBlocks => OrderedStory is not null;
    public IReadOnlyList<Block>? OrderedBlocks => OrderedStory?.OrderedBlocks;
    public void EnsureValidStructure() => OrderedStory?.EnsureValidStructure();

    /// <summary>Adopts the supplied nodes after validation; callers clone first when copying a note.</summary>
    public static Endnote FromOrderedBlocks(int id, IEnumerable<Block> roots)
    {
        var note = new Endnote(id);
        note.OrderedStory = new NoteOrderedStory(note, roots, note._content);
        return note;
    }
}
