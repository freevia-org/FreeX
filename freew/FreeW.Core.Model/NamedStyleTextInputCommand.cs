using System.Runtime.CompilerServices;

namespace FreeW.Core.Model;

/// <summary>Source-only currency for a particular catalog. Capturing it never seeds definitions.</summary>
public sealed class NamedStyleInputCatalogSnapshot
{
    // Existing model hosts serialize access. This derived weak cache is not a mutation epoch:
    // every reuse and every currency query still compares the complete live source.
    private static readonly ConditionalWeakTable<TextDocument, Cache> States = new();
    private sealed class Cache { internal CatalogState? Last; }
    private readonly TextDocument _document;
    private readonly CatalogState _state;

    public NamedStyleInputCatalogSnapshot(TextDocument document) : this(document, CaptureState(document)) { }
    internal NamedStyleInputCatalogSnapshot(TextDocument document, CatalogState state)
    { _document = document; _state = state; }
    public bool IsCurrent => _state.MatchesCurrent(_document);

    internal static CatalogState CaptureState(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var cache = States.GetValue(document, static _ => new Cache());
        if (cache.Last is { } previous && previous.MatchesCurrent(document, out var observedParagraphsCurrent)
            && observedParagraphsCurrent) return previous;
        // Equal replacement records are still valid for old witnesses. Re-observe their current
        // immutable refs once so future captures do not repeatedly allocate on the equality fallback.
        var observed = new CatalogState(document);
        cache.Last = observed; // Exactly one last state; old states live only through real witnesses/history.
        return observed;
    }

    internal sealed class CatalogState
    {
        private readonly TextDocument _document;
        private readonly Dictionary<string, DocumentStyle> _catalog;
        private readonly Entry[] _entries;
        internal CatalogState(TextDocument document)
        {
            _document = document; _catalog = document.Styles;
            _entries = _catalog.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new Entry(pair.Key, pair.Value)).ToArray();
            long bytes = 128;
            foreach (var entry in _entries) bytes = Math.Min(int.MaxValue, bytes + entry.EstimatedBytes);
            EstimatedBytes = bytes;
        }
        internal long EstimatedBytes { get; }
        internal int OwnerHash => HashCode.Combine(RuntimeHelpers.GetHashCode(_document), RuntimeHelpers.GetHashCode(_catalog));
        internal bool MatchesCurrent(TextDocument document) => MatchesCurrent(document, out _);
        internal bool MatchesCurrent(TextDocument document, out bool observedParagraphsCurrent)
        {
            observedParagraphsCurrent = true; // A cache-performance fact, never a currency condition.
            if (!ReferenceEquals(document, _document) || !ReferenceEquals(document.Styles, _catalog)
                || _catalog.Count != _entries.Length) return false;
            foreach (var entry in _entries)
            {
                if (!entry.MatchesCurrent(_catalog, out var sameParagraph)) return false;
                observedParagraphsCurrent &= sameParagraph;
            }
            return true;
        }
        internal bool Equivalent(CatalogState other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (!ReferenceEquals(_document, other._document) || !ReferenceEquals(_catalog, other._catalog)
                || _entries.Length != other._entries.Length) return false;
            for (var index = 0; index < _entries.Length; index++)
                if (!_entries[index].Equivalent(other._entries[index])) return false;
            return true;
        }

