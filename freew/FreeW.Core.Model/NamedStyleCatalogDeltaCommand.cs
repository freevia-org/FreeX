namespace FreeW.Core.Model;

/// <summary>Inserts only the missing built-in definitions planned for one exact canonical catalog.
/// Undo removes exactly those inserted instances; it never restores a wholesale catalog snapshot.</summary>
public sealed class NamedStyleCatalogDeltaCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight
{
    private readonly TextDocument _document;
    private readonly Dictionary<string, DocumentStyle> _catalog;
    private readonly KeyValuePair<string, DocumentStyle>[] _before;
    private readonly KeyValuePair<string, DocumentStyle>[] _added;
    private readonly DocumentStyle[] _addedState;
    private bool _applied;

    public NamedStyleCatalogDeltaCommand(TextDocument document, string styleId)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        _document = document; _catalog = document.Styles; _before = _catalog.ToArray();
        var planning = PlanningDocument(document);
        BuiltInStyles.EnsureSeeded(planning, styleId);
        _added = planning.Styles.Where(pair => !_catalog.ContainsKey(pair.Key))
            .Select(pair => new KeyValuePair<string, DocumentStyle>(pair.Key, CopyDefinition(pair.Value))).ToArray();
        _addedState = _added.Select(pair => CopyDefinition(pair.Value)).ToArray();
    }
    /// <summary>Pure catalog planning. Existing definition objects and mutable tab lists are not
    /// passed to a seeding factory by alias; unrelated resource payloads are only read, never edited.</summary>
    public static TextDocument PlanningDocument(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var planning = new TextDocument();
        foreach (var pair in document.Styles) planning.Styles.Add(pair.Key, CopyDefinition(pair.Value));
        return planning;
    }
    internal static DocumentStyle CopyDefinition(DocumentStyle style) => new(style)
    { Paragraph = style.Paragraph with { TabStops = style.Paragraph.TabStops.ToArray() } };
    internal static bool SameDefinitionExceptParagraph(DocumentStyle a, DocumentStyle b) => a.Id == b.Id && a.Name == b.Name
        && a.Type == b.Type && a.BasedOnStyleId == b.BasedOnStyleId && a.IsDefault == b.IsDefault
        && a.NextStyleId == b.NextStyleId && a.LinkedStyleId == b.LinkedStyleId && a.QuickFormat == b.QuickFormat
        && a.HiddenFromUi == b.HiddenFromUi && a.OutlineLevel == b.OutlineLevel && a.Run == b.Run
        && a.TableBorders == b.TableBorders && a.PreservedTableStyleXml == b.PreservedTableStyleXml
        && a.PreservedNumbering == b.PreservedNumbering;
    internal static bool SameDefinition(DocumentStyle a, DocumentStyle b) => SameDefinitionExceptParagraph(a, b)
        && (a.Paragraph with { TabStops = b.Paragraph.TabStops }) == b.Paragraph
        && a.Paragraph.TabStops.SequenceEqual(b.Paragraph.TabStops);
    public int EstimatedBytes => 256 + _before.Length * 32 + _added.Length * 512;
    public string Label => "Add Built-in Style";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyFormatting;
    public bool HasEffect(IDocumentCommandContext context) { Validate(context, _applied); return _added.Length > 0; }
    public void Apply(IDocumentCommandContext context)
    {
        Validate(context, false);
        _catalog.EnsureCapacity(_catalog.Count + _added.Length); // allocate before the first source write
        foreach (var pair in _added) _catalog.Add(pair.Key, pair.Value);
        _applied = true;
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        Validate(context, true);
        foreach (var pair in _added) _catalog.Remove(pair.Key);
        _applied = false;
    }
    private void Validate(IDocumentCommandContext context, bool applied)
    {
        if (!ReferenceEquals(context.Document, _document) || !ReferenceEquals(_document.Styles, _catalog)
            || _catalog.Count != _before.Length + (applied ? _added.Length : 0)
            || !_before.All(pair => _catalog.TryGetValue(pair.Key, out var value) && ReferenceEquals(pair.Value, value))
            || !_added.All(pair => applied
                ? _catalog.TryGetValue(pair.Key, out var value) && ReferenceEquals(pair.Value, value)
                : !_catalog.ContainsKey(pair.Key))
            || !_added.Select((pair, index) => SameDefinition(pair.Value, _addedState[index])).All(current => current))
            throw new InvalidOperationException("The named-style catalog no longer has its original source or inserted-key owners.");
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context, true);
}

