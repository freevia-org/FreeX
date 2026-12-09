namespace FreeW.Core.Model;

/// <summary>An exact, original BODY paragraph range. Addresses locate owners; they do not authorize
/// equal replacement paragraphs or a later current document. Capture is read-only.</summary>
public sealed class QuickPartBodyInsertTarget
{
    internal readonly TextDocument Document;
    internal readonly int FirstBlock, LastBlock;
    internal readonly Paragraph[] Paragraphs;
    internal readonly StoryParagraphRangePoint Start, End;
    internal readonly DocumentOwnershipView Before;
    private QuickPartBodyInsertTarget(TextDocument document, int firstBlock, int lastBlock,
        Paragraph[] paragraphs, StoryParagraphRangePoint start, StoryParagraphRangePoint end)
    {
        Document = document; FirstBlock = firstBlock; LastBlock = lastBlock;
        Paragraphs = paragraphs; Start = start; End = end; Before = Capture(document);
    }
    public int BlockCount => LastBlock - FirstBlock + 1;
    public bool IsCurrent
    {
        get { try { Before.ValidateCurrent(); return AllowsWrite(Document); } catch (InvalidOperationException) { return false; } }
    }
    public static bool TryCapture(TextDocument document, int firstBlock, int firstOffset, int lastBlock, int lastOffset,
        out QuickPartBodyInsertTarget? target, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(document); target = null; refusal = null;
        if (!AllowsWrite(document)) { refusal = "The document does not admit untracked rich BODY insertion."; return false; }
        if (firstBlock < 0 || lastBlock < firstBlock || lastBlock >= document.Blocks.Count)
        { refusal = "The Quick Part range has no original BODY blocks."; return false; }
        var blocks = document.Blocks.Skip(firstBlock).Take(lastBlock - firstBlock + 1).ToArray();
        if (blocks.Any(block => block is not Paragraph))
        { refusal = "This Quick Part insertion requires a contiguous paragraph range."; return false; }
        var paragraphs = blocks.Cast<Paragraph>().ToArray();
        if (!TryPoint(paragraphs[0], firstOffset, out var start) || !TryPoint(paragraphs[^1], lastOffset, out var end))
        { refusal = "A Quick Part endpoint is outside its original scalar source."; return false; }
        return TryCapture(document, firstBlock, start, lastBlock, end, out target, out refusal);
    }
    /// <summary>Captures exact before/after atomic endpoints. Unlike a numeric collapsed offset,
    /// these references can distinguish both sides of an empty cached field.</summary>
    public static bool TryCapture(TextDocument document, int firstBlock, StoryParagraphRangePoint start,
        int lastBlock, StoryParagraphRangePoint end, out QuickPartBodyInsertTarget? target, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(document); target = null; refusal = null;
        if (!AllowsWrite(document) || firstBlock < 0 || lastBlock < firstBlock || lastBlock >= document.Blocks.Count)
        { refusal = "The original BODY source or insertion policy is unavailable."; return false; }
        var blocks = document.Blocks.Skip(firstBlock).Take(lastBlock - firstBlock + 1).ToArray();
        if (blocks.Any(block => block is not Paragraph))
        { refusal = "This Quick Part insertion requires a contiguous paragraph range."; return false; }
        var paragraphs = blocks.Cast<Paragraph>().ToArray();
        if (paragraphs.Distinct(ReferenceEqualityComparer.Instance).Count() != paragraphs.Length
            || paragraphs.Any(p => p.BlockContentControl is not null || p.BlockCustomXml is not null
                || p.Runs.Any(run => run.Control is not null || StoryParagraphRunEditPlanner.IsAtomic(run)
                    && !QuickPartRichCapture.IsSupportedSimpleField(run)))
            || !QuickPartRichCapture.ValidPoint(paragraphs[0], start)
            || !QuickPartRichCapture.ValidPoint(paragraphs[^1], end))
        { refusal = "The BODY source requires an unsupported structured edit or has stale endpoints."; return false; }
        var admitted = StoryParagraphRangeEditPlanner.Plan(paragraphs, start, end, "\uFFFC");
        if (admitted.Outcome != StoryParagraphRangeEditOutcome.Planned)
        { refusal = admitted.RefusalReason ?? "The BODY range is not editable."; return false; }
        try { target = new(document, firstBlock, lastBlock, paragraphs, start, end); return true; }
        catch (InvalidOperationException error) { refusal = error.Message; return false; }
    }
    internal static bool AllowsWrite(TextDocument document) => !document.MarkedAsFinal
        && document.Protection.Mode == ProtectionMode.None && !document.TrackRevisions;
    internal static DocumentOwnershipView Capture(TextDocument document)
    { var capture = new DocumentOwnershipCapture(); CaptureInto(capture, document); return capture.Finish(); }
    internal static void CaptureInto(DocumentOwnershipCapture capture, TextDocument document)
    {
        capture.Blocks(document);
        foreach (var block in document.Blocks) capture.Block(block);
        CaptureSourceTuples(capture, document.Blocks);
        capture.Add(document, "quick-part:default-pPr-source", () => [new SourceFormattingToken(document.DefaultParagraph)]);
        foreach (var pair in document.Styles)
        {
            var style = pair.Value;
            capture.Add(style, "quick-part:pPr-source", () => [new SourceFormattingToken(style.Paragraph)]);
        }
        capture.Add(document, "quick-part:users", () => [new QuickPartResourceUsers(document)]);
        capture.Add(document, "quick-part:compatibility", () => [new CompatibilityToken(document)]);
        capture.Add(document, "quick-part:theme-resources", () => document.Theme.NativeResources.Cast<object?>().ToArray());
        capture.Add(document, "quick-part:catalog", () => [new NamedStyleInputCatalogSnapshot.CatalogToken(NamedStyleInputCatalogSnapshot.CaptureState(document))]);
        capture.Add(document, "quick-part:context", () => [new BodyCompositionContextToken(document)]);
        capture.Add(document, "quick-part:policy", () => [new Policy(document.MarkedAsFinal, document.Protection, document.TrackRevisions)]);
    }
    internal readonly record struct SourceFormattingToken(InheritedLineSpacingState Line, InheritedParagraphSpacingState Spacing)
    {
        internal SourceFormattingToken(ParagraphFormatting formatting)
            : this(formatting.InheritedLineSpacing.ExportState(), formatting.InheritedParagraphSpacing.ExportState()) { }
    }
    internal static void CaptureSourceTuples(DocumentOwnershipCapture capture, IEnumerable<Block> blocks)
    {
        var seen = new HashSet<Block>(ReferenceEqualityComparer.Instance);
        void Walk(Block block)
        {
            if (!seen.Add(block)) return;
            if (block is Paragraph paragraph)
            {
                capture.Add(paragraph, "quick-part:pPr-source", () => [new SourceFormattingToken(paragraph.Formatting)]);
                capture.Add(paragraph, "quick-part:previous-pPr-source", () => paragraph.ParagraphFormatRevision is { } revision
                    ? [new SourceFormattingToken(revision.PreviousParagraphFormatting)] : []);
            }
            else if (block is Table table)
            {
                // The general replay capture owns topology. Quick Part whole-graph replacement also
                // retains every admitted table value, including while its graph is detached by Undo.
                capture.Add(table, "quick-part:table-values", () => [table.Formatting, table.TableStyleId, table.Borders,
                    table.PreferredWidthPt, table.PreferredWidthPercent, table.Alignment, table.IndentFromLeftPt,
                    table.FloatingPosition, table.FloatingTableAllowsOverlap, table.RightToLeft, table.DefaultCellMargins,
                    table.CellSpacingPt, table.AutoFit]);
                foreach (var row in table.Rows)
                {
                    capture.Add(row, "quick-part:row-values", () => [row.HeightPt, row.HeightRule, row.AllowBreakAcrossPages,
                        row.IsRepeatingHeader, row.RowRevisionAuthor, row.RowRevisionDateXml]);
                    foreach (var cell in row.Cells)
                    {
                        capture.Add(cell, "quick-part:cell-values", () => [cell.PreferredWidth, cell.VerticalAlignment, cell.Margins,
                            cell.Borders, cell.ShadingColorHex, cell.TextDirection, cell.WrapText, cell.FitText]);
                        foreach (var p in cell.Paragraphs) Walk(p); foreach (var nested in cell.NestedTables) Walk(nested);
                    }
                }
            }
        }
        foreach (var block in blocks) Walk(block);
    }
    internal readonly struct CompatibilityToken : IEquatable<CompatibilityToken>
    {
        private readonly int _mode;
        private readonly string[] _flags;
        private readonly object? _defaults;
        private readonly string?[] _xml;
        private readonly bool _embedSystem, _subset;
        internal CompatibilityToken(TextDocument document)
        {
            _mode = document.CompatibilityMode; _flags = document.CompatibilityFlags.ToArray();
            _defaults = document.Preserved.DocumentDefaults;
            var defaults = document.Preserved.DocumentDefaults;
            _xml = [defaults?.Original?.ToString(System.Xml.Linq.SaveOptions.DisableFormatting),
                defaults?.RunProjection?.ToString(System.Xml.Linq.SaveOptions.DisableFormatting),
                defaults?.ParagraphProjection?.ToString(System.Xml.Linq.SaveOptions.DisableFormatting)];
            _embedSystem = document.EmbedSystemFonts; _subset = document.SaveSubsetFonts;
        }
        internal long EstimatedBytes => 96L + _flags.Sum(flag => 2L * flag.Length) + _xml.Sum(xml => 2L * (xml?.Length ?? 0));
        public bool Equals(CompatibilityToken other) => _mode == other._mode && _embedSystem == other._embedSystem
            && _subset == other._subset && ReferenceEquals(_defaults, other._defaults)
            && _flags.SequenceEqual(other._flags) && _xml.SequenceEqual(other._xml);
        public override bool Equals(object? other) => other is CompatibilityToken token && Equals(token);
        public override int GetHashCode() => 0;
    }
    private readonly record struct Policy(bool Final, ProtectionSettings Protection, bool Track);
    private static bool TryPoint(Paragraph paragraph, int offset, out StoryParagraphRangePoint point)
    {
        point = default;
        if (offset < 0 || offset > paragraph.PlainText.Length) return false;
        if (paragraph.Runs.Count == 0) return offset == 0;
        var raw = 0;
        foreach (var run in paragraph.Runs)
        {
            if (raw == offset && run.Text.Length == 0 && StoryParagraphRunEditPlanner.IsAtomic(run)) return false;
            raw += run.Text.Length;
        }
        var position = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index]; var end = position + run.Text.Length;
            if (offset <= end)
            {
                var local = offset - position;
                if (local > 0 && local < run.Text.Length && char.IsHighSurrogate(run.Text[local - 1]) && char.IsLowSurrogate(run.Text[local])) return false;
                if (StoryParagraphRunEditPlanner.IsAtomic(run))
                {
                    if (local != 0 && local != run.Text.Length) return false;
                    point = new(run, index, local, local == run.Text.Length); return true;
                }
                point = new(run, index, local); return true;
            }
            position = end;
        }
        return false;
    }
}

