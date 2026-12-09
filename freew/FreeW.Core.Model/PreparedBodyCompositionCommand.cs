namespace FreeW.Core.Model;

/// <summary>A detached BODY draft plus the original source authority. It is not a document edit.
/// Only this preparation's accepted ledger can produce a command; virtual run ordinals are never owners.</summary>
public sealed class PreparedBodyComposition
{
    private readonly BodyCompositionSource _source;
    private readonly StoryParagraphCompositionLedger _ledger;
    internal PreparedBodyComposition(BodyCompositionSource source, StoryParagraphCompositionLedger ledger)
    { _source = source; _ledger = ledger; }
    public StoryParagraphCompositionLedger.Snapshot Current => _ledger.Current;
    public bool IsCurrent => _source.IsCurrent();
    public static PreparedBodyComposition? Create(TextDocument document, int blockIndex,
        StoryParagraphCompositionLedger.TextRange selection)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Blocks.ElementAtOrDefault(blockIndex) is not Paragraph paragraph
            || paragraph.Runs.Any(run => run.StyleId is not null)
            || !BodyCompositionSource.AllowsWrite(document)) return null;
        var ledger = StoryParagraphCompositionLedger.Create(paragraph, selection, StoryParagraphCompositionLedger.RangeBoundaryPolicy.UnicodeScalar, StoryParagraphCompositionLedger.ExplicitInsertPolicy.MeasuredWithActiveMark,
            StoryParagraphCompositionLedger.SelectionPolicy.NativeComposedCharacters);
        return ledger is null ? null : new(new(document, blockIndex, paragraph), ledger);
    }
    public StoryParagraphCompositionLedger.Result SetMarked(long revision, string text,
        StoryParagraphCompositionLedger.TextRange selection, StoryParagraphCompositionLedger.TypingStyle style,
        StoryParagraphCompositionLedger.TextRange? replacement = null) => style?.StyleId is not null
            ? new(StoryParagraphCompositionLedger.OperationStatus.Refused, Current, StoryParagraphCompositionLedger.RefusalReason.InvalidTypingStyle)
            : _ledger.SetMarked(revision, text, selection, style!, replacement);
    public StoryParagraphCompositionLedger.Result Insert(long revision, string text,
        StoryParagraphCompositionLedger.TypingStyle style, StoryParagraphCompositionLedger.TextRange? replacement = null) =>
        style?.StyleId is not null
            ? new(StoryParagraphCompositionLedger.OperationStatus.Refused, Current, StoryParagraphCompositionLedger.RefusalReason.InvalidTypingStyle)
            : _ledger.InsertFinal(revision, text, style!, replacement);
    public StoryParagraphCompositionLedger.Result Accept(long revision) => _ledger.Accept(revision);
    public StoryParagraphCompositionLedger.Result Cancel(long revision) => _ledger.Cancel(revision);
    /// <summary>A normal-input producer may supply detached typed runs, using this SAME original
    /// authority. No callback or execution against a shadow document is retained.</summary>
    public PreparedBodyCompositionCommand? CreateLiteralEdit(Paragraph detached, StoryParagraphCompositionLedger.TextRange selection)
    {
        ArgumentNullException.ThrowIfNull(detached);
        var ledger = StoryParagraphCompositionLedger.Create(detached, selection, StoryParagraphCompositionLedger.RangeBoundaryPolicy.UnicodeScalar, StoryParagraphCompositionLedger.ExplicitInsertPolicy.MeasuredWithActiveMark,
            StoryParagraphCompositionLedger.SelectionPolicy.NativeComposedCharacters);
        return ledger is null || detached.Runs.Any(run => run.StyleId is not null)
            || !_source.Policy.SameValues(new(detached)) || !IsCurrent ? null : new(_source, ledger.Current);
    }
    public PreparedBodyCompositionCommand? CreateCommand()
    {
        if (Current.State != StoryParagraphCompositionLedger.Phase.Accepted || !IsCurrent) return null;
        return new(_source, Current);
    }
}