/// <summary>One note-owned named-style application, including an optional canonical catalog delta.
/// Every child is an admitted typed note operation. All source/lock preflights run before catalog
/// insertion; a later source failure rolls back the delta inside this command, before binding unwind.</summary>
public sealed class NoteNamedStyleApplicationCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight
{
    private readonly IDocumentCommand[] _edits;
    private readonly NamedStyleCatalogDeltaCommand _catalog;
    private int _applied;
    private bool _catalogApplied;
    public NoteNamedStyleApplicationCommand(NoteStoryOwner owner, string requestedStyleId,
        IReadOnlyList<IDocumentCommand> edits)
    {
        ArgumentNullException.ThrowIfNull(owner); ArgumentNullException.ThrowIfNull(edits);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedStyleId);
        if (edits.Count == 0 || edits.Any(command => command is not (NoteParagraphStyleCommand or NoteParagraphRunEditCommand)
            || command is not INoteOwnedCommand note || !ReferenceEquals(note.Owner.Document, owner.Document)
            || !ReferenceEquals(note.Owner.Note, owner.Note)))
            throw new ArgumentException("A note style application requires typed edits owned by this exact note.", nameof(edits));
        Owner = owner; _edits = edits.ToArray(); _catalog = new(owner.Document, requestedStyleId);
    }
    public NoteStoryOwner Owner { get; }
    public int EstimatedBytes => 256 + _catalog.EstimatedBytes + _edits.Sum(command => command.EstimatedBytes);
    public string Label => "Apply Style";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyFormatting;
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("The style application has a foreign document.");
        Owner.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
        if (undo)
        {
            if (_catalogApplied) ((IDocumentCommandOwnershipPreflight)_catalog).ValidateRevertOwnership(context);
            foreach (var command in _edits.OfType<IDocumentCommandOwnershipPreflight>()) command.ValidateRevertOwnership(context);
        }
        else
        {
            ((IDocumentCommandOwnershipPreflight)_catalog).ValidateApplyOwnership(context);
            foreach (var command in _edits.OfType<IDocumentCommandOwnershipPreflight>()) command.ValidateApplyOwnership(context);
        }
    }
    private void ValidateAvailability(IDocumentCommandContext context)
    {
        if (Owner.Document.TrackRevisions || Owner.Document.Protection.Mode == ProtectionMode.TrackChangesOnly)
            throw Owner.Error("Tracked note style changes have no revision adapter.");
        foreach (var command in _edits.OfType<IDocumentCommandAvailabilityPreflight>()) command.ValidateApplyAvailability(context);
    }
    public bool HasEffect(IDocumentCommandContext context)
    { Validate(context, false); return _catalog.HasEffect(context) || _edits.Any(command => command.HasEffect(context)); }
    public void Apply(IDocumentCommandContext context)
    {
        Validate(context, false); ValidateAvailability(context);
        _applied = 0;
        try
        {
            if (_catalog.HasEffect(context)) { _catalog.Apply(context); _catalogApplied = true; }
            foreach (var command in _edits)
            {
                // Typed note commands support a no-op Revert before their first successful Apply.
                _applied++; command.Apply(context);
            }
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            for (var index = _applied - 1; index >= 0; index--)
                try { _edits[index].Revert(context); } catch (Exception rollback) { errors.Add(rollback); }
            try { if (_catalogApplied) _catalog.Revert(context); } catch (Exception rollback) { errors.Add(rollback); }
            _applied = 0; _catalogApplied = false;
            if (errors.Count > 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (_applied == 0 && !_catalogApplied) return;
        Validate(context, true);
        for (var index = _applied - 1; index >= 0; index--) _edits[index].Revert(context);
        if (_catalogApplied) _catalog.Revert(context);
        _applied = 0; _catalogApplied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context, true);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    { Validate(context, false); ValidateAvailability(context); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
}
