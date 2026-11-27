using System.Runtime.CompilerServices;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

/// <summary>An owned edit graph; accepted slot nodes never enter a live RichTextBox.</summary>
internal sealed class HeaderFooterEditDraft
{
    private static readonly ConditionalWeakTable<TextDocument, HeaderFooterEditDraft> Drafts = new();
    private readonly IReadOnlyList<Block> _roots;
    private sealed record Origin(Block Original, WeakReference<Block> Immediate);
    private readonly ConditionalWeakTable<Block, Origin> _origins = new();
    private Block OriginalOf(Block block) => _origins.TryGetValue(block, out var origin) ? origin.Original : block;
    private readonly List<(Block Block, int Index)> _positioned = [];
    private bool _placeholder;

    private HeaderFooterEditDraft(HeaderFooter source)
    {
        Story = DocumentModelCloner.CloneHeaderFooter(source, RevisionClonePolicy.Preserve)!;
        _roots = Story.OrderedBlocks!.ToArray();
        for (var i = 0; i < _roots.Count; i++)
            if (_roots[i] is Paragraph { LegacyTextBoxFrame: not null })
                _positioned.Add((_roots[i], i));
    }

    internal HeaderFooter Story { get; private set; }
    internal bool Changed { get; set; }
    internal static HeaderFooterEditDraft? For(TextDocument model) => Drafts.TryGetValue(model, out var draft) ? draft : null;

    internal static HeaderFooterEditDraft Attach(TextDocument wrapper, HeaderFooter source)
    {
        var draft = new HeaderFooterEditDraft(source);
        Drafts.Add(wrapper, draft);
        wrapper.Blocks.Clear();
        foreach (var block in draft._roots)
            if (block is not Paragraph { LegacyTextBoxFrame: not null })
                wrapper.Blocks.Add(block);
        if (wrapper.Blocks.Count == 0)
        {
            wrapper.Blocks.Add(new Paragraph()); // Native editing chrome, never an authored root.
            draft._placeholder = true;
        }
        return draft;
    }

    internal void Remember(Block replacement, Block? source)
    {
        if (source is not null)
        {
            var original = OriginalOf(source);
            _origins.Remove(replacement);
            _origins.Add(replacement, new Origin(original, new WeakReference<Block>(source)));
        }
    }

    internal Paragraph? FindOrigin(IEnumerable<Block> blocks, Block origin)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph paragraph && _origins.TryGetValue(paragraph, out var association) && association.Immediate.TryGetTarget(out var immediate) && ReferenceEquals(immediate, origin)) return paragraph;
            if (block is Table table)
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                    if (FindOrigin(cell.Paragraphs, origin) is { } found) return found;
        }
        return null;
    }

    private IReadOnlyList<Block> Roots(TextDocument wrapper)
    {
        var visible = _placeholder && !Changed ? new List<Block>() : wrapper.Blocks.ToList();
        foreach (var (block, index) in _positioned)
        {
            // Source identity, not geometry or edited paragraph counts, anchors an excluded shape root.
            var next = visible.FindIndex(candidate =>
            {
                var origin = OriginalOf(candidate);
                for (var i = index + 1; i < _roots.Count; i++)
                    if (ReferenceEquals(_roots[i], origin)) return true;
                return false;
            });
            if (next < 0)
            {
                // With no following source root, stay after the last surviving predecessor. This
                // also puts an all-positioned story before text typed into its native placeholder.
                next = 0;
                for (var candidateIndex = 0; candidateIndex < visible.Count; candidateIndex++)
                    for (var sourceIndex = 0; sourceIndex < index; sourceIndex++)
                        if (ReferenceEquals(_roots[sourceIndex], OriginalOf(visible[candidateIndex])))
                            next = candidateIndex + 1;
            }
            visible.Insert(next, block);
        }
        return visible;
    }

    internal void PrepareRender(TextDocument wrapper) => Story = HeaderFooter.FromOrderedBlocks(Roots(wrapper));

    internal HeaderFooter Export(TextDocument wrapper)
    {
        // Readback owns its wrapper metadata; clone the entire graph once again before accepting it.
        // In particular, a still-open editor must not mutate the new accepted slot after commit.
        var story = Changed ? HeaderFooter.FromOrderedBlocks(Roots(wrapper)) : HeaderFooter.FromOrderedBlocks(_roots);
        return DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!;
    }
}

/// <summary>Identifies untouched native empty-cell chrome without erasing an authored formatting edit.</summary>
internal sealed class HeaderFooterEmptyCellPlaceholder(System.Windows.Documents.Paragraph paragraph)
{
    private readonly Dictionary<System.Windows.DependencyProperty, object> _properties = LocalProperties(paragraph);
    private static Dictionary<System.Windows.DependencyProperty, object> LocalProperties(System.Windows.DependencyObject element)
    {
        var result = new Dictionary<System.Windows.DependencyProperty, object>();
        var values = element.GetLocalValueEnumerator();
        while (values.MoveNext()) result.Add(values.Current.Property, values.Current.Value);
        return result;
    }

    internal bool IsUnchanged(System.Windows.Documents.Paragraph candidate)
    {
        if (!ReferenceEquals(paragraph, candidate)) return false;
        var current = LocalProperties(candidate);
        return current.Count == _properties.Count && _properties.All(pair =>
            current.TryGetValue(pair.Key, out var value) && Equals(pair.Value, value));
    }
}