/// <summary>One accepted literal BODY composition. History owns source/model values, never a renderer,
/// native client, provider callback, or a later query of the current selection.</summary>
public sealed class PreparedBodyCompositionCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private const string ContextEdge = "body-composition-context";
    private const string CatalogEdge = "body-composition-catalog";
    private readonly BodyCompositionSource _source;
    private readonly StoryParagraphCompositionLedger.Snapshot _snapshot;
    private readonly Run[] _after;
    private readonly NoteRunState[] _afterPolicy;
    private readonly RetainedRunSnapshot _afterRuns;
    private bool _applied, _pureRefusal;
    internal bool PureAdmissionRefusal => _pureRefusal;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureRefusal;
    internal PreparedBodyCompositionCommand(BodyCompositionSource source, StoryParagraphCompositionLedger.Snapshot accepted)
    {
        _source = source; CaretOffset = accepted.Selection.Start; SelectionLength = accepted.Selection.Length;
        var paragraph = accepted.ToParagraph();
        // Canonical runs use the existing typed literal coalescer. Virtual provenance pieces are
        // useful while marked, but are not an excuse to create different equal-format run seams.
        // An admitted literal planner can intentionally leave zero runs (for example, removing
        // an AutoFormat list marker). PlanReplace rejects a zero-length insertion of no runs as
        // a no-op; that does not make this accepted, source-bound empty after-state invalid.
        if (paragraph.Runs.Count > 0)
        {
            var normalized = StoryParagraphRunEditPlanner.PlanReplace(new Paragraph(), 0, 0, paragraph.Runs.ToArray())
                ?? throw new ArgumentException("The accepted composition is not a literal run plan.", nameof(accepted));
            paragraph.Runs.Clear(); paragraph.Runs.AddRange(normalized.Runs);
        }
        _snapshot = StoryParagraphCompositionLedger.Create(paragraph, accepted.Selection,
            StoryParagraphCompositionLedger.RangeBoundaryPolicy.UnicodeScalar, StoryParagraphCompositionLedger.ExplicitInsertPolicy.MeasuredWithActiveMark,
            StoryParagraphCompositionLedger.SelectionPolicy.NativeComposedCharacters)!.Current;
        _after = paragraph.Runs.ToArray();
        _afterPolicy = BodyCompositionSource.DetachedPolicy(_after); _afterRuns = new(_after);
    }
    public string Label => "Composition";
    public int CaretOffset { get; }
    public int SelectionLength { get; }
    public bool IsApplied => _applied;
    public BodyCompositionAppliedReceipt? Receipt { get; private set; }
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, _source.EstimatedBytes + _afterRuns.EstimatedBytes
        + _afterPolicy.Sum(state => (long)state.EstimatedBytes));
    public bool HasEffect(IDocumentCommandContext context)
    {
        Guard(context, false);
        // Replacing a selection with identical text is still an accepted input/caret gesture,
        // and replaces its run owners just like the normal typing producer. Passive Accept/Cancel
        // without an edit never constructs this command.
        return true;
    }
    private void Guard(IDocumentCommandContext context, bool undo)
    {
        _pureRefusal = false;
        // Context getters are caller code. Read once before the callback-free source checks;
        // never run another getter after validating the exact raw witness.
        var document = context.Document;
        if (!ReferenceEquals(document, _source.Document)
            || !undo && (!BodyCompositionSource.AllowsWrite(_source.Document) || Receipt is null && !_source.InitialPolicyIsCurrent)
            || !_source.Matches(undo ? _after : _source.Before, undo ? _afterPolicy : _source.BeforePolicy))
        { _pureRefusal = true; throw BodyCompositionSource.Stale(); }
        // Unexpected getter/observation exceptions never become a blanket no-work proof.
    }
    public void Apply(IDocumentCommandContext context)
    {
        Guard(context, false);
        if (_applied) { _pureRefusal = true; throw BodyCompositionSource.Stale(); }
        // Everything above is callback-free. Allocate receipt before publishing source, then seal
        // it from the command-owned after identities; observers cannot turn acceptance into refusal.
        var receipt = new BodyCompositionAppliedReceipt(_source, _after, _afterPolicy, _afterRuns, _snapshot);
        _source.Paragraph.Runs.EnsureCapacity(_after.Length);
        var runs = _afterRuns.Restore();
        _source.Paragraph.Runs.Clear(); _source.Paragraph.Runs.AddRange(runs);
        _applied = true; Receipt = receipt;
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) { _pureRefusal = true; return; }
        Guard(context, true);
        _source.Paragraph.Runs.EnsureCapacity(_source.Before.Length);
        var runs = _source.BeforeRuns.Restore();
        _source.Paragraph.Runs.Clear(); _source.Paragraph.Runs.AddRange(runs); _applied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Guard(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { if (_applied) Guard(context, true); }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) => Guard(context, false);
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        _source.Owner.CaptureReplayOwnership(capture);
        capture.Add(_source.Document, CatalogEdge, () => [new NamedStyleInputCatalogSnapshot.CatalogToken(NamedStyleInputCatalogSnapshot.CaptureState(_source.Document))]);
        capture.Add(_source.Document, ContextEdge, () => [new BodyCompositionContextToken(_source.Document)]);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        // A legitimate sibling can change attached runs or move the owner between recorded stages.
        // Detached templates are immutable policy; the supplied stage view is the attached-source certificate.
        if (!ReferenceEquals(context.Document, _source.Document) || _source.BeforePolicy.Any(state => !state.IsCurrent)
            || _afterPolicy.Any(state => !state.IsCurrent)) throw BodyCompositionSource.Stale();
        _source.Owner.ValidateReplayStage(context.Document, view, apply);
        if (!view.Read<Run>(_source.Paragraph, "runs").SequenceEqual(apply ? _source.Before : _after, ReferenceEqualityComparer.Instance)
            || !view.Read<NoteRunState>(_source.Paragraph, "note-runs").SequenceEqual(apply ? _source.BeforePolicy : _afterPolicy)
            || !view.Read<ParagraphReplayPolicyToken>(_source.Paragraph, "paragraph-policy")[0].Matches(_source.Policy)
            || !view.Read<NamedStyleInputCatalogSnapshot.CatalogToken>(_source.Document, CatalogEdge).SequenceEqual([_source.CatalogToken])
            || !view.Read<BodyCompositionContextToken>(_source.Document, ContextEdge).SequenceEqual([_source.Context]))
            throw BodyCompositionSource.Stale();
    }
}

