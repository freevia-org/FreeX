namespace FreeW.Core.Model;

/// <summary>Original catalog ownership for one presented dialog. Equal-data replacements do not
/// inherit its authority. Complete policy includes all ancestry, linked and following-style options.</summary>
public sealed class StyleCatalogIntent
{
    internal RetainedStyleCatalogSnapshot Snapshot { get; }
    public TextDocument Document { get; }
    public StyleCatalogIntent(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document); Document = document; Snapshot = new(document);
    }
    public bool IsCurrent
    {
        get { try { Snapshot.ValidateCurrent(Document); return true; } catch (InvalidOperationException) { return false; } }
    }
    internal void Validate(TextDocument document) => Snapshot.ValidateCurrent(document);
    public PreparedStyleCatalogCommand PrepareCreate(string name, string? basedOn, RunFormatting run,
        ParagraphFormatting paragraph, string? next)
    {
        Validate(Document); var planning = NamedStyleCatalogDeltaCommand.PlanningDocument(Document);
        var created = StyleManager.CreateStyle(planning, name, basedOn, run,
            paragraph with { TabStops = paragraph.TabStops.ToArray() }, next);
        return new(this, planning, created.Id, create: true);
    }
    public PreparedStyleCatalogCommand? PrepareModify(string id, RunFormatting run, ParagraphFormatting paragraph,
        string? basedOn, string? next)
    {
        Validate(Document); if (!Document.Styles.ContainsKey(id)) return null;
        var planning = NamedStyleCatalogDeltaCommand.PlanningDocument(Document);
        var modified = StyleManager.ModifyStyle(planning, id, run: run,
            para: paragraph with { TabStops = paragraph.TabStops.ToArray() }, basedOnId: basedOn,
            clearBasedOn: basedOn is null, nextStyleId: next, clearNext: next is null);
        return modified is null ? null : new(this, planning, id, create: false);
    }
    public PreparedStyleCatalogCommand? PrepareDelete(string id)
    {
        Validate(Document);
        return !Document.Styles.ContainsKey(id) || StyleManager.IsBuiltIn(id) ? null : new(this, id);
    }
}