/// <summary>One concrete accepted BODY rich fragment and its owned resource delta. It retains
/// model values/owners only; no view, Session, codec, provider or arbitrary child command.</summary>
public sealed class QuickPartBodyInsertCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private readonly QuickPartBodyInsertTarget _target;
    private readonly QuickPartResourceDelta _resources;
    private readonly Block[] _replacement;
    private readonly Block[] _beforeBlocks, _afterBlocks;
    private readonly DocumentOwnershipView _detachedBefore, _detachedAfter;
    private DocumentOwnershipView? _acceptedAfter;
    private readonly long _resourceUserBytes;
    private long _afterResourceUserBytes;
    private readonly long _contextBytes;
    private long _afterContextBytes;
    private bool _applied, _pureRefusal;
    internal bool PureAdmissionRefusal => _pureRefusal;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureRefusal;
    private QuickPartBodyInsertCommand(QuickPartBodyInsertTarget target, QuickPartResourceDelta resources,
        QuickPartBodyRangePlan plan, bool hasEffect)
    {
        _target = target; _resources = resources; _replacement = plan.Blocks; HasContentEffect = hasEffect;
        _resourceUserBytes = target.Before.Read<QuickPartResourceUsers>(target.Document, "quick-part:users")[0].EstimatedBytes;
        _contextBytes = ContextBytes(target.Before, target.Document);
        _beforeBlocks = target.Document.Blocks.ToArray();
        _afterBlocks = _beforeBlocks.Take(target.FirstBlock).Concat<Block>(_replacement)
            .Concat(_beforeBlocks.Skip(target.LastBlock + 1)).ToArray();
        CaretBlockIndex = target.FirstBlock + plan.CaretBlockIndex; CaretOffset = plan.CaretOffset;
        CaretPoint = plan.CaretPoint;
        var before = new DocumentOwnershipCapture(); foreach (var block in _beforeBlocks) before.Block(block);
        QuickPartBodyInsertTarget.CaptureSourceTuples(before, _beforeBlocks);
        _detachedBefore = before.Finish();
        var detached = new DocumentOwnershipCapture(); foreach (var paragraph in _replacement) detached.Block(paragraph);
        QuickPartBodyInsertTarget.CaptureSourceTuples(detached, _replacement);
        _detachedAfter = detached.Finish();
        // History keeps only captured graph/resource arrays. The detached destination catalog,
        // style map and reserved-ID set were planning inputs, never a second write authority.
        _resources.SealPlanning();
    }
    public static bool TryPrepare(QuickPartBodyInsertTarget target, QuickPartRichContent content,
        out QuickPartBodyInsertCommand? command, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(content);
        command = null; refusal = null;
        if (!target.IsCurrent) { refusal = "The original Quick Part BODY range is no longer current."; return false; }
        var fragment = content.Materialize();
        if (!QuickPartResourceDelta.TryPlan(target.Document, fragment.Document, out var resources, out refusal)
            || !QuickPartBodyRangePlan.TryPlan(target.Paragraphs, target.Start, target.End, fragment, resources!, out var plan, out refusal)) return false;
        if (!target.IsCurrent) { refusal = "The original BODY source changed during Quick Part preparation."; return false; }
        var hasEffect = target.Paragraphs.Length != 1 || target.Start != target.End
            || fragment.Document.Blocks.OfType<Paragraph>().Any(paragraph => paragraph.PlainText.Length != 0)
            || fragment.Document.Blocks.OfType<Paragraph>().Any(paragraph => paragraph.Runs.Any(run => run.FieldKind != RunFieldKind.None))
            || fragment.Document.Blocks.Any(block => block is Table)
            || fragment.SelectedMarks.Any(mark => mark is not null);
        command = new(target, resources!, plan!, hasEffect); return true;
    }
    public string Label => "Insert Quick Part";
    public int CaretBlockIndex { get; }
    public int CaretOffset { get; }
    public StoryParagraphRangePoint? CaretPoint { get; }
    public bool IsApplied => _applied;
    private bool HasContentEffect { get; }
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 512L + _target.Before.EstimatedBytes + _detachedBefore.EstimatedBytes + _detachedAfter.EstimatedBytes
        + 2L * (_resourceUserBytes + _afterResourceUserBytes + _contextBytes + _afterContextBytes)
        + (_acceptedAfter?.EstimatedBytes ?? 0) + _resources.EstimatedBytes);
    private static long ContextBytes(DocumentOwnershipView view, TextDocument document) =>
        view.Read<BodyCompositionContextToken>(document, "quick-part:context")[0].EstimatedBytes
        + view.Read<QuickPartBodyInsertTarget.CompatibilityToken>(document, "quick-part:compatibility")[0].EstimatedBytes;
    public bool IsPreparedSourceCurrent => !_applied && _target.IsCurrent && RetainedAfterIsCurrent();
    private bool RetainedAfterIsCurrent()
    {
        if (!_resources.RetainedValuesAreCurrent) return false;
        try { _detachedBefore.ValidateCurrent(); _detachedAfter.ValidateCurrent(); return true; } catch (InvalidOperationException) { return false; }
    }
    private void Guard(IDocumentCommandContext context, bool undo)
    {
        _pureRefusal = false;
        // Context getters are caller code. Exactly one read precedes all raw model checks.
        var document = context.Document;
        if (!ReferenceEquals(document, _target.Document) || !RetainedAfterIsCurrent()
            || !undo && !QuickPartBodyInsertTarget.AllowsWrite(_target.Document))
        { _pureRefusal = true; throw DocumentOwnershipView.Stale(); }
        try { (undo ? _acceptedAfter ?? throw DocumentOwnershipView.Stale() : _target.Before).ValidateCurrent(); }
        catch (InvalidOperationException) { _pureRefusal = true; throw; }
    }
    public bool HasEffect(IDocumentCommandContext context) { Guard(context, false); return HasContentEffect; }
    public void Apply(IDocumentCommandContext context)
    {
        Guard(context, false);
        if (_applied) { _pureRefusal = true; throw DocumentOwnershipView.Stale(); }
        var document = _target.Document;
        document.Blocks.EnsureCapacity(Math.Max(_beforeBlocks.Length, _afterBlocks.Length)); _resources.EnsureCapacity(document);
        var blocksStarted = false;
        try
        {
            _resources.Apply(document);
            blocksStarted = true; document.Blocks.Clear(); document.Blocks.AddRange(_afterBlocks);
            _acceptedAfter ??= QuickPartBodyInsertTarget.Capture(document);
            _afterResourceUserBytes = _acceptedAfter.Read<QuickPartResourceUsers>(document, "quick-part:users")[0].EstimatedBytes;
            _afterContextBytes = ContextBytes(_acceptedAfter, document);
            _applied = true; // Accepted outcome is sealed before the bus publishes Changed.
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            if (blocksStarted) try { document.Blocks.Clear(); document.Blocks.AddRange(_beforeBlocks); } catch (Exception error) { errors.Add(error); }
            try { _resources.Revert(document); } catch (Exception error) { errors.Add(error); }
            if (errors.Count != 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return; Guard(context, true);
        var document = _target.Document; document.Blocks.EnsureCapacity(_beforeBlocks.Length);
        // Revert validates every imported owner before the first block/resource write.
        _resources.ValidateRevert(document);
        document.Blocks.Clear(); document.Blocks.AddRange(_beforeBlocks); _resources.RevertValidated(document); _applied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Guard(context, false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) { if (_applied) Guard(context, true); }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) => Guard(context, false);
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        QuickPartBodyInsertTarget.CaptureInto(capture, _target.Document);
        // Both retained graphs stay protected even while one is detached by a legitimate stage.
        foreach (var block in _beforeBlocks) capture.Block(block);
        foreach (var paragraph in _replacement) capture.Block(paragraph);
        QuickPartBodyInsertTarget.CaptureSourceTuples(capture, _beforeBlocks);
        QuickPartBodyInsertTarget.CaptureSourceTuples(capture, _replacement);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (!ReferenceEquals(context.Document, _target.Document) || !_resources.RetainedValuesAreCurrent) throw DocumentOwnershipView.Stale();
        var expected = apply ? _target.Before : _acceptedAfter ?? throw DocumentOwnershipView.Stale();
        foreach (var pair in expected.Entries)
            if (!view.Entries.TryGetValue(pair.Key, out var actual)
                || !DocumentOwnershipView.SameValues(pair.Value.Values, actual.Values)) throw DocumentOwnershipView.Stale();
    }
}
