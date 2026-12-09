using System.Text.Json;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NoteFormattingRevisionResolutionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BoundNoteReviewResolvesOnlyItsFormattingRevisionAndReplaysExactOwners(bool cell, bool accept)
    {
        using var f = Create(cell); var target = Target(f); var originalRuns = f.Paragraph.Runs.ToArray();
        var revision = f.Run.FormatRevision!; var currentFormatting = f.Run.Formatting;
        var pendingSource = Snapshot(f.Paragraph); var before = f.Open.GetCommittedState();
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = f.Open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        f.Note.Review.TryResolveRevision(target, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject)
            .Should().BeTrue();
        var resolved = Snapshot(f.Paragraph); var after = f.Open.GetCommittedState();
        after.Availability.Should().Be(DocumentCommittedStateAvailability.Available); after.Identity.Should().NotBe(before.Identity);
        AssertResolved(); f.AssertEnvelope(); f.Note.Review.ListRevisions().Should().BeEmpty();
        f.Body.Commands.CanUndo.Should().BeTrue(); f.Body.Commands.CanRedo.Should().BeFalse();
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();

        f.Body.Commands.Undo().Should().BeTrue();
        f.Paragraph.Runs.Should().Equal(originalRuns); f.Run.FormatRevision.Should().BeSameAs(revision);
        f.Run.StyleId.Should().Be("CurrentNote"); f.Run.Formatting.Should().BeSameAs(currentFormatting);
        Snapshot(f.Paragraph).Should().Be(pendingSource); f.Open.GetCommittedState().Identity.Should().Be(before.Identity);
        f.Note.Review.ListRevisions().Should().ContainSingle().Which.Run.Should().BeSameAs(f.Run);
        f.Body.Commands.CanUndo.Should().BeFalse(); f.Body.Commands.CanRedo.Should().BeTrue(); f.AssertEnvelope();
        f.Body.Commands.Redo().Should().BeTrue(); AssertResolved(); Snapshot(f.Paragraph).Should().Be(resolved);
        f.Open.GetCommittedState().Identity.Should().Be(after.Identity); f.Note.Review.ListRevisions().Should().BeEmpty(); f.AssertEnvelope();
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        f.Body.Commands.CanRedo.Should().BeFalse(); faults.Should().BeEmpty();

        void AssertResolved()
        {
            f.Paragraph.Runs.Should().Equal(originalRuns); f.Paragraph.Runs[2].Should().BeSameAs(f.Run);
            f.Run.FormatRevision.Should().BeNull();
            f.Run.StyleId.Should().Be(accept ? "CurrentNote" : "PriorNote");
            f.Run.Formatting.Should().Be(accept ? currentFormatting : revision.PreviousFormatting);
            f.Run.Revision.Should().Be(RevisionKind.None); f.Paragraph.PlainText.Should().Be("DROPTAIL");
        }
    }

    [Theory]
    [InlineData("note")]
    [InlineData("paragraph")]
    public void ARevisionTargetCannotAdoptAnEqualReplacementNoteOrParagraph(string change)
    {
        using var f = Create(cell: false); var target = Target(f); var originalRevision = f.Run.FormatRevision;
        var replacement = DocumentModelCloner.CloneParagraph(f.Paragraph, RevisionClonePolicy.Preserve);
        if (change == "note") f.Document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [replacement]);
        if (change == "paragraph")
        {
            // Replace through the actual ordered-story publication command, not the Content alias.
            var owner = NoteStoryOwner.Capture(f.Document, 7, true);
            f.Body.Commands.Execute(new NoteStoryEditCommand(owner.PrepareSplice(owner.RootContainer(), 0, 1, [replacement])));
        }
        f.Open.RecordExternalMutation();
        var before = f.Open.GetCommittedState(); var old = Snapshot(f.Paragraph); var current = Snapshot(replacement);
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        var undo = f.Body.Commands.CanUndo; var redo = f.Body.Commands.CanRedo;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = f.Open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        f.Note.Review.TryResolveRevision(target, RevisionResolutionAction.Reject).Should().BeFalse();
        Snapshot(f.Paragraph).Should().Be(old); Snapshot(replacement).Should().Be(current);
        f.Run.FormatRevision.Should().BeSameAs(originalRevision); replacement.Runs[2].StyleId.Should().Be("CurrentNote");
        replacement.Runs[2].FormatRevision.Should().NotBeNull(); f.Open.GetCommittedState().Should().Be(before);
        f.Body.Commands.CanUndo.Should().Be(undo); f.Body.Commands.CanRedo.Should().Be(redo);
        transitions.Should().BeEmpty(); faults.Should().BeEmpty(); f.AssertDormant();
    }

    [Theory]
    [InlineData("content-lock")]
    [InlineData("read-only")]
    [InlineData("required-tracking")]
    public void APreviouslyCapturedReviewTargetRefusesLateLocksOrProtectionWithoutPublication(string change)
    {
        using var f = Create(cell: true); var target = Target(f); var revision = f.Run.FormatRevision;
        if (change == "content-lock")
        {
            f.Run.Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
            f.Owner.Roots.Should().Equal(f.Roots); f.Owner.ParagraphAddress(f.Paragraph).IsCurrent.Should().BeTrue();
            f.Note.Commands.IsNoteBindingCurrent.Should().BeTrue();
            f.Run.Control.LockMode.Should().Be(ContentControlLockMode.ContentLocked); f.Run.FormatRevision.Should().BeSameAs(revision);
        }
        else f.Document.Protection = new(change == "read-only" ? ProtectionMode.ReadOnly : ProtectionMode.TrackChangesOnly);
        f.Open.RecordExternalMutation();
        var before = f.Open.GetCommittedState(); var raw = Snapshot(f.Paragraph);
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = f.Open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        f.Note.Review.TryResolveRevision(target, RevisionResolutionAction.Reject).Should().BeFalse();
        Snapshot(f.Paragraph).Should().Be(raw); f.Run.FormatRevision.Should().BeSameAs(revision);
        f.Run.StyleId.Should().Be("CurrentNote"); f.Run.Formatting.Italic.Should().BeFalse();
        f.Open.GetCommittedState().Should().Be(before); transitions.Should().BeEmpty(); faults.Should().BeEmpty();
        f.Body.Commands.CanUndo.Should().BeFalse(); f.Body.Commands.CanRedo.Should().BeFalse(); f.AssertEnvelope();
    }

    [Fact]
    public void AcceptedResolutionCannotRedoUnderLaterRequiredTrackingAndKeepsThePendingCheckpoint()
    {
        using var f = Create(cell: true); var target = Target(f); var pendingRevision = f.Run.FormatRevision;
        var pendingSource = Snapshot(f.Paragraph); var pendingRuns = f.Paragraph.Runs.ToArray();
        f.Note.Review.TryResolveRevision(target, RevisionResolutionAction.Reject).Should().BeTrue();
        var acceptedSource = Snapshot(f.Paragraph); f.Run.FormatRevision.Should().BeNull();
        f.Run.StyleId.Should().Be("PriorNote");
        f.Body.Commands.Undo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(pendingSource);
        f.Run.FormatRevision.Should().BeSameAs(pendingRevision);
        f.Body.Commands.CanUndo.Should().BeFalse(); f.Body.Commands.CanRedo.Should().BeTrue();
        f.Document.Protection = new(ProtectionMode.TrackChangesOnly); f.Document.TrackRevisions = true;
        f.Open.RecordExternalMutation(); var before = f.Open.GetCommittedState();
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available); before.Identity.Should().NotBeNull();
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = f.Open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        Action redo = () => f.Body.Commands.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Paragraph.Runs.Should().Equal(pendingRuns); Snapshot(f.Paragraph).Should().Be(pendingSource);
        f.Run.FormatRevision.Should().BeSameAs(pendingRevision); f.Run.StyleId.Should().Be("CurrentNote");
        f.Open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        f.Open.GetCommittedState().Should().Be(before);
        f.Body.Commands.CanUndo.Should().BeFalse(); f.Body.Commands.CanRedo.Should().BeTrue();
        transitions.Should().BeEmpty(); faults.Should().BeEmpty(); f.AssertEnvelope();
        f.Document.Protection = ProtectionSettings.Unprotected; f.Document.TrackRevisions = false; f.Open.RecordExternalMutation();
        f.Body.Commands.Redo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(acceptedSource);
        f.Run.FormatRevision.Should().BeNull(); f.Run.StyleId.Should().Be("PriorNote"); f.AssertEnvelope();
    }

    [Fact]
    public void AcceptedResolutionCannotUndoIntoAnEqualReplacementNoteAndParagraph()
    {
        using var f = Create(cell: false); var target = Target(f);
        f.Note.Review.TryResolveRevision(target, RevisionResolutionAction.Reject).Should().BeTrue();
        f.Run.FormatRevision.Should().BeNull(); f.Run.StyleId.Should().Be("PriorNote");
        var oldRuns = f.Paragraph.Runs.ToArray(); var oldSource = Snapshot(f.Paragraph);
        var replacement = DocumentModelCloner.CloneParagraph(f.Paragraph, RevisionClonePolicy.Preserve);
        Snapshot(replacement).Should().Be(oldSource); replacement.Should().NotBeSameAs(f.Paragraph);
        var replacementRuns = replacement.Runs.ToArray();
        var replacementNote = Footnote.FromOrderedBlocks(7, [replacement]);
        f.Document.Footnotes[7] = replacementNote; f.Open.RecordExternalMutation();
        var before = f.Open.GetCommittedState();
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available); before.Identity.Should().NotBeNull();
        f.Body.Commands.CanUndo.Should().BeTrue(); f.Body.Commands.CanRedo.Should().BeFalse();
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = f.Open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        Action undo = () => f.Body.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();
        f.Document.Footnotes[7].Should().BeSameAs(replacementNote);
        f.Paragraph.Runs.Should().Equal(oldRuns); replacement.Runs.Should().Equal(replacementRuns);
        Snapshot(f.Paragraph).Should().Be(oldSource); Snapshot(replacement).Should().Be(oldSource);
        f.Run.FormatRevision.Should().BeNull(); replacement.Runs[2].FormatRevision.Should().BeNull();
        f.Run.StyleId.Should().Be("PriorNote"); replacement.Runs[2].StyleId.Should().Be("PriorNote");
        f.Open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        f.Open.GetCommittedState().Should().Be(before);
        f.Body.Commands.CanUndo.Should().BeTrue(); f.Body.Commands.CanRedo.Should().BeFalse();
        transitions.Should().BeEmpty(); faults.Should().BeEmpty(); f.AssertDormant();
    }

    private static RevisionTargetDecision Target(Fixture f)
    {
        f.Note.Commands.IsNoteBound.Should().BeTrue(); f.Note.Commands.IsNoteBindingCurrent.Should().BeTrue();
        f.Note.Commands.HistoryAuthority.Should().BeSameAs(f.Body.Commands.HistoryAuthority);
        var entry = f.Note.Review.ListRevisions().Should().ContainSingle().Which;
        entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Target.Should().Be(RevisionEntryTarget.Run);
        entry.Paragraph.Should().BeSameAs(f.Paragraph); entry.Run.Should().BeSameAs(f.Run);
        f.Run.StyleId.Should().Be("CurrentNote"); f.Run.FormatRevision.Should().NotBeNull();
        f.Run.FormatRevision!.PreviousStyleId.Should().Be("PriorNote"); f.Run.FormatRevision.PreviousFormatting.Italic.Should().BeTrue();
        RevisionList.Enumerate(f.Document).Should().HaveCount(2, "the dormant BODY revision is a canonical ordinal trap");
        f.AssertEnvelope();
        var target = f.Note.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        target!.Entry.Run.Should().BeSameAs(f.Run); return target;
    }

    private static string Snapshot(Paragraph paragraph) => JsonSerializer.Serialize(paragraph);
    private sealed class Fixture : IDisposable
    {
        public required TextDocument Document { get; init; }
        public required Paragraph BodyParagraph { get; init; }
        public required Paragraph Paragraph { get; init; }
        public required Run Run { get; init; }
        public required TableCell? Cell { get; init; }
        public required NoteStoryOwner Owner { get; init; }
        public required Block[] Roots { get; init; }
        public required OpenDocumentEditingSession Open { get; init; }
        public required DocumentEditingSession Body { get; init; }
        public required DocumentEditingSession Note { get; init; }
        public required DocumentEditingViewLease BodyLease { get; init; }
        public required DocumentEditingViewLease NoteLease { get; init; }
        public required string BodySource { get; init; }
        public required string Catalog { get; init; }
        public required KeyValuePair<string, DocumentStyle>[] Styles { get; init; }
        public required Run Marker { get; init; }
        public required Run Prefix { get; init; }
        public required RunFormatting Mark { get; init; }
        public void AssertDormant()
        {
            Document.Blocks.Single().Should().BeSameAs(BodyParagraph); Snapshot(BodyParagraph).Should().Be(BodySource);
            JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(Catalog); Document.Styles.ToArray().Should().Equal(Styles);
            Open.Document.Should().BeSameAs(Document); Body.Document.Should().BeSameAs(Document);
        }
        public void AssertEnvelope()
        {
            AssertDormant(); Owner.Roots.Should().Equal(Roots); Owner.ParagraphAddress(Paragraph).IsCurrent.Should().BeTrue();
            Paragraph.Runs[0].Should().BeSameAs(Marker); Marker.NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            Marker.Text.Should().BeEmpty(); Marker.StyleId.Should().Be("MarkerCharacter");
            Paragraph.Runs[1].Should().BeSameAs(Prefix); Prefix.Text.Should().Be("DROP"); Prefix.Formatting.ColorHex.Should().Be("#602B80");
            Paragraph.MarkFormatting.Should().BeSameAs(Mark); Paragraph.PlainText.Should().Be("DROPTAIL");
            if (Cell is not null)
            {
                Owner.ParagraphAddress(Paragraph).Container.Cell.Should().BeSameAs(Cell);
                Cell.Paragraphs.Single().Should().BeSameAs(Paragraph);
            }
        }
        public void Dispose() { NoteLease.Dispose(); BodyLease.Dispose(); Open.Dispose(); }
    }

    private static Fixture Create(bool cell)
    {
        const string date = "2026-01-02T03:04:05Z";
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        foreach (var id in new[] { "CurrentNote", "PriorNote", "BodyStyle", "MarkerCharacter" })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Character,
                Run = new() { Underline = id == "PriorNote" } };
        var body = new Paragraph { Runs = { new Run("BODY_TRAP", new() { Bold = true })
            { StyleId = "BodyStyle", FormatRevision = new(new() { FontSizePt = 9 }, "Body Reviewer", date) } } };
        document.Blocks.Add(body);
        var marker = new Run("") { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "MarkerCharacter" };
        var prefix = new Run("DROP", new() { ColorHex = "#602B80" }); var mark = new RunFormatting { FontSizePt = 17 };
        var run = new Run("TAIL", new() { Bold = true, ColorHex = "#235F91" }) { StyleId = "CurrentNote",
            FormatRevision = new(new() { Italic = true, ColorHex = "#602B80" }, "Note Reviewer", date) { PreviousStyleId = "PriorNote" } };
        var paragraph = new Paragraph { MarkFormatting = mark, Runs = { marker, prefix, run } };
        TableCell? targetCell = null; Block root = paragraph;
        if (cell)
        {
            var table = Table.Create(1, 1); targetCell = table.Rows[0].Cells[0]; targetCell.Paragraphs.Clear(); targetCell.Paragraphs.Add(paragraph); root = table;
        }
        document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [root]);
        var owner = NoteStoryOwner.Capture(document, 7, true); var open = new OpenDocumentEditingSession(document);
        var bodyView = new DocumentEditingSession(); var noteView = new DocumentEditingSession();
        var bodyLease = open.AttachBodyView(bodyView); var noteLease = open.AttachNoteView(noteView, new TextDocument(), 7, true);
        return new() { Document = document, BodyParagraph = body, Paragraph = paragraph, Run = run, Cell = targetCell,
            Owner = owner, Roots = owner.Roots.ToArray(), Open = open, Body = bodyView, Note = noteView,
            BodyLease = bodyLease, NoteLease = noteLease, BodySource = Snapshot(body), Catalog = JsonSerializer.Serialize(document.Styles.ToArray()),
            Styles = document.Styles.ToArray(), Marker = marker, Prefix = prefix, Mark = mark };
    }
}
