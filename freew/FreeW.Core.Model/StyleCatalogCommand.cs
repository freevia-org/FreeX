namespace FreeW.Core.Model;

/// <summary>Retains the exact catalog instances on one legitimate history boundary together with
/// frozen policy for validating them. A clone with equal values is not an ownership certificate.</summary>
internal sealed class RetainedStyleCatalogSnapshot
{
    private readonly TextDocument _document;
    private readonly Dictionary<string, DocumentStyle> _catalog;
    private readonly KeyValuePair<string, DocumentStyle>[] _entries;
    private readonly DocumentStyle[] _policy;
    public RetainedStyleCatalogSnapshot(TextDocument document) : this(document, document.Styles.ToArray()) { }
    internal RetainedStyleCatalogSnapshot(TextDocument document, IEnumerable<KeyValuePair<string, DocumentStyle>> entries)
    {
        _document = document; _catalog = document.Styles; _entries = entries.ToArray();
        _policy = _entries.Select(pair => NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value)).ToArray();
    }
    public int EstimatedBytes => 128 + _entries.Length * 384;
    private void ValidateOwner(TextDocument document)
    {
        if (!ReferenceEquals(document, _document) || !ReferenceEquals(document.Styles, _catalog)
            || !_entries.Select((pair, index) => SameImmutableMetadata(pair.Value, _policy[index])).All(current => current))
            throw new InvalidOperationException("The retained style catalog metadata or document owner changed outside history.");
    }
    private static bool SameImmutableMetadata(DocumentStyle a, DocumentStyle b) => a.Id == b.Id && a.Name == b.Name
        && a.Type == b.Type && a.BasedOnStyleId == b.BasedOnStyleId && a.IsDefault == b.IsDefault
        && a.NextStyleId == b.NextStyleId && a.LinkedStyleId == b.LinkedStyleId && a.QuickFormat == b.QuickFormat
        && a.HiddenFromUi == b.HiddenFromUi && a.OutlineLevel == b.OutlineLevel && a.TableBorders == b.TableBorders
        && a.PreservedTableStyleXml == b.PreservedTableStyleXml;
    public void ValidateCurrent(TextDocument document)
    {
        ValidateOwner(document);
        if (_catalog.Count != _entries.Length || !_entries.Select((pair, index) =>
            _catalog.TryGetValue(pair.Key, out var current) && ReferenceEquals(current, pair.Value)
            && NamedStyleCatalogDeltaCommand.SameDefinition(current, _policy[index])).All(current => current))
            throw new InvalidOperationException("The style catalog no longer has the definitions owned by this history boundary.");
    }
    public void Restore(TextDocument document, RetainedStyleCatalogSnapshot? expectedCurrent = null, bool initialFailure = false)
    {
        ValidateOwner(document); expectedCurrent?.ValidateCurrent(document);
        // A definition shared by both legitimate boundaries may have had its writable formatting
        // fields edited in place. Detached retained definitions must still match their own frozen
        // state. This is not permission to adopt equal-data replacement instances from the catalog.
        for (var index = 0; index < _entries.Length; index++)
            if (!initialFailure && expectedCurrent is not null
                && !expectedCurrent._entries.Any(pair => ReferenceEquals(pair.Value, _entries[index].Value))
                && !NamedStyleCatalogDeltaCommand.SameDefinition(_entries[index].Value, _policy[index]))
                throw new InvalidOperationException("A detached retained style definition changed outside history.");
        var paragraphPolicies = _policy.Select(style => style.Paragraph with { TabStops = style.Paragraph.TabStops.ToArray() }).ToArray();
        _catalog.EnsureCapacity(_entries.Length); // finish allocations before writing any retained policy
        _catalog.Clear();
        for (var index = 0; index < _entries.Length; index++)
        {
            var pair = _entries[index]; pair.Value.Run = _policy[index].Run;
            pair.Value.Paragraph = paragraphPolicies[index]; pair.Value.PreservedNumbering = _policy[index].PreservedNumbering;
            _catalog.Add(pair.Key, pair.Value);
        }
    }
}

