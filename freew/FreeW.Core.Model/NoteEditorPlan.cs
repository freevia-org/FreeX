namespace FreeW.Core.Model;

// Only the typed Presentation adapter uses this port. The source certificate comes from the
// actual bus-applied children, never from a manually constructed composite or model similarity.
internal interface INotePlanPostCommand : IDocumentCommand, INoteOwnedCommand
{
    void ValidatePlanAdmission(NoteEditorPlan plan);
    void BindAppliedPlan(NoteEditorPlan plan, IDocumentCommand actualAppliedSource);
}

public sealed class NoteEditorPlan
{
    private readonly NoteStoryOwner _owner;
    private readonly IDocumentCommand[] _commands;
    internal IReadOnlyList<IDocumentCommand> AdmittedCommands => Array.AsReadOnly(_commands);
    public Paragraph CaretParagraph { get; }
    public int CaretSourceOffset { get; }
    public bool CaretAtParagraphStart { get; }
    internal NoteEditorPlan(NoteStoryOwner owner, IEnumerable<IDocumentCommand> commands, Paragraph paragraph, int offset, bool atStart = false)
    { _owner = owner; _commands = commands.ToArray(); CaretParagraph = paragraph; CaretSourceOffset = offset; CaretAtParagraphStart = atStart; }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    public bool IsAvailable
    {
        get { try { Validate(); return true; } catch (InvalidOperationException) { return false; } }
    }
    private void Validate()
    {
        var context = new Context(_owner.Document);
        foreach (var command in _commands)
        {
            if (command is IDocumentCommandOwnershipPreflight ownership) ownership.ValidateApplyOwnership(context);
            if (command is IDocumentCommandAvailabilityPreflight availability) availability.ValidateApplyAvailability(context);
        }
    }
    public void Execute(DocumentCommandBus bus, string label)
    {
        ArgumentNullException.ThrowIfNull(bus); Validate();
        using var scope = bus.BeginCommandScope();
        try
        {
            foreach (var command in _commands) bus.Execute(command);
            scope.Commit(label);
        }
        catch (Exception failure)
        {
            var errors = scope.IsCompleted ? Array.Empty<Exception>() : scope.Rollback();
            if (errors.Count > 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }

    internal void ExecuteWithPostPlanCommand(DocumentCommandBus bus, string label, INotePlanPostCommand postCommand)
    {
        ArgumentNullException.ThrowIfNull(bus); ArgumentNullException.ThrowIfNull(postCommand); Validate();
        if (!ReferenceEquals(postCommand.Owner.Document, _owner.Document) || !ReferenceEquals(postCommand.Owner.Note, _owner.Note))
            throw _owner.Error("The post-plan edit belongs to another note owner.");
        postCommand.ValidatePlanAdmission(this);
        using var outer = bus.BeginCommandScope();
        try
        {
            var applied = false;
            using (var source = bus.BeginCommandScope())
            {
                try
                {
                    foreach (var command in _commands) bus.Execute(command);
                    applied = source.Commit(label, actual =>
                    { postCommand.BindAppliedPlan(this, actual); return actual; });
                }
                catch (Exception failure)
                {
                    var errors = source.IsCompleted ? Array.Empty<Exception>() : source.Rollback();
                    if (errors.Count > 0) throw new AggregateException(new[] { failure }.Concat(errors));
                    throw;
                }
            }
            if (applied) bus.Execute(postCommand);
            outer.Commit(label);
        }
        catch (Exception failure)
        {
            var errors = outer.IsCompleted ? Array.Empty<Exception>() : outer.Rollback();
            if (errors.Count > 0) throw new AggregateException(new[] { failure }.Concat(errors));
            throw;
        }
    }
}

public static class NoteEditorPlanner
{
    public static NoteEditorPlan? Literal(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end, string text, RunFormatting? formatting = null)
    {
        if (address.Owner.Document.TrackRevisions) return null;
        var command = NoteLiteralEditPlanner.Prepare(address, start, end, text, formatting);
        if (command is null || !NoteLiteralEditPlanner.TryOffset(address.Paragraph, start, out var from)) return null;
        return new(address.Owner, [command], address.Paragraph, from + text.Length);
    }
    public static NoteEditorPlan? NamedStyleLiteral(NoteParagraphAddress address, NoteTextPoint point,
        string text, RunFormatting formatting, string styleId, out NamedStyleTextInputCommand? command)
    {
        command = NamedStyleTextInputCommand.ForNote(address, point, text, formatting, styleId);
        return command is null ? null : new(address.Owner, [command], address.Paragraph,
            command.PlannedCaretOffset);
    }

    public static NoteEditorPlan? LiteralRuns(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        IReadOnlyList<NoteLiteralFragment> fragments)
    {
        if (address.Owner.Document.TrackRevisions) return null;
        var command = NoteLiteralEditPlanner.PrepareRichLiteralRuns(address, start, end, fragments);
        if (command is null || !NoteLiteralEditPlanner.TryOffset(address.Paragraph, start, out var from)) return null;
        return new(address.Owner, [command], address.Paragraph, from + fragments.Sum(fragment => fragment.Text.Length));
    }
    public static NoteEditorPlan? TrackedLiteral(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        string text, string author, string? dateXml, RunFormatting? formatting = null, bool advancePastKeptText = false)
    {
        var command = NoteLiteralEditPlanner.PrepareTracked(address, start, end, text, author, dateXml, formatting, advancePastKeptText);
        return command is null ? null : new(address.Owner, [command], address.Paragraph, command.AfterPlan.CaretOffset);
    }
    public static NoteEditorPlan? TrackedLiteralRuns(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        IReadOnlyList<NoteLiteralFragment> fragments, string author, string? dateXml)
    {
        var command = NoteLiteralEditPlanner.PrepareTrackedLiteralRuns(address, start, end, fragments, author, dateXml);
        return command is null ? null : new(address.Owner, [command], address.Paragraph, command.AfterPlan.CaretOffset);
    }
    public static NoteEditorPlan? FormatLiteral(NoteParagraphAddress address, int from, int to, Func<RunFormatting, RunFormatting> transform)
    {
        var command = NoteLiteralEditPlanner.PrepareFormatting(address, from, to, transform);
        return command is null ? null : new(address.Owner, [command], address.Paragraph, to);
    }
    public static NoteEditorPlan? FormatLiteral(NoteParagraphAddress address, int from, int to,
        Func<RunFormatting, RunFormatting> transform, CharacterStyleUpdate styleUpdate,
        string? revisionAuthor = null, string? revisionDateXml = null)
    {
        var command = NoteLiteralEditPlanner.PrepareFormatting(address, from, to, transform, styleUpdate,
            revisionAuthor, revisionDateXml);
        return command is null ? null : new(address.Owner, [command], address.Paragraph, to);
    }
    public static NoteEditorPlan? Split(NoteParagraphAddress address, NoteTextPoint point, string? nextStyle = null)
    {
        address.Validate(); var source = address.Paragraph;
        if (!CanChangeBoundary(address.Owner, source) || source.Runs.Any(run => run.Control is not null)
            || !NoteLiteralEditPlanner.TryOffset(source, point, out _)) return null;
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, point.RunIndex, point.Offset, point.AfterAtomic);
        if (split is null) return null;
        var right = split[1]; if (nextStyle is not null) right.StyleId = nextStyle;
        var leftPlan = new StoryParagraphRunEditPlan(split[0].Runs.ToArray(), split[0].BookmarkBoundaries.ToArray(), 0, 0, 0);
        var runEdit = new NoteParagraphRunEditCommand(address, leftPlan, source.Runs);
        var blocks = address.Owner.ContainerBlocks(address.Container);
        var index = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)source);
        var insertion = new NoteStoryEditCommand(address.Owner.PrepareSplice(address.Container, index + 1, 0, [right]));
        var plan = new NoteEditorPlan(address.Owner, [runEdit, insertion], right, 0, atStart: true);
        return plan.IsAvailable ? plan : null;
    }
    public static NoteEditorPlan? Join(NoteParagraphAddress earlier, NoteParagraphAddress later)
    {
        earlier.Validate(); later.Validate(); var owner = earlier.Owner; var first = earlier.Paragraph; var second = later.Paragraph;
        if (!ReferenceEquals(owner.Note, later.Owner.Note) || !SameContainer(earlier.Container, later.Container)
            || !CanChangeBoundary(owner, first) || !CanChangeBoundary(owner, second)
            || !ReferenceEquals(first.BlockContentControl, second.BlockContentControl)
            || !ReferenceEquals(first.BlockCustomXml, second.BlockCustomXml)
            || first.MarkFormatting != second.MarkFormatting || first.Runs.Concat(second.Runs).Any(run => run.Control is not null)) return null;
        var blocks = owner.ContainerBlocks(earlier.Container); var index = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)first);
        if (index < 0 || index + 1 >= blocks.Count || !ReferenceEquals(blocks[index + 1], second)) return null;
        var offset = first.PlainText.Length;
        var runs = first.Runs.Concat(second.Runs).Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)).ToArray();
        var edit = new NoteParagraphRunEditCommand(earlier, new(runs, [], 0, 0, offset), first.Runs.Concat(second.Runs));
        var removal = new NoteStoryEditCommand(owner.PrepareSplice(earlier.Container, index + 1, 1, []));
        var plan = new NoteEditorPlan(owner, [edit, removal], first, offset); return plan.IsAvailable ? plan : null;
    }
    public static NoteEditorPlan? PasteLines(NoteParagraphAddress address, NoteTextPoint start, NoteTextPoint end,
        IReadOnlyList<string> lines, RunFormatting? formatting = null, string? nextStyle = null)
    {
        if (lines.Count == 0) return null;
        if (lines.Count == 1) return Literal(address, start, end, lines[0], formatting);
        address.Validate(); var source = address.Paragraph;
        if (!CanChangeBoundary(address.Owner, source) || source.Runs.Any(run => run.Control is not null)
            || !NoteLiteralEditPlanner.TryOffset(source, start, out var from)) return null;
        var edited = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        if (start != end)
        {
            var deletion = NoteLiteralEditPlanner.Prepare(address, start, end, "");
            if (deletion is null) return null;
            deletion.AfterPlan.ApplyTo(edited);
        }
        var zeroBefore = 0; var raw = 0;
        for (var runIndex = 0; runIndex < source.Runs.Count; runIndex++)
        {
            var run = source.Runs[runIndex];
            if (raw == from && run.Text.Length == 0 && (runIndex < start.RunIndex || runIndex == start.RunIndex && start.AfterAtomic)) zeroBefore++;
            raw += run.Text.Length;
        }
        var cut = start == end && edited.Runs.Count > start.RunIndex
            ? new NoteTextPoint(edited.Runs[start.RunIndex], start.RunIndex, start.Offset, start.AfterAtomic)
            : PointAt(edited, from, zeroBefore);
        if (cut is null) return null;
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(edited, cut.Value.RunIndex, cut.Value.Offset, cut.Value.AfterAtomic);
        if (split is null) return null;
        var first = split[0]; var last = split[1]; if (nextStyle is not null) last.StyleId = nextStyle;
        var prototype = start.SourceRun is { } prototypeRun && !StoryParagraphRunEditPlanner.IsAtomic(prototypeRun) ? prototypeRun : null;
        Run NewText(string text) => new(text, formatting ?? prototype?.Formatting ?? ParagraphMarkFormatting.GetRawSeed(source));
        if (lines[0].Length > 0) first.Runs.Add(NewText(lines[0]));
        var inserted = new List<Block>();
        foreach (var line in lines.Skip(1).SkipLast(1))
        {
            var middle = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            middle.Runs.Clear(); if (line.Length > 0) middle.Runs.Add(NewText(line)); inserted.Add(middle);
        }
        if (lines[^1].Length > 0) last.Runs.Insert(0, NewText(lines[^1])); inserted.Add(last);
        var edit = new NoteParagraphRunEditCommand(address, new(first.Runs.ToArray(), [], 0, 0, 0), source.Runs);
        var blocks = address.Owner.ContainerBlocks(address.Container);
        var index = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)source);
        var splice = new NoteStoryEditCommand(address.Owner.PrepareSplice(address.Container, index + 1, 0, inserted));
        var plan = new NoteEditorPlan(address.Owner, [edit, splice], last, lines[^1].Length, atStart: lines[^1].Length == 0);
        return plan.IsAvailable ? plan : null;
    }
    private static NoteTextPoint? PointAt(Paragraph p, int offset, int zeroBefore)
    {
        if (p.Runs.Count == 0) return new(null, 0, 0);
        var start = 0;
        for (var index = 0; index < p.Runs.Count; index++)
        {
            var run = p.Runs[index]; var end = start + run.Text.Length;
            if (offset == start && run.Text.Length == 0 && zeroBefore > 0) { zeroBefore--; start = end; continue; }
            if (!StoryParagraphRunEditPlanner.IsAtomic(run) && offset >= start && offset <= end)
                return new(run, index, offset - start);
            if (offset == start) return new(run, index, 0);
            if (offset == end) return new(run, index, run.Text.Length, true);
            start = end;
        }
        var last = p.Runs[^1];
        return offset == start && zeroBefore == 0 ? new(last, p.Runs.Count - 1, last.Text.Length, StoryParagraphRunEditPlanner.IsAtomic(last)) : null;
    }
    private static bool SameContainer(NoteContainerAddress a, NoteContainerAddress b) => ReferenceEquals(a.Cell, b.Cell)
        && ReferenceEquals(a.Owner.Note, b.Owner.Note);
    private static bool CanChangeBoundary(NoteStoryOwner owner, Paragraph p) => !owner.Document.TrackRevisions
        && p.SectionBreak is null && p.DropCap is null && p.Frame is null && p.LegacyTextBoxFrame is null && p.ParagraphFormatRevision is null && p.MarkRevision == RevisionKind.None
        && p.BookmarkNames.Count == 0 && p.BookmarkBoundaries.Count == 0
        && p.SpanningFieldStart is null && p.SpanningFieldOwner is null && !p.EndsSpanningField
        && p.Runs.All(run => run.Revision == RevisionKind.None && run.MoveRevisionId is null);
}
