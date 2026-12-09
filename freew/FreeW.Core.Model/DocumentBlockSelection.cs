namespace FreeW.Core.Model;

public enum DocumentBlockSide { Before, After }

/// <summary>A physical block edge, independent of a paragraph's or table's text length.</summary>
public readonly record struct DocumentBlockBoundary(Block Block, DocumentBlockSide Side);

/// <summary>Ephemeral whole-BODY-block selection authority. No text offset implies a block side.</summary>
public sealed class DocumentBlockSelection
{
    private readonly DocumentOwnershipView _source;
    private DocumentBlockSelection(TextDocument document, Block[] blocks)
    {
        Document = document; Blocks = Array.AsReadOnly(blocks);
        Start = new(blocks[0], DocumentBlockSide.Before); End = new(blocks[^1], DocumentBlockSide.After);
        _source = QuickPartBodyInsertTarget.Capture(document);
    }
    public TextDocument Document { get; }
    public IReadOnlyList<Block> Blocks { get; }
    public DocumentBlockBoundary Start { get; }
    public DocumentBlockBoundary End { get; }
    public bool IsCurrent
    {
        get { try { _source.ValidateCurrent(); return true; } catch (InvalidOperationException) { return false; } }
    }
    public static bool TryCapture(TextDocument document, Block first, Block last, out DocumentBlockSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(first); ArgumentNullException.ThrowIfNull(last);
        selection = null;
        var from = document.Blocks.FindIndex(block => ReferenceEquals(block, first));
        var to = document.Blocks.FindIndex(block => ReferenceEquals(block, last));
        if (from < 0 || to < from || document.Blocks.Count(block => ReferenceEquals(block, first)) != 1
            || document.Blocks.Count(block => ReferenceEquals(block, last)) != 1) return false;
        var blocks = document.Blocks.Skip(from).Take(to - from + 1).ToArray();
        if (blocks.Distinct(ReferenceEqualityComparer.Instance).Count() != blocks.Length) return false;
        try { selection = new(document, blocks); return true; } catch (InvalidOperationException) { return false; }
    }
}