/// <summary>
/// Reversible catalog mutation used by New/Manage Styles. The initial operation executes once;
/// Undo and Redo restore their original definition instances and complete metadata. Re-running a
/// creator on Redo would give equal-data replacements somebody else's earlier history authority.
/// </summary>
public sealed class StyleCatalogCommand(string label, Action<TextDocument> apply) : IDocumentCommand,
    IDocumentCommandOwnershipPreflight
{
    public string Label => label;
    private Action<TextDocument>? _apply = apply;
    private RetainedStyleCatalogSnapshot? _before;
    private RetainedStyleCatalogSnapshot? _after;
    private bool _applied;
    public int EstimatedBytes => 256 + (_before?.EstimatedBytes ?? 0) + (_after?.EstimatedBytes ?? 0);

    public void Apply(IDocumentCommandContext context)
    {
        var document = context.Document;
        if (_after is not null)
        {
            _before!.ValidateCurrent(document); _after.Restore(document, _before); _applied = true; return;
        }
        if (_before is null) _before = new(document); else _before.ValidateCurrent(document);
        try
        {
            _apply!(document);
            _after = new(document); _applied = true;
            _apply = null; // finished catalog history does not retain an acquisition/caller callback
        }
        catch (Exception failure)
        {
            try { _before.Restore(document, initialFailure: true); }
            catch (Exception rollback) { throw new AggregateException(failure, rollback); }
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        _after!.ValidateCurrent(context.Document); _before!.Restore(context.Document, _after); _applied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) =>
        _before?.ValidateCurrent(context.Document);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { if (_applied) _after!.ValidateCurrent(context.Document); }
}

/// <summary>
/// Word's Delete Style restores the same catalog definitions and per-position source style links on
/// Undo. The position-based reference contract still allows paragraph objects recreated by a later
/// edit that has since been undone; no new native renderer or current-selection callback is involved.
/// </summary>
public sealed class DeleteStyleCommand(string styleId) : IDocumentCommand, IDocumentCommandOwnershipPreflight
{
    private RetainedStyleCatalogSnapshot? _before;
    private RetainedStyleCatalogSnapshot? _after;
    private List<(string? ParagraphStyleId, string?[] RunStyleIds)>? _beforeReferences;
    private List<(string? ParagraphStyleId, string?[] RunStyleIds)>? _afterReferences;
    private bool _applied;
    public string Label => "Delete Style";
    public int EstimatedBytes => 256 + (_before?.EstimatedBytes ?? 0) + (_after?.EstimatedBytes ?? 0);
    public bool HasEffect(IDocumentCommandContext context) => styleId is not null
        && !StyleManager.IsBuiltIn(styleId) && context.Document.Styles.ContainsKey(styleId);

    public void Apply(IDocumentCommandContext context)
    {
        var document = context.Document;
        if (_after is not null)
        {
            _before!.ValidateCurrent(document); _after.Restore(document, _before);
            RestoreReferences(document, _afterReferences!); _applied = true; return;
        }
        if (!HasEffect(context)) return;
        _before = new(document); _beforeReferences = CaptureReferences(document);
        try
        {
            StyleManager.DeleteStyleAndReassign(document, styleId);
            _after = new(document); _afterReferences = CaptureReferences(document); _applied = true;
        }
        catch (Exception failure)
        {
            try { _before.Restore(document, initialFailure: true); RestoreReferences(document, _beforeReferences); }
            catch (Exception rollback) { throw new AggregateException(failure, rollback); }
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        _after!.ValidateCurrent(context.Document); _before!.Restore(context.Document, _after);
        RestoreReferences(context.Document, _beforeReferences!); _applied = false;
    }
    private static List<(string? ParagraphStyleId, string?[] RunStyleIds)> CaptureReferences(TextDocument document) =>
        StyleManager.EnumerateStyledParagraphs(document)
            .Select(paragraph => (paragraph.StyleId, paragraph.Runs.Select(run => run.StyleId).ToArray())).ToList();
    private static void RestoreReferences(TextDocument document, IReadOnlyList<(string? ParagraphStyleId, string?[] RunStyleIds)> references)
    {
        var index = 0;
        foreach (var paragraph in StyleManager.EnumerateStyledParagraphs(document))
        {
            if (index >= references.Count) break;
            var (paragraphStyleId, runStyleIds) = references[index++]; paragraph.StyleId = paragraphStyleId;
            for (var run = 0; run < paragraph.Runs.Count && run < runStyleIds.Length; run++) paragraph.Runs[run].StyleId = runStyleIds[run];
        }
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) =>
        _before?.ValidateCurrent(context.Document);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { if (_applied) _after!.ValidateCurrent(context.Document); }
}