        private readonly struct Entry
        {
            private readonly string _key;
            private readonly DocumentStyle _source;
            private readonly DocumentStyle _value;
            private readonly ParagraphFormatting _observedParagraph;
            internal Entry(string key, DocumentStyle source)
            {
                _key = key; _source = source;
                _observedParagraph = source.Paragraph; // ORIGINAL immutable record, not its frozen copy.
                _value = NamedStyleCatalogDeltaCommand.CopyDefinition(source);
            }
            internal long EstimatedBytes => 640L + 2L * (_key.Length + _value.Id.Length + _value.Name.Length
                + (_value.BasedOnStyleId?.Length ?? 0) + (_value.NextStyleId?.Length ?? 0)
                + (_value.LinkedStyleId?.Length ?? 0) + (_value.PreservedTableStyleXml?.Length ?? 0))
                + 64L * _value.Paragraph.TabStops.Count;
            internal bool MatchesCurrent(Dictionary<string, DocumentStyle> catalog, out bool sameParagraph)
            {
                sameParagraph = false;
                if (!catalog.TryGetValue(_key, out var current) || !ReferenceEquals(current, _source)
                    || !NamedStyleCatalogDeltaCommand.SameDefinitionExceptParagraph(current, _value)) return false;
                sameParagraph = ReferenceEquals(current.Paragraph, _observedParagraph);
                if (!sameParagraph) return NamedStyleCatalogDeltaCommand.SameDefinition(current, _value);
                // The original record's init-only scalars cannot change, but its tab list can.
                // Frozen indexed tab values keep the stable full match free of record/iterator copies.
                var liveTabs = current.Paragraph.TabStops; var frozenTabs = _value.Paragraph.TabStops;
                if (liveTabs.Count != frozenTabs.Count) return false;
                for (var index = 0; index < liveTabs.Count; index++)
                    if (liveTabs[index] != frozenTabs[index]) return false;
                return true;
            }
            internal bool Equivalent(Entry other) => _key == other._key && ReferenceEquals(_source, other._source)
                && NamedStyleCatalogDeltaCommand.SameDefinition(_value, other._value);
        }
    }

    // OwnershipView deliberately admits value-type equality. Same-state is fast; exact restored A
    // remains equivalent to an earlier A after the one-last cache observed B. No global pool needed.
    internal readonly struct CatalogToken : IEquatable<CatalogToken>
    {
        private readonly CatalogState? _state;
        internal CatalogToken(CatalogState state) => _state = state;
        public bool Equals(CatalogToken other) => ReferenceEquals(_state, other._state)
            || _state is not null && other._state is not null && _state.Equivalent(other._state);
        public override bool Equals(object? other) => other is CatalogToken token && Equals(token);
        public override int GetHashCode() => _state?.OwnerHash ?? 0;
    }
}

/// <summary>Created by the actual source Apply, before callbacks. Contains no native view or delegate.</summary>
public sealed class NamedStyleTextInputReceipt
{
    private readonly Run[] _runs;
    private readonly NoteRunState[] _values;
    private readonly BookmarkBoundary[] _bookmarks;
    private readonly ParagraphFormattingTarget? _body;
    private readonly NoteParagraphAddress? _note;
    private readonly string? _paragraphStyle;
    private readonly ParagraphFormatting _formatting;
    private readonly RunFormatting? _mark;
    internal NamedStyleTextInputReceipt(TextDocument document, Paragraph paragraph, int offset,
        ParagraphFormattingTarget? body, NoteParagraphAddress? note,
        NamedStyleInputCatalogSnapshot.CatalogState catalog)
    {
        Document = document; Paragraph = paragraph; CaretOffset = offset; _body = body; _note = note;
        _runs = paragraph.Runs.ToArray(); _values = _runs.Select(run => new NoteRunState(run)).ToArray();
        _bookmarks = paragraph.BookmarkBoundaries.ToArray(); _paragraphStyle = paragraph.StyleId;
        _formatting = paragraph.Formatting; _mark = paragraph.MarkFormatting; Catalog = new(document, catalog);
    }
    public TextDocument Document { get; }
    public Paragraph Paragraph { get; }
    public int CaretOffset { get; }
    public NamedStyleInputCatalogSnapshot Catalog { get; }
    public bool IsCurrent => (_body?.IsCurrent ?? _note?.IsCurrent ?? false) && Catalog.IsCurrent
        && Paragraph.StyleId == _paragraphStyle && Paragraph.Formatting == _formatting && Paragraph.MarkFormatting == _mark
        && Paragraph.Runs.Count == _runs.Length && Paragraph.Runs.Select((run, i) => ReferenceEquals(run, _runs[i]) && _values[i].IsCurrent).All(x => x)
        && Paragraph.BookmarkBoundaries.SequenceEqual(_bookmarks);
}