/// <summary>Acceptance belongs to this command, even when a Changed observer retires the originating view.</summary>
public sealed class BodyCompositionAppliedReceipt
{
    private readonly BodyCompositionSource _source;
    private readonly Run[] _runs;
    private readonly NoteRunState[] _policy;
    private readonly RetainedRunSnapshot _values;
    private readonly StoryParagraphCompositionLedger.Snapshot _snapshot;
    internal BodyCompositionAppliedReceipt(BodyCompositionSource source, Run[] runs, NoteRunState[] policy,
        RetainedRunSnapshot values, StoryParagraphCompositionLedger.Snapshot snapshot)
    { _source = source; _runs = runs; _policy = policy; _values = values; _snapshot = snapshot; CaretOffset = snapshot.Selection.Start; SelectionLength = snapshot.Selection.Length; }
    /// <summary>Continues from command-owned after values/identities, never a recapture of foreign
    /// current text after publication. Callers must also retain their own live view/binding lease.</summary>
    public PreparedBodyComposition? PrepareContinuation()
    {
        if (!IsCurrent) return null;
        var ledger = StoryParagraphCompositionLedger.Create(_snapshot.ToParagraph(), _snapshot.Selection,
            StoryParagraphCompositionLedger.RangeBoundaryPolicy.UnicodeScalar, StoryParagraphCompositionLedger.ExplicitInsertPolicy.MeasuredWithActiveMark,
            StoryParagraphCompositionLedger.SelectionPolicy.NativeComposedCharacters);
        return ledger is null ? null : new(new BodyCompositionSource(_source, _runs, _policy, _values), ledger);
    }
    public TextDocument Document => _source.Document;
    public Paragraph Paragraph => _source.Paragraph;
    public int CaretOffset { get; }
    public int SelectionLength { get; }
    public bool IsCurrent => _source.Matches(_runs, _policy);
}

