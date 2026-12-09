namespace FreeW.Core.Model;

/// <summary>Pure style-closure copying shared by the fragment producer and concrete paste command.</summary>
public static class ShapeClipboardStylePlanner
{
    public static bool TryCloneClosure(TextDocument source, IReadOnlyList<Paragraph> paragraphs,
        out IReadOnlyList<KeyValuePair<string, DocumentStyle>> styles, out string? refusalReason)
    {
        var pending = new Queue<string>(); var seen = new HashSet<string>(StringComparer.Ordinal); var result = new List<KeyValuePair<string, DocumentStyle>>();
        void Add(string? id) { if (!string.IsNullOrEmpty(id)) pending.Enqueue(id); }
        foreach (var paragraph in paragraphs)
        {
            Add(paragraph.StyleId); Add(paragraph.ParagraphFormatRevision?.PreviousStyle?.StyleId);
            foreach (var run in paragraph.Runs)
            { Add(run.StyleId); Add(run.FormatRevision?.PreviousStyleId); }
        }
        foreach (var pair in source.Styles.Where(pair => pair.Value.IsDefault && (pair.Value.Type is StyleType.Paragraph or StyleType.Character))) Add(pair.Key);
        while (pending.TryDequeue(out var id))
        {
            if (!seen.Add(id)) continue;
            if (!source.Styles.TryGetValue(id, out var style))
            { styles = []; refusalReason = "A clipboard style dependency has no source definition: " + id; return false; }
            if (style.PreservedNumbering is not null || style.PreservedTableStyleXml is not null || style.Run.TextEffects is not null)
            { styles = []; refusalReason = "A clipboard style requires numbering, table or text-effect resources."; return false; }
            result.Add(new(id, NamedStyleCatalogDeltaCommand.CopyDefinition(style)));
            Add(style.BasedOnStyleId); Add(style.LinkedStyleId); Add(style.NextStyleId);
        }
        styles = result.AsReadOnly(); refusalReason = null; return true;
    }
}