/// <summary>Only concrete typed insertion factories are admitted. Catalog and inserted style link
/// are one source operation with preflight/rollback and recorded ownership; no native callback escapes.</summary>
public class NamedStyleTextInputCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
{
    private const string CatalogEdge = "named-style-input:catalog";
    private readonly TextDocument _document;
    private readonly Paragraph _paragraph;
    private readonly IDocumentCommand _text;
    private readonly NamedStyleCatalogDeltaCommand? _catalog;
    private readonly ParagraphFormattingTarget? _body;
    private readonly NoteParagraphAddress? _note;
    private readonly int _caret;
    private readonly NoteRunState[] _beforeRuns;
    private NoteRunState[]? _afterRuns;
    private readonly NamedStyleInputCatalogSnapshot.CatalogState _beforeCatalog;
    private NamedStyleInputCatalogSnapshot.CatalogState? _afterCatalog;
    private bool _catalogApplied, _textStarted;
    private NamedStyleTextInputCommand(TextDocument document, Paragraph paragraph, int caret, string styleId,
        SourceBoundParagraphRunEditCommand? bodyText, NoteParagraphRunEditCommand? noteText,
        ParagraphFormattingTarget? body, NoteParagraphAddress? note)
    {
        _document = document; _paragraph = paragraph; _caret = caret; _body = body; _note = note;
        _text = (IDocumentCommand?)bodyText ?? noteText!;
        _catalog = document.Styles.ContainsKey(styleId) ? null : new(document, styleId);
        _beforeCatalog = NamedStyleInputCatalogSnapshot.CaptureState(document);
        _beforeRuns = CaptureDetachedRunPolicy(paragraph);
    }
    // A later certified sibling may format attached runs in place. Command-owned policy remains
    // detached; replay validates that policy against its recorded stage, not the current source.
    private static NoteRunState[] CaptureDetachedRunPolicy(Paragraph paragraph) => paragraph.Runs
        .Select(run => new NoteRunState(RevisionEditPlanner.CloneRunWithText(run, run.Text))).ToArray();