internal sealed class BodyCompositionSource
{
    internal TextDocument Document { get; }
    internal Paragraph Paragraph { get; }
    internal ParagraphFormattingTarget Owner { get; }
    internal Run[] Before { get; }
    internal NoteRunState[] BeforePolicy { get; }
    internal RetainedRunSnapshot BeforeRuns { get; }
    internal ParagraphReplayPolicy Policy { get; }
    internal NamedStyleInputCatalogSnapshot.CatalogToken CatalogToken { get; }
    internal BodyCompositionContextToken Context { get; }
    private readonly long _catalogBytes;
    private readonly ParagraphFormatting _rawFormatting;
    private readonly ProtectionSettings _protection;
    private readonly bool _final, _tracked;
    internal BodyCompositionSource(TextDocument document, int block, Paragraph paragraph)
    {
        Document = document; Paragraph = paragraph; Owner = ParagraphFormattingTarget.ForBody(document, block, paragraph);
        Before = paragraph.Runs.ToArray(); BeforePolicy = DetachedPolicy(Before); BeforeRuns = new(Before);
        Policy = new(paragraph); _rawFormatting = paragraph.Formatting;
        _protection = document.Protection; _final = document.MarkedAsFinal; _tracked = document.TrackRevisions;
        var catalog = NamedStyleInputCatalogSnapshot.CaptureState(document);
        CatalogToken = new(catalog); _catalogBytes = catalog.EstimatedBytes; Context = new(document);
    }
    internal BodyCompositionSource(BodyCompositionSource original, Run[] owners, NoteRunState[] policy, RetainedRunSnapshot values)
    {
        Document = original.Document; Paragraph = original.Paragraph; Owner = original.Owner;
        Before = owners; BeforePolicy = policy; BeforeRuns = values; Policy = original.Policy;
        _rawFormatting = original._rawFormatting; _protection = original._protection; _final = original._final; _tracked = original._tracked;
        CatalogToken = original.CatalogToken; _catalogBytes = original._catalogBytes; Context = original.Context;
    }
    internal long EstimatedBytes => 256L + BeforeRuns.EstimatedBytes + BeforePolicy.Sum(state => (long)state.EstimatedBytes)
        + Policy.EstimatedBytes + Context.EstimatedBytes + _catalogBytes;
    internal static NoteRunState[] DetachedPolicy(IEnumerable<Run> runs) => runs
        .Select(run => new NoteRunState(RevisionEditPlanner.CloneRunWithText(run, run.Text))).ToArray();
    internal bool InitialPolicyIsCurrent => Document.Protection == _protection && Document.MarkedAsFinal == _final && Document.TrackRevisions == _tracked;
    internal bool IsCurrent() => Matches(Before, BeforePolicy) && InitialPolicyIsCurrent && AllowsWrite(Document);
    internal bool Matches(Run[] runs, NoteRunState[] policy) => Owner.IsCurrent
        && ReferenceEquals(_rawFormatting, Paragraph.Formatting) && Policy.SameValues(new(Paragraph))
        && Paragraph.Runs.SequenceEqual(runs, ReferenceEqualityComparer.Instance)
        && Paragraph.Runs.Select(run => new NoteRunState(run)).SequenceEqual(policy)
        && policy.All(state => state.IsCurrent)
        && CatalogToken.Equals(new NamedStyleInputCatalogSnapshot.CatalogToken(NamedStyleInputCatalogSnapshot.CaptureState(Document)))
        && Context.Matches(Document);
    internal static bool AllowsWrite(TextDocument document) => !document.MarkedAsFinal
        && document.Protection.Mode == ProtectionMode.None && !document.TrackRevisions;
    internal static InvalidOperationException Stale() => new("The prepared BODY composition no longer owns its original source or policy.");
}