/// <summary>Prepared catalog data only. Source admission precedes every write and the own-after
/// receipt is captured inside Apply, before publication. No caller/renderer callback is retained.</summary>
public sealed class PreparedStyleCatalogCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight
{
    private readonly StyleCatalogIntent _before;
    private readonly RetainedStyleCatalogSnapshot? _planned;
    private readonly DeleteStyleCommand? _delete;
    private readonly bool _hasEffect;
    private bool _applied;
    internal PreparedStyleCatalogCommand(StyleCatalogIntent before, TextDocument planning, string id, bool create)
    {
        _before = before; StyleId = id; Label = create ? "New Style" : "Modify Style";
        var entries = planning.Styles.Select(pair => before.Document.Styles.TryGetValue(pair.Key, out var original)
            && NamedStyleCatalogDeltaCommand.SameDefinition(original, pair.Value)
            ? new KeyValuePair<string, DocumentStyle>(pair.Key, original) : pair).ToArray();
        _hasEffect = entries.Length != before.Document.Styles.Count || entries.Any(pair =>
            !before.Document.Styles.TryGetValue(pair.Key, out var original) || !ReferenceEquals(pair.Value, original));
        _planned = new(before.Document, entries); Definition = entries.Single(pair => pair.Key == id).Value;
    }
    internal PreparedStyleCatalogCommand(StyleCatalogIntent before, string id)
    { _before = before; StyleId = id; Label = "Delete Style"; _delete = new(id); _hasEffect = true; }
    public string Label { get; }
    public string StyleId { get; }
    public DocumentStyle? Definition { get; }
    public StyleCatalogIntent? AcceptedCatalog { get; private set; }
    public int EstimatedBytes => 256 + _before.Snapshot.EstimatedBytes + (_planned?.EstimatedBytes ?? 0) + (_delete?.EstimatedBytes ?? 0);
    public bool HasEffect(IDocumentCommandContext context)
    { _before.Validate(context.Document); return _hasEffect; }
    public void Apply(IDocumentCommandContext context)
    {
        _before.Validate(context.Document);
        if (_delete is not null) _delete.Apply(context);
        else if (_hasEffect) _planned!.Restore(context.Document, _before.Snapshot);
        _applied = _hasEffect;
        AcceptedCatalog = new(context.Document); // before any bound bus Changed observer
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        AcceptedCatalog!.Validate(context.Document);
        if (_delete is not null) _delete.Revert(context);
        else _before.Snapshot.Restore(context.Document, AcceptedCatalog.Snapshot);
        _applied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => _before.Validate(context.Document);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { if (_applied) AcceptedCatalog!.Validate(context.Document); }
}

/// <summary>A concrete catalog operation admitted through the original note lease. A live note's
/// style definitions are document-global; its derived projection catalog is never adopted in reverse.</summary>
public sealed class NotePreparedStyleCatalogCommand : IDocumentCommand, INoteOwnedCommand, IDocumentCommandOwnershipPreflight
{
    public NotePreparedStyleCatalogCommand(NoteStoryOwner owner, PreparedStyleCatalogCommand change)
    { ArgumentNullException.ThrowIfNull(owner); ArgumentNullException.ThrowIfNull(change); Owner = owner; Change = change; }
    public NoteStoryOwner Owner { get; }
    public PreparedStyleCatalogCommand Change { get; }
    public string Label => Change.Label;
    public int EstimatedBytes => 128 + Change.EstimatedBytes;
    private void Validate(IDocumentCommandContext context)
    {
        if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("The style catalog has a foreign note document.");
        Owner.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
    }
    public bool HasEffect(IDocumentCommandContext context) { Validate(context); return Change.HasEffect(context); }
    public void Apply(IDocumentCommandContext context) { Validate(context); Change.Apply(context); }
    public void Revert(IDocumentCommandContext context) { Validate(context); Change.Revert(context); }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    { Validate(context); ((IDocumentCommandOwnershipPreflight)Change).ValidateApplyOwnership(context); }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { Validate(context); ((IDocumentCommandOwnershipPreflight)Change).ValidateRevertOwnership(context); }
}

/// <summary>One prepared New Style catalog insertion and captured paragraph applications. Both
/// supported constructors accept concrete source-bound commands; no selection/caller callback exists.</summary>
public sealed class PreparedNewStyleApplicationCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight
{
    private readonly PreparedStyleCatalogCommand _catalog;
    private readonly IDocumentCommand[] _paragraphs;
    private int _applied;
    private bool _catalogApplied;
    public PreparedNewStyleApplicationCommand(PreparedStyleCatalogCommand catalog,
        IReadOnlyList<SourceBoundParagraphFormattingCommand> paragraphs) : this(catalog, paragraphs.Cast<IDocumentCommand>().ToArray()) { }
    public PreparedNewStyleApplicationCommand(PreparedStyleCatalogCommand catalog,
        IReadOnlyList<NoteParagraphStyleCommand> paragraphs) : this(catalog, paragraphs.Cast<IDocumentCommand>().ToArray()) { }
    private PreparedNewStyleApplicationCommand(PreparedStyleCatalogCommand catalog, IDocumentCommand[] paragraphs)
    {
        ArgumentNullException.ThrowIfNull(catalog); ArgumentNullException.ThrowIfNull(paragraphs);
        if (catalog.Definition is null || paragraphs.Length == 0) throw new ArgumentException("New Style needs a prepared definition and captured paragraphs.");
        _catalog = catalog; _paragraphs = paragraphs;
    }
    public string Label => "New Style";
    public int EstimatedBytes => 256 + _catalog.EstimatedBytes + _paragraphs.Sum(command => command.EstimatedBytes);
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        var catalog = (IDocumentCommandOwnershipPreflight)_catalog;
        if (undo) catalog.ValidateRevertOwnership(context); else catalog.ValidateApplyOwnership(context);
        foreach (var paragraph in _paragraphs.OfType<IDocumentCommandOwnershipPreflight>())
            if (undo) paragraph.ValidateRevertOwnership(context); else paragraph.ValidateApplyOwnership(context);
    }
    private void ValidateAvailability(IDocumentCommandContext context)
    {
        Validate(context, false);
        foreach (var paragraph in _paragraphs.OfType<IDocumentCommandAvailabilityPreflight>()) paragraph.ValidateApplyAvailability(context);
    }
    public bool HasEffect(IDocumentCommandContext context) { Validate(context, false); return true; }
    public void Apply(IDocumentCommandContext context)
    {
        ValidateAvailability(context); _applied = 0;
        try
        {
            _catalog.Apply(context); _catalogApplied = true;
            foreach (var paragraph in _paragraphs) { _applied++; paragraph.Apply(context); }
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            for (var index = _applied - 1; index >= 0; index--)
                try { _paragraphs[index].Revert(context); } catch (Exception error) { errors.Add(error); }
            try { if (_catalogApplied) _catalog.Revert(context); } catch (Exception error) { errors.Add(error); }
            _applied = 0; _catalogApplied = false;
            if (errors.Count > 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_catalogApplied) return; Validate(context, true);
        for (var index = _applied - 1; index >= 0; index--) _paragraphs[index].Revert(context);
        _catalog.Revert(context); _applied = 0; _catalogApplied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context, true);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) => ValidateAvailability(context);
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
}

public sealed class NoteNewStyleApplicationCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight
{
    private readonly PreparedNewStyleApplicationCommand _application;
    public NoteNewStyleApplicationCommand(NoteStoryOwner owner, PreparedStyleCatalogCommand catalog,
        IReadOnlyList<NoteParagraphStyleCommand> paragraphs)
    {
        ArgumentNullException.ThrowIfNull(owner); ArgumentNullException.ThrowIfNull(paragraphs);
        if (paragraphs.Any(paragraph => !ReferenceEquals(paragraph.Owner.Document, owner.Document)
            || !ReferenceEquals(paragraph.Owner.Note, owner.Note))) throw new ArgumentException("New Style has foreign note paragraphs.");
        Owner = owner; _application = new(catalog, paragraphs);
    }
    public NoteStoryOwner Owner { get; }
    public string Label => _application.Label;
    public int EstimatedBytes => 128 + _application.EstimatedBytes;
    private void Validate(IDocumentCommandContext context)
    {
        if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("New Style has a foreign note document.");
        Owner.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
    }
    public bool HasEffect(IDocumentCommandContext context) { Validate(context); return _application.HasEffect(context); }
    public void Apply(IDocumentCommandContext context) { Validate(context); _application.Apply(context); }
    public void Revert(IDocumentCommandContext context) { Validate(context); _application.Revert(context); }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    { Validate(context); ((IDocumentCommandOwnershipPreflight)_application).ValidateApplyOwnership(context); }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { Validate(context); ((IDocumentCommandOwnershipPreflight)_application).ValidateRevertOwnership(context); }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    { Validate(context); ((IDocumentCommandAvailabilityPreflight)_application).ValidateApplyAvailability(context); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
}