    private sealed class NoteCommand : NamedStyleTextInputCommand, INoteOwnedCommand
    {
        private readonly NoteParagraphAddress _address;
        internal NoteCommand(NoteParagraphAddress address, int caret, string styleId, NoteParagraphRunEditCommand text)
            : base(address.Owner.Document, address.Paragraph, caret, styleId, null, text, null, address) => _address = address;
        public NoteStoryOwner Owner => _address.Owner;
    }
    public static NamedStyleTextInputCommand? ForBody(TextDocument document, int block, int offset, string text,
        RunFormatting formatting, string styleId, RevisionEditPlanner.InsertOptions options = default)
    {
        if (!IsCharacterStyle(document, styleId) || string.IsNullOrEmpty(text) || text.IndexOfAny(['\r', '\n']) >= 0
            || document.Blocks.ElementAtOrDefault(block) is not Paragraph paragraph) return null;
        var owner = ParagraphFormattingTarget.ForBody(document, block, paragraph);
        if (!owner.CanFormat) return null;
        var inserted = new Run(text, formatting) { StyleId = styleId, Revision = options.Revision,
            RevisionAuthor = options.RevisionAuthor, RevisionDateXml = options.RevisionDateXml,
            HyperlinkUrl = options.HyperlinkUrl, HyperlinkAnchor = options.HyperlinkAnchor, HyperlinkTooltip = options.HyperlinkTooltip };
        var plan = StoryParagraphRunEditPlanner.PlanReplace(paragraph, offset, offset, [inserted]);
        return plan is null ? null : new(document, paragraph, plan.CaretOffset, styleId,
            SourceBoundParagraphRunEditCommand.ForBody(document, block, paragraph, plan), null, owner, null);
    }
    public static NamedStyleTextInputCommand? ForNote(NoteParagraphAddress address, NoteTextPoint point,
        string text, RunFormatting formatting, string styleId)
    {
        if (!IsCharacterStyle(address.Owner.Document, styleId)) return null;
        var command = NoteLiteralEditPlanner.PrepareNamedStyleInsertion(address, point, text, formatting, styleId);
        if (command is null || command.MutationKind != DocumentCommandMutationKind.BodyText
            || !NoteLiteralEditPlanner.TryOffset(address.Paragraph, point, out var from)) return null;
        return new NoteCommand(address, from + text.Length, styleId, command);
    }
    private static bool IsCharacterStyle(TextDocument document, string styleId)
    {
        if (string.IsNullOrWhiteSpace(styleId)) return false;
        // EnsureSeeded already returns an existing definition as-is. Do not copy/repair its parents.
        if (document.Styles.TryGetValue(styleId, out var existing)) return existing.Type == StyleType.Character;
        var planning = NamedStyleCatalogDeltaCommand.PlanningDocument(document);
        BuiltInStyles.EnsureSeeded(planning, styleId);
        return planning.Styles.TryGetValue(styleId, out var style) && style.Type == StyleType.Character;
    }
    internal int PlannedCaretOffset => _caret;
    public NamedStyleTextInputReceipt? Receipt { get; private set; }
    public string Label => "Insert styled text";
    public DocumentCommandMutationKind MutationKind => _text.MutationKind;
    public int EstimatedBytes
    {
        get
        {
            // Charge each distinct physical state once within this command. Separate commands still
            // conservatively charge the shared state again; cross-command budget deduplication is open.
            var catalogBytes = _beforeCatalog.EstimatedBytes;
            if (_afterCatalog is { } after && !ReferenceEquals(after, _beforeCatalog)) catalogBytes += after.EstimatedBytes;
            return (int)Math.Min(int.MaxValue, 512L + _text.EstimatedBytes + (_catalog?.EstimatedBytes ?? 0)
                + catalogBytes + (_beforeRuns.LongLength + (_afterRuns?.LongLength ?? 0)) * 512);
        }
    }
    public bool HasEffect(IDocumentCommandContext context) { Validate(context, false); return _text.HasEffect(context); }
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        if (!ReferenceEquals(context.Document, _document)) throw new InvalidOperationException("The styled insertion has a foreign document.");
        if (_body?.IsCurrent == false || _note?.IsCurrent == false) throw new InvalidOperationException("The styled insertion has a retired source owner.");
        if ((undo ? _afterCatalog : _beforeCatalog)?.MatchesCurrent(_document) != true
            || !_paragraph.Runs.Select(run => new NoteRunState(run)).SequenceEqual(undo ? _afterRuns ?? [] : _beforeRuns))
            throw new InvalidOperationException("The styled insertion source payload changed outside its operation.");
        var text = (IDocumentCommandOwnershipPreflight)_text;
        if (undo) { text.ValidateRevertOwnership(context); (_catalog as IDocumentCommandOwnershipPreflight)?.ValidateRevertOwnership(context); }
        else { text.ValidateApplyOwnership(context); (_catalog as IDocumentCommandOwnershipPreflight)?.ValidateApplyOwnership(context); }
    }
    private void Availability(IDocumentCommandContext context)
    {
        if (_body?.CanFormat == false) throw new InvalidOperationException("The source insertion is locked.");
        if (_text is IDocumentCommandAvailabilityPreflight typed) typed.ValidateApplyAvailability(context);
    }
    public void Apply(IDocumentCommandContext context)
    {
        Validate(context, false); Availability(context); _textStarted = false; _catalogApplied = false;
        try
        {
            if (_catalog is { } catalog && catalog.HasEffect(context)) { catalog.Apply(context); _catalogApplied = true; }
            _textStarted = true; _text.Apply(context);
            _afterCatalog = NamedStyleInputCatalogSnapshot.CaptureState(_document);
            Receipt = new(_document, _paragraph, _caret, _body, _note, _afterCatalog);
            _afterRuns = CaptureDetachedRunPolicy(_paragraph);
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            if (_textStarted) try { _text.Revert(context); } catch (Exception error) { errors.Add(error); }
            if (_catalogApplied) try { _catalog!.Revert(context); } catch (Exception error) { errors.Add(error); }
            _textStarted = _catalogApplied = false; Receipt = null;
            if (errors.Count > 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_textStarted && !_catalogApplied) return;
        Validate(context, true); _text.Revert(context); if (_catalogApplied) _catalog!.Revert(context);
        _textStarted = _catalogApplied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext c) => Validate(c, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext c) => Validate(c, true);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext c) { Validate(c, false); Availability(c); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext c) => Apply(c);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        ((IDocumentReplayRecordable)_text).CaptureReplayOwnership(capture, context);
        capture.Add(_document, CatalogEdge, () =>
            [new NamedStyleInputCatalogSnapshot.CatalogToken(NamedStyleInputCatalogSnapshot.CaptureState(_document))]);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (!ReferenceEquals(context.Document, _document) || _beforeRuns.Any(state => !state.IsCurrent)
            || _afterRuns?.Any(state => !state.IsCurrent) == true) throw DocumentOwnershipView.Stale();
        ((IDocumentReplayRecordable)_text).ValidateReplayStage(context, view, apply);
        var expected = apply ? _beforeCatalog : _afterCatalog;
        var tokens = view.Read<NamedStyleInputCatalogSnapshot.CatalogToken>(_document, CatalogEdge);
        if (!view.Read<NoteRunState>(_paragraph, "note-runs").SequenceEqual(apply ? _beforeRuns : _afterRuns ?? [])
            || expected is null || tokens.Length != 1
            || !new NamedStyleInputCatalogSnapshot.CatalogToken(expected).Equals(tokens[0]))
            throw DocumentOwnershipView.Stale();
    }
}