/// <summary>Atomic source-bound shape paste plus only its missing style definitions. The command
/// accepts concrete prepared data, never a renderer, provider, Action or arbitrary child command.</summary>
public sealed class PasteSourceBoundShapeTextParagraphsCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private const string CatalogEdge = "shape-paste:catalog";
    private const string ContextEdge = "shape-paste:context";
    private readonly ShapeTextSourceTarget _target;
    private readonly ReplaceSourceBoundShapeTextParagraphsCommand _text;
    private readonly KeyValuePair<string, DocumentStyle>[] _added;
    private readonly DocumentStyle[] _addedPolicy;
    private readonly NamedStyleInputCatalogSnapshot.CatalogState _beforeCatalog;
    private NamedStyleInputCatalogSnapshot.CatalogState? _afterCatalog;
    private readonly PasteContext _context;
    private readonly Paragraph[] _beforeParagraphs;
    private readonly Run[][] _beforeRuns;
    private Paragraph[]? _afterParagraphs;
    private Run[][]? _afterRuns;
    private int _insertedStyleCount;
    private bool _textStarted, _applied, _pureAdmissionRefusal;
    public PasteSourceBoundShapeTextParagraphsCommand(ShapeTextSourceTarget target, IReadOnlyList<Paragraph> replacement,
        TextDocument clipboardSource, string label = "Paste")
    {
        ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(replacement); ArgumentNullException.ThrowIfNull(clipboardSource);
        if (!StoryParagraphRichPastePlanner.IsSupportedPayload(clipboardSource, out var reason)) throw new ArgumentException(reason, nameof(clipboardSource));
        if (!StoryParagraphRichPastePlanner.AreSupportedParagraphs(replacement, out reason)) throw new ArgumentException(reason, nameof(replacement));
        target.ValidateSource(target.Document); _target = target; Label = label;
        if (!PasteContext.Compatible(clipboardSource, target.Document)) throw new ArgumentException("The fragment has incompatible default/font context.", nameof(clipboardSource));
        if (!ShapeClipboardStylePlanner.TryCloneClosure(clipboardSource, clipboardSource.Blocks.Cast<Paragraph>().ToArray(), out var closure, out reason))
            throw new ArgumentException(reason, nameof(clipboardSource));
        var added = new List<KeyValuePair<string, DocumentStyle>>();
        foreach (var pair in closure)
        {
            if (target.Document.Styles.TryGetValue(pair.Key, out var existing))
            {
                if (!NamedStyleCatalogDeltaCommand.SameDefinition(existing, pair.Value))
                    throw new ArgumentException("The fragment has a conflicting style dependency: " + pair.Key, nameof(clipboardSource));
            }
            else added.Add(new(pair.Key, NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value)));
        }
        var availableIds = target.Document.Styles.Keys.Concat(added.Select(pair => pair.Key)).ToHashSet(StringComparer.Ordinal);
        foreach (var paragraph in replacement)
            if (new[] { paragraph.StyleId, paragraph.ParagraphFormatRevision?.PreviousStyle?.StyleId }
                .Concat(paragraph.Runs.SelectMany(run => new[] { run.StyleId, run.FormatRevision?.PreviousStyleId }))
                .Any(id => id is not null && !availableIds.Contains(id)))
                throw new ArgumentException("The replacement contains an unresolved style reference.", nameof(replacement));
        _added = added.ToArray(); _addedPolicy = _added.Select(pair => NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value)).ToArray();
        _beforeCatalog = NamedStyleInputCatalogSnapshot.CaptureState(target.Document); _context = new(target.Document);
        _beforeParagraphs = target.Shape.TextParagraphs.ToArray(); _beforeRuns = _beforeParagraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
        _text = new(target, replacement, label);
    }
    public static bool TryCreate(ShapeTextSourceTarget target, IReadOnlyList<Paragraph> replacement, TextDocument clipboardSource,
        out PasteSourceBoundShapeTextParagraphsCommand? command, out string? refusalReason, string label = "Paste")
    {
        try { command = new(target, replacement, clipboardSource, label); refusalReason = null; return true; }
        catch (ArgumentException error) { command = null; refusalReason = error.Message; return false; }
    }
    public string Label { get; }
    public bool IsApplied => _applied;
    internal bool PureAdmissionRefusal => _pureAdmissionRefusal;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureAdmissionRefusal;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 512L + _text.EstimatedBytes + _beforeCatalog.EstimatedBytes
        + (_afterCatalog?.EstimatedBytes ?? 0) + _added.LongLength * 768 + _context.EstimatedBytes);
    private void Validate(IDocumentCommandContext context, bool undo)
    {
        _pureAdmissionRefusal = false; var document = SourceDocument(context);
        if ((undo ? _afterCatalog : _beforeCatalog)?.MatchesCurrent(document) != true || !_context.Matches(document)
            || !SameRunOwners(undo)
            || !_added.Select((pair, index) => NamedStyleCatalogDeltaCommand.SameDefinition(pair.Value, _addedPolicy[index])).All(current => current))
            throw new InvalidOperationException("The shape paste catalog or default/font source changed outside history.");
        var text = (IDocumentCommandOwnershipPreflight)_text;
        if (undo) text.ValidateRevertOwnership(context); else text.ValidateApplyOwnership(context);
    }
    private TextDocument SourceDocument(IDocumentCommandContext context)
    {
        // Sample an adversarial host context once, then use the admitted canonical source. The
        // context getter may return a different document on its next read; it is never a writer.
        var observed = context.Document; _target.ValidateSource(observed); return _target.Document;
    }
    private sealed class CapturedContext(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private bool SameRunOwners(bool undo)
    {
        var paragraphs = undo ? _afterParagraphs : _beforeParagraphs; var runs = undo ? _afterRuns : _beforeRuns;
        return paragraphs is not null && runs is not null
            && paragraphs.SequenceEqual(_target.Shape.TextParagraphs, ReferenceEqualityComparer.Instance)
            && paragraphs.Select((paragraph, index) => paragraph.Runs.SequenceEqual(runs[index], ReferenceEqualityComparer.Instance)).All(current => current);
    }
    private void Availability(IDocumentCommandContext context)
    {
        var document = SourceDocument(context);
        ShapeTextCommandAdmission.RequireWrite(document, ref _pureAdmissionRefusal);
        if (document.TrackRevisions || document.Protection.Mode == ProtectionMode.TrackChangesOnly)
        { _pureAdmissionRefusal = true; throw new InvalidOperationException("Tracked native rich paste needs an explicit incoming-revision composition."); }
        try { ((IDocumentCommandAvailabilityPreflight)_text).ValidateApplyAvailability(context); }
        catch { _pureAdmissionRefusal = _text.PureAdmissionRefusal; throw; }
    }
    public bool HasEffect(IDocumentCommandContext context)
    { Validate(context, false); return ShapeTextCommandAdmission.AllowsWrite(_target.Document) && _text.HasEffect(context); }
    public void Apply(IDocumentCommandContext context)
    {
        Validate(context, false); Availability(context); _insertedStyleCount = 0; _textStarted = false;
        var document = _target.Document;
        document.Styles.EnsureCapacity(document.Styles.Count + _added.Length);
        try
        {
            foreach (var pair in _added)
            {
                document.Styles.Add(pair.Key, pair.Value);
                _insertedStyleCount++; // Only this successful insertion is owned by rollback.
            }
            _textStarted = true; _text.Apply(context);
            _afterParagraphs ??= _target.Shape.TextParagraphs.ToArray(); _afterRuns ??= _afterParagraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
            _afterCatalog = NamedStyleInputCatalogSnapshot.CaptureState(document); _applied = true;
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            if (_textStarted) try { _text.Revert(new CapturedContext(document)); } catch (Exception error) { errors.Add(error); }
            if (_insertedStyleCount != 0) try { RemoveAdded(); } catch (Exception error) { errors.Add(error); }
            _textStarted = _applied = false;
            if (errors.Count != 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return; Validate(context, true); _text.Revert(context); RemoveAdded();
        _textStarted = _applied = false;
    }
    private void RemoveAdded()
    {
        var document = _target.Document; var inserted = _added.Take(_insertedStyleCount).ToArray();
        if (inserted.Any(pair => !document.Styles.TryGetValue(pair.Key, out var value) || !ReferenceEquals(value, pair.Value)))
            throw new InvalidOperationException("The paste no longer owns its inserted style definitions.");
        foreach (var pair in inserted) document.Styles.Remove(pair.Key);
        _insertedStyleCount = 0;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) { if (_applied) Validate(context, true); }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) { Validate(context, false); Availability(context); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        ((IDocumentReplayRecordable)_text).CaptureReplayOwnership(capture, context);
        capture.Add(_target.Document, CatalogEdge, () => [new NamedStyleInputCatalogSnapshot.CatalogToken(NamedStyleInputCatalogSnapshot.CaptureState(_target.Document))]);
        capture.Add(_target.Document, ContextEdge, () => [new ContextToken(new PasteContext(_target.Document))]);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        ((IDocumentReplayRecordable)_text).ValidateReplayStage(context, view, apply);
        var expected = apply ? _beforeCatalog : _afterCatalog; var tokens = view.Read<NamedStyleInputCatalogSnapshot.CatalogToken>(_target.Document, CatalogEdge);
        var contexts = view.Read<ContextToken>(_target.Document, ContextEdge);
        var paragraphs = apply ? _beforeParagraphs : _afterParagraphs; var runs = apply ? _beforeRuns : _afterRuns;
        if (paragraphs is null || runs is null || paragraphs.Select((paragraph, index) =>
            !view.Read<Run>(paragraph, "runs").SequenceEqual(runs[index], ReferenceEqualityComparer.Instance)).Any(stale => stale)
            || expected is null || tokens.Length != 1 || !tokens[0].Equals(new NamedStyleInputCatalogSnapshot.CatalogToken(expected))
            || contexts.Length != 1 || !contexts[0].Equals(new ContextToken(_context))
            || !_added.Select((pair, index) => NamedStyleCatalogDeltaCommand.SameDefinition(pair.Value, _addedPolicy[index])).All(current => current))
            throw DocumentOwnershipView.Stale();
    }

    private readonly struct ContextToken(PasteContext context) : IEquatable<ContextToken>
    {
        private readonly PasteContext _value = context;
        public bool Equals(ContextToken other) => _value.Equivalent(other._value);
        public override bool Equals(object? other) => other is ContextToken token && Equals(token);
        public override int GetHashCode() => 0;
    }
    private sealed class PasteContext(TextDocument document)
    {
        private readonly RunFormatting _run = document.DefaultRun;
        private readonly ParagraphFormatting _paragraph = document.DefaultParagraph with { TabStops = document.DefaultParagraph.TabStops.ToArray() };
        private readonly DocumentTheme _theme = document.Theme;
        private readonly ThemeScriptFonts? _scripts = document.ThemeScriptFonts;
        private readonly bool _defaultRun = document.UseWordApplicationDefaultRunFormatting, _defaultParagraph = document.UseWordApplicationDefaultLineSpacing;
        private readonly FontState[] _fonts = document.EmbeddedFonts.Select(font => new FontState(font)).ToArray();
        internal long EstimatedBytes => 256 + _paragraph.TabStops.Count * 32L + _fonts.Sum(font => font.Bytes);
        internal bool Matches(TextDocument current) => _run == current.DefaultRun && SameParagraph(_paragraph, current.DefaultParagraph)
            && _theme == current.Theme && _scripts == current.ThemeScriptFonts && _defaultRun == current.UseWordApplicationDefaultRunFormatting
            && _defaultParagraph == current.UseWordApplicationDefaultLineSpacing && _fonts.Length == current.EmbeddedFonts.Count
            && _fonts.Select((font, index) => font.Matches(current.EmbeddedFonts[index], true)).All(matches => matches);
        internal bool Equivalent(PasteContext other) => _run == other._run && SameParagraph(_paragraph, other._paragraph)
            && _theme == other._theme && _scripts == other._scripts && _defaultRun == other._defaultRun
            && _defaultParagraph == other._defaultParagraph && _fonts.Length == other._fonts.Length
            && _fonts.Select((font, index) => font.Equivalent(other._fonts[index])).All(same => same);
        internal static bool Compatible(TextDocument source, TextDocument target) => source.DefaultRun.TextEffects is null && target.DefaultRun.TextEffects is null
            && source.DefaultRun == target.DefaultRun && SameParagraph(source.DefaultParagraph, target.DefaultParagraph)
            && source.Theme == target.Theme && source.ThemeScriptFonts == target.ThemeScriptFonts
            && source.UseWordApplicationDefaultRunFormatting == target.UseWordApplicationDefaultRunFormatting
            && source.UseWordApplicationDefaultLineSpacing == target.UseWordApplicationDefaultLineSpacing
            && source.EmbeddedFonts.All(font => target.EmbeddedFonts.Any(existing => new FontState(font).Matches(existing, false)));
        private static bool SameParagraph(ParagraphFormatting a, ParagraphFormatting b) => (a with { TabStops = b.TabStops }) == b && a.TabStops.SequenceEqual(b.TabStops);
    }
    private sealed class FontState(EmbeddedFont font)
    {
        private readonly byte[]? _regular = font.Regular?.ToArray(), _bold = font.Bold?.ToArray(), _italic = font.Italic?.ToArray(), _boldItalic = font.BoldItalic?.ToArray();
        private readonly EmbeddedFont _owner = font;
        internal bool Equivalent(FontState other) => ReferenceEquals(_owner, other._owner)
            && Same(_regular, other._regular) && Same(_bold, other._bold) && Same(_italic, other._italic) && Same(_boldItalic, other._boldItalic);
        internal long Bytes => (_regular?.LongLength ?? 0) + (_bold?.LongLength ?? 0) + (_italic?.LongLength ?? 0) + (_boldItalic?.LongLength ?? 0);
        internal bool Matches(EmbeddedFont current, bool identity) => (!identity || ReferenceEquals(_owner, current))
            && string.Equals(_owner.Family, current.Family, StringComparison.OrdinalIgnoreCase)
            && Same(_regular, current.Regular) && Same(_bold, current.Bold) && Same(_italic, current.Italic) && Same(_boldItalic, current.BoldItalic);
        private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
    }
}
