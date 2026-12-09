using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class NoteCharacterFormattingPolicyTests
{
    private const string Author = "Note Reviewer", Date = "2026-01-02T03:04:05Z";

    [Theory]
    [InlineData("legacy", true, false, false, false)]
    [InlineData("ordered", true, true, false, false)]
    [InlineData("cell", false, true, true, false)]
    [InlineData("cell", true, false, true, true)]
    [InlineData("ordered", false, false, false, false)]
    public void LiteralClearKeepsPhysicalOwnersAndRecordsCompletePriorFormatting(
        string location, bool styled, bool track, bool suppress, bool required)
    {
        var f = Create(location, styled); var original = f.Paragraph.Runs.ToArray();
        f.Document.TrackRevisions = track; f.Document.DoNotTrackFormatting = suppress;
        if (required) f.Document.Protection = new(ProtectionMode.TrackChangesOnly);
        var policy = f.Document.Protection; var before = Snapshot(f.Paragraph);
        var styles = f.Document.Styles.ToArray(); var mark = f.Paragraph.MarkFormatting;
        var command = Prepare(f); command.Should().NotBeNull();
        Snapshot(f.Paragraph).Should().Be(before, "preparation cannot mutate a canonical note");
        command!.MutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        f.View.Execute(command);
        var accepted = f.Paragraph.Runs.Single(run => run.Text == "TAIL");
        accepted.StyleId.Should().BeNull(); accepted.Formatting.Should().Be(RunFormatting.Default);
        var shouldTrack = required || track && !suppress;
        if (shouldTrack)
        {
            accepted.FormatRevision.Should().NotBeNull();
            accepted.FormatRevision!.PreviousStyleId.Should().Be(styled ? "CaseUnderline" : null);
            accepted.FormatRevision.PreviousFormatting.Should().Be(original[2].Formatting);
            accepted.FormatRevision.Author.Should().Be(Author); accepted.FormatRevision.DateXml.Should().Be(Date);
        }
        else accepted.FormatRevision.Should().BeNull();
        var admitted = f.Paragraph.Runs.ToArray(); var after = Snapshot(f.Paragraph);
        AssertEnvelope(); f.Owner.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(original); Snapshot(f.Paragraph).Should().Be(before);
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeTrue(); AssertEnvelope();
        f.Owner.Redo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(admitted); Snapshot(f.Paragraph).Should().Be(after);
        f.Paragraph.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(accepted); AssertEnvelope();
        if (shouldTrack && !required)
        {
            var entry = RevisionList.Enumerate(f.Document).Should().ContainSingle().Which;
            entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(accepted);
            RevisionResolutionCoordinator.Reject(f.Owner, f.Document, entry).Should().BeTrue();
            Snapshot(f.Paragraph).Should().Be(before); AssertEnvelope();
            f.Owner.Undo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(after);
            accepted.FormatRevision.Should().NotBeNull(); f.Owner.Redo().Should().BeTrue();
            Snapshot(f.Paragraph).Should().Be(before); RevisionList.Enumerate(f.Document).Should().BeEmpty();
        }

        void AssertEnvelope()
        {
            f.Address.IsCurrent.Should().BeTrue(); f.Document.Blocks[0].Should().BeSameAs(f.Body);
            f.Body.PlainText.Should().Be("BODY"); f.Paragraph.PlainText.Should().Be("DROPTAIL");
            f.Paragraph.MarkFormatting.Should().BeSameAs(mark);
            f.Paragraph.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            f.Paragraph.Runs[0].Text.Should().BeEmpty(); f.Paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter");
            f.Paragraph.Runs[0].Formatting.Should().BeSameAs(original[0].Formatting);
            f.Paragraph.Runs.Single(run => run.Text == "DROP").Formatting.Should().BeSameAs(original[1].Formatting);
            f.Document.Styles.ToArray().Should().Equal(styles); f.Document.Protection.Should().BeSameAs(policy);
            f.Document.TrackRevisions.Should().Be(track); f.Document.DoNotTrackFormatting.Should().Be(suppress);
            if (f.Cell is not null) f.Cell.Paragraphs.Single().Should().BeSameAs(f.Paragraph);
            f.Other.PlainText.Should().Be("OTHER_NOTE");
        }
    }

    [Theory]
    [InlineData("equal-owner")]
    [InlineData("content-lock")]
    public void PreparedFormattingCannotBorrowAReplacementOwnerOrLateLockedContent(string change)
    {
        var f = Create("legacy", true); var command = Prepare(f); command.Should().NotBeNull();
        if (change == "equal-owner")
            f.Document.Footnotes[7] = new Footnote(7) { Content = { new Paragraph("DROPTAIL") } };
        else f.Paragraph.Runs[2].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var before = Snapshot(f.Paragraph);
        Action apply = () => f.View.Execute(command!); apply.Should().Throw<InvalidOperationException>();
        Snapshot(f.Paragraph).Should().Be(before); f.Paragraph.Runs[2].StyleId.Should().Be("CaseUnderline");
        f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeFalse(); f.Body.PlainText.Should().Be("BODY");
    }

    [Fact]
    public void FormattingCannotBorrowFormFieldAuthorityFromAnEditableControl()
    {
        var f = Create("cell", true);
        f.Paragraph.Runs[2].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ControlLocked);
        f.Document.Protection = new(ProtectionMode.FillingForms);
        var before = Snapshot(f.Paragraph); Prepare(f).Should().BeNull();
        Snapshot(f.Paragraph).Should().Be(before); f.Owner.CanUndo.Should().BeFalse();
        f.Paragraph.Runs[2].StyleId.Should().Be("CaseUnderline");
    }

    [Fact]
    public void NewlyInsertedLiteralKeepsInsertionMetadataWhileFormattingTracksItsPriorStyle()
    {
        var f = Create("ordered", true); f.Document.TrackRevisions = true;
        var source = f.Paragraph.Runs[2]; source.Revision = RevisionKind.Inserted;
        source.RevisionAuthor = "Insertion Reviewer"; source.RevisionDateXml = "2026-01-01T01:02:03Z";
        var original = f.Paragraph.Runs.ToArray(); var before = Snapshot(f.Paragraph);
        var command = Prepare(f); command.Should().NotBeNull(); f.View.Execute(command!);
        var accepted = f.Paragraph.Runs.Single(run => run.Text == "TAIL");
        accepted.StyleId.Should().BeNull(); accepted.Formatting.Should().Be(RunFormatting.Default);
        accepted.Revision.Should().Be(RevisionKind.Inserted); accepted.RevisionAuthor.Should().Be("Insertion Reviewer");
        accepted.RevisionDateXml.Should().Be("2026-01-01T01:02:03Z"); accepted.NestedRevision.Should().BeNull();
        accepted.FormatRevision.Should().NotBeNull(); accepted.FormatRevision!.PreviousStyleId.Should().Be("CaseUnderline");
        accepted.FormatRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
        accepted.FormatRevision.Author.Should().Be(Author); accepted.FormatRevision.DateXml.Should().Be(Date);
        var after = Snapshot(f.Paragraph); source.StyleId.Should().Be("CaseUnderline"); source.FormatRevision.Should().BeNull();
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(original); Snapshot(f.Paragraph).Should().Be(before);
        f.Owner.Redo().Should().BeTrue(); f.Paragraph.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(accepted);
        Snapshot(f.Paragraph).Should().Be(after); f.Body.PlainText.Should().Be("BODY");
    }

    [Fact]
    public void AcceptedUntrackedFormattingCannotRedoUnderLaterRequiredTracking()
    {
        var f = Create("ordered", true); var original = f.Paragraph.Runs.ToArray();
        var command = Prepare(f); command.Should().NotBeNull(); f.View.Execute(command!);
        var accepted = f.Paragraph.Runs.Single(run => run.Text == "TAIL"); accepted.FormatRevision.Should().BeNull();
        f.Owner.Undo().Should().BeTrue();
        f.Document.Protection = new(ProtectionMode.TrackChangesOnly); f.Document.TrackRevisions = true;
        Action redo = () => f.Owner.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Paragraph.Runs.Should().Equal(original); f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeTrue();
        f.Document.Protection = ProtectionSettings.Unprotected; f.Owner.Redo().Should().BeTrue();
        f.Paragraph.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(accepted);
        accepted.StyleId.Should().BeNull(); accepted.FormatRevision.Should().BeNull("history replays accepted data");
    }

    private static NoteParagraphRunEditCommand? Prepare(Fixture f) => NoteLiteralEditPlanner.PrepareFormatting(
        f.Address, 4, 8, _ => RunFormatting.Default, CharacterStyleUpdate.Clear, Author, Date);
    private static string Snapshot(Paragraph paragraph) => JsonSerializer.Serialize(paragraph);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Fixture(TextDocument Document, Paragraph Body, Paragraph Paragraph, Paragraph Other,
        TableCell? Cell, NoteParagraphAddress Address, DocumentCommandBus Owner, DocumentCommandBus View);
    private static Fixture Create(string location, bool styled)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var body = new Paragraph("BODY"); document.Blocks.Add(body);
        document.Styles["CaseUnderline"] = new DocumentStyle { Id = "CaseUnderline", Name = "Case Underline",
            Type = StyleType.Character, Run = new() { Underline = true } };
        document.Styles["MarkerCharacter"] = new DocumentStyle { Id = "MarkerCharacter", Name = "Marker Character", Type = StyleType.Character };
        var paragraph = new Paragraph { MarkFormatting = new() { FontSizePt = 17 } };
        paragraph.Runs.Add(new Run("") { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "MarkerCharacter" });
        paragraph.Runs.Add(new Run("DROP", new() { ColorHex = "#235F91" }));
        paragraph.Runs.Add(new Run("TAIL", styled ? RunFormatting.Default : new() { Underline = true, Italic = true })
            { StyleId = styled ? "CaseUnderline" : null });
        var other = new Paragraph("OTHER_NOTE"); TableCell? cell = null; Block root = paragraph;
        if (location == "cell")
        {
            var table = Table.Create(1, 1); cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph); root = table;
        }
        document.Footnotes[7] = location == "legacy" ? new Footnote(7) { Content = { paragraph } }
            : Footnote.FromOrderedBlocks(7, [root]);
        document.Footnotes[8] = new Footnote(8) { Content = { other } };
        var owner = new DocumentCommandBus(new Context(document)); var projection = new TextDocument(); projection.Blocks.Add(root);
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 7, true, new Context(projection));
        return new(document, body, paragraph, other, cell, NoteStoryOwner.Capture(document, 7, true).ParagraphAddress(paragraph), owner, view);
    }
}