internal readonly struct BodyCompositionContextToken : IEquatable<BodyCompositionContextToken>
{
    // One immutable font observation per unchanged document state; callbacks compare actual
    // face identities/bytes before reuse. This is not a mutation counter or a source authority.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextDocument, FontCache> FontCaches = new();
    private sealed class FontCache { internal Font[]? Last; }
    private static Font[] CaptureFonts(TextDocument document)
    {
        var cache = FontCaches.GetValue(document, static _ => new FontCache());
        lock (cache)
        {
            if (cache.Last is { } fonts && fonts.Length == document.EmbeddedFonts.Count
                && fonts.Select((font, index) => font.Matches(document.EmbeddedFonts[index])).All(same => same)) return fonts;
            return cache.Last = document.EmbeddedFonts.Select(font => new Font(font)).ToArray();
        }
    }
    private readonly RunFormatting _run;
    private readonly ParagraphFormatting _paragraph;
    private readonly DocumentTheme _theme;
    private readonly ThemeScriptFonts? _scripts;
    private readonly bool _runDefault, _paragraphDefault;
    private readonly Font[] _fonts;
    internal BodyCompositionContextToken(TextDocument document)
    {
        _run = document.DefaultRun; _paragraph = document.DefaultParagraph with { TabStops = document.DefaultParagraph.TabStops.ToArray() };
        _theme = document.Theme; _scripts = document.ThemeScriptFonts;
        _runDefault = document.UseWordApplicationDefaultRunFormatting; _paragraphDefault = document.UseWordApplicationDefaultLineSpacing;
        _fonts = CaptureFonts(document);
    }
    internal long EstimatedBytes => 256L + _paragraph.TabStops.Count * 32L + _fonts.Sum(font => font.Bytes);
    internal bool Matches(TextDocument document) => _run == document.DefaultRun
        && (_paragraph with { TabStops = document.DefaultParagraph.TabStops }) == document.DefaultParagraph
        && _paragraph.TabStops.SequenceEqual(document.DefaultParagraph.TabStops) && ReferenceEquals(_theme, document.Theme) && ReferenceEquals(_scripts, document.ThemeScriptFonts)
        && _runDefault == document.UseWordApplicationDefaultRunFormatting && _paragraphDefault == document.UseWordApplicationDefaultLineSpacing
        && _fonts.Length == document.EmbeddedFonts.Count && _fonts.Select((font, index) => font.Matches(document.EmbeddedFonts[index])).All(same => same);
    public bool Equals(BodyCompositionContextToken other) => _run == other._run
        && (_paragraph with { TabStops = other._paragraph.TabStops }) == other._paragraph
        && _paragraph.TabStops.SequenceEqual(other._paragraph.TabStops) && ReferenceEquals(_theme, other._theme) && ReferenceEquals(_scripts, other._scripts)
        && _runDefault == other._runDefault && _paragraphDefault == other._paragraphDefault
        && _fonts.Length == other._fonts.Length && _fonts.Zip(other._fonts).All(pair => pair.First.Same(pair.Second));
    public override bool Equals(object? other) => other is BodyCompositionContextToken token && Equals(token);
    public override int GetHashCode() => 0;
    private sealed class Font
    {
        private readonly EmbeddedFont _owner;
        private readonly byte[]?[] _faces, _values;
        internal Font(EmbeddedFont font)
        { _owner = font; _faces = [font.Regular, font.Bold, font.Italic, font.BoldItalic]; _values = _faces.Select(face => face?.ToArray()).ToArray(); }
        internal long Bytes => _values.Sum(face => face?.LongLength ?? 0);
        internal bool Matches(EmbeddedFont font)
        {
            if (!ReferenceEquals(_owner, font)) return false;
            byte[]?[] faces = [font.Regular, font.Bold, font.Italic, font.BoldItalic];
            for (var index = 0; index < faces.Length; index++)
                if (!ReferenceEquals(_faces[index], faces[index]) || (_values[index] is { } value
                    ? faces[index] is not { } actual || !value.AsSpan().SequenceEqual(actual) : faces[index] is not null)) return false;
            return true;
        }
        internal bool Same(Font other) => ReferenceEquals(_owner, other._owner) && _faces.Length == other._faces.Length
            && _faces.Select((face, index) => ReferenceEquals(face, other._faces[index]) &&
                (_values[index] is { } value ? other._values[index] is { } actual && value.AsSpan().SequenceEqual(actual) : other._values[index] is null)).All(same => same);
    }
}
