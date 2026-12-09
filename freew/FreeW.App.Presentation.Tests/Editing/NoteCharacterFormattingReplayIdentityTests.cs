using System.Text.Json;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NoteCharacterFormattingReplayIdentityTests
{
    [Fact]
    public void BoundTypedFormattingRedoRefusalPreservesTheAvailableCanonicalCheckpoint()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Styles["CaseUnderline"] = new DocumentStyle { Id = "CaseUnderline", Name = "Case Underline",
            Type = StyleType.Character, Run = new() { Underline = true } };
        var bodySource = new Paragraph("BODY_TRAP"); document.Blocks.Add(bodySource);
        var marker = new Run("") { NoteReferenceMark = NoteReferenceMarkKind.Footnote };
        var prefix = new Run("DROP", new() { ColorHex = "#602B80" });
        var styled = new Run("TAIL", RunFormatting.Default) { StyleId = "CaseUnderline" };
        var mark = new RunFormatting { FontSizePt = 17 };
        var paragraph = new Paragraph { MarkFormatting = mark, Runs = { marker, prefix, styled } };
        var noteOwner = Footnote.FromOrderedBlocks(7, [paragraph]); document.Footnotes[7] = noteOwner;
        var story = NoteStoryOwner.Capture(document, 7, true); var address = story.ParagraphAddress(paragraph);
        using var open = new OpenDocumentEditingSession(document);
        var body = new DocumentEditingSession(); var note = new DocumentEditingSession();
        using var bodyLease = open.AttachBodyView(body);
        using var noteLease = open.AttachNoteView(note, new TextDocument(), 7, true);
        note.Commands.IsNoteBound.Should().BeTrue(); note.Commands.IsNoteBindingCurrent.Should().BeTrue();
        note.Commands.HistoryAuthority.Should().BeSameAs(body.Commands.HistoryAuthority);
        styled.Formatting.Should().BeSameAs(RunFormatting.Default);
        DocumentRunFormattingResolver.Resolve(document, paragraph, styled).Underline.Should().BeTrue();
        var originalRuns = paragraph.Runs.ToArray(); var original = Snapshot(paragraph); var bodyRaw = Snapshot(bodySource);
        var styles = document.Styles.ToArray(); var catalog = JsonSerializer.Serialize(styles);
        var initial = open.GetCommittedState(); initial.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var plan = NoteEditorPlanner.FormatLiteral(address, 4, 8, _ => RunFormatting.Default,
            CharacterStyleUpdate.Clear, "Note Reviewer", "2026-01-02T03:04:05Z");
        plan.Should().NotBeNull(); plan!.IsAvailable.Should().BeTrue(); Snapshot(paragraph).Should().Be(original);
        // Execute the actual public note plan through the note binding, never the canonical owner directly.
        plan.Execute(note.Commands, "Clear note formatting");
        var acceptedRuns = paragraph.Runs.ToArray(); var accepted = paragraph.Runs.Single(run => run.Text == "TAIL");
        accepted.StyleId.Should().BeNull(); accepted.Formatting.Should().Be(RunFormatting.Default); accepted.FormatRevision.Should().BeNull();
        DocumentRunFormattingResolver.Resolve(document, paragraph, accepted).Underline.Should().BeFalse();
        var acceptedRaw = Snapshot(paragraph); open.GetCommittedState().Identity.Should().NotBe(initial.Identity);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
        AssertOwners(); body.Commands.Undo().Should().BeTrue();
        paragraph.Runs.Should().Equal(originalRuns); Snapshot(paragraph).Should().Be(original);
        styled.StyleId.Should().Be("CaseUnderline"); styled.FormatRevision.Should().BeNull();
        open.GetCommittedState().Identity.Should().Be(initial.Identity);
        body.Commands.CanUndo.Should().BeFalse(); body.Commands.CanRedo.Should().BeTrue(); AssertOwners();

        document.Protection = new(ProtectionMode.TrackChangesOnly); document.TrackRevisions = true;
        open.RecordExternalMutation(); var checkpoint = open.GetCommittedState();
        checkpoint.Availability.Should().Be(DocumentCommittedStateAvailability.Available); checkpoint.Identity.Should().NotBeNull();
        transitions.Clear(); faults.Clear();
        Action redo = () => body.Commands.Redo(); redo.Should().Throw<InvalidOperationException>();
        paragraph.Runs.Should().Equal(originalRuns); Snapshot(paragraph).Should().Be(original);
        styled.StyleId.Should().Be("CaseUnderline"); styled.FormatRevision.Should().BeNull();
        body.Commands.CanUndo.Should().BeFalse(); body.Commands.CanRedo.Should().BeTrue(); AssertOwners();
        open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        open.GetCommittedState().Should().Be(checkpoint, "a pure replay refusal cannot invalidate the stable checkpoint identity or sequence");
        transitions.Should().BeEmpty(); faults.Should().BeEmpty();

        document.Protection = ProtectionSettings.Unprotected; document.TrackRevisions = false; open.RecordExternalMutation();
        body.Commands.Redo().Should().BeTrue(); paragraph.Runs.Should().Equal(acceptedRuns);
        paragraph.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(accepted);
        Snapshot(paragraph).Should().Be(acceptedRaw); accepted.FormatRevision.Should().BeNull("Redo must retain its originally untracked payload");
        body.Commands.CanUndo.Should().BeTrue(); body.Commands.CanRedo.Should().BeFalse(); AssertOwners();

        void AssertOwners()
        {
            open.Document.Should().BeSameAs(document); document.Blocks.Single().Should().BeSameAs(bodySource);
            Snapshot(bodySource).Should().Be(bodyRaw); document.Footnotes[7].Should().BeSameAs(noteOwner);
            story.Roots.Should().ContainSingle().Which.Should().BeSameAs(paragraph); address.IsCurrent.Should().BeTrue();
            note.Document.Blocks.Single().Should().BeSameAs(paragraph); paragraph.PlainText.Should().Be("DROPTAIL");
            paragraph.MarkFormatting.Should().BeSameAs(mark); paragraph.Runs[0].Text.Should().BeEmpty();
            paragraph.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            paragraph.Runs[0].Formatting.Should().BeSameAs(marker.Formatting);
            paragraph.Runs.Single(run => run.Text == "DROP").Formatting.Should().BeSameAs(prefix.Formatting);
            document.Styles.ToArray().Should().Equal(styles); JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
        }
    }

    private static string Snapshot(Paragraph paragraph) => JsonSerializer.Serialize(paragraph);
}
