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

    [Fact]
    public void PartialPlainClearKeepsRawSeamsRedoAndAnUnselectedShapePayload()
    {
        var f = Create("ordered", false); f.Paragraph.Runs[2].Formatting = RunFormatting.Default;
        f.Document.Styles["Emphasis"] = new DocumentStyle { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character,
            Run = new() { Italic = true } };
        var shape = new Shape { WidthPt = 40, HeightPt = 20 };
        var sibling = new Run("") { Shape = shape }; f.Paragraph.Runs.Add(sibling);
        var original = f.Paragraph.Runs.ToArray(); var mark = f.Paragraph.MarkFormatting;
        var bold = NoteLiteralEditPlanner.PrepareFormatting(f.Address, 4, 8,
            value => value with { Bold = true }, CharacterStyleUpdate.Preserve);
        bold.Should().NotBeNull(); f.View.Execute(bold!);
        var acceptedBold = f.Paragraph.Runs.ToArray(); AssertShape();
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(original);
        var before = Snapshot(f.Paragraph);
        var noOp = NoteLiteralEditPlanner.PrepareFormatting(f.Address, 5, 7,
            _ => RunFormatting.Default, CharacterStyleUpdate.Clear);
        noOp.Should().NotBeNull(); f.View.Execute(noOp!);
        Snapshot(f.Paragraph).Should().Be(before); f.Paragraph.Runs.Should().Equal(original);
        f.Paragraph.Runs[2].Should().BeSameAs(original[2]); f.Paragraph.Runs[2].Text.Should().Be("TAIL");
        f.Paragraph.MarkFormatting.Should().BeSameAs(mark); f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeTrue();
        AssertShape(); f.Owner.Redo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(acceptedBold);
        f.Paragraph.Runs.Single(run => run.Text == "TAIL").Formatting.Bold.Should().BeTrue(); AssertShape();
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(original);

        var set = NoteLiteralEditPlanner.PrepareFormatting(f.Address, 5, 7,
            value => value, CharacterStyleUpdate.Set("Emphasis"));
        set.Should().NotBeNull(); f.View.Execute(set!);
        f.Paragraph.Runs.Where(run => run.Text.Length > 0).Select(run => run.Text).Should().Equal("DROP", "T", "AI", "L");
        var selected = f.Paragraph.Runs.Single(run => run.Text == "AI");
        selected.StyleId.Should().Be("Emphasis"); selected.Formatting.Should().Be(RunFormatting.Default);
        var acceptedSet = f.Paragraph.Runs.ToArray(); f.Owner.CanRedo.Should().BeFalse(); AssertShape();
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(original); AssertShape();
        f.Owner.Redo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(acceptedSet); AssertShape();

        void AssertShape()
        {
            f.Paragraph.Runs.Single(run => run.Shape is not null).Shape.Should().BeSameAs(shape);
            shape.WidthPt.Should().Be(40); shape.HeightPt.Should().Be(20);
            f.Paragraph.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            f.Paragraph.Runs[0].Text.Should().BeEmpty(); f.Paragraph.PlainText.Should().Be("DROPTAIL");
            f.Body.PlainText.Should().Be("BODY");
        }
    }

    [Fact]
    public void PartialStyleClearKeepsBookmarkLiteralOffsetsAndExactBoundaryHistory()
    {
        var f = Create("legacy", true); var original = f.Paragraph.Runs.ToArray();
        var start = new BookmarkBoundary("tail-pair", BookmarkBoundaryKind.Start, 2, "TailBookmark");
        var end = new BookmarkBoundary("tail-pair", BookmarkBoundaryKind.End, 3);
        f.Paragraph.BookmarkNames.Add("TailBookmark"); f.Paragraph.BookmarkBoundaries.AddRange([start, end]);
        var mark = f.Paragraph.MarkFormatting; AssertBookmark();
        var command = NoteLiteralEditPlanner.PrepareFormatting(f.Address, 5, 7,
            _ => RunFormatting.Default, CharacterStyleUpdate.Clear);
        command.Should().NotBeNull(); f.View.Execute(command!);
        f.Paragraph.Runs.Select(run => run.Text).Should().Equal("", "DROP", "T", "AI", "L");
        f.Paragraph.Runs.Select(run => run.StyleId).Should().Equal("MarkerCharacter", null, "CaseUnderline", null, "CaseUnderline");
        f.Paragraph.BookmarkBoundaries.Select(value => value.RunIndex).Should().Equal(2, 5);
        var acceptedRuns = f.Paragraph.Runs.ToArray(); var acceptedBoundaries = f.Paragraph.BookmarkBoundaries.ToArray();
        AssertBookmark();
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(original);
        f.Paragraph.BookmarkBoundaries.Should().Equal(start, end);
        f.Paragraph.BookmarkBoundaries[0].Should().BeSameAs(start); f.Paragraph.BookmarkBoundaries[1].Should().BeSameAs(end);
        AssertBookmark(); f.Owner.CanUndo.Should().BeFalse();
        f.Owner.Redo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(acceptedRuns);
        f.Paragraph.BookmarkBoundaries.Should().Equal(acceptedBoundaries);
        for (var index = 0; index < acceptedBoundaries.Length; index++)
            f.Paragraph.BookmarkBoundaries[index].Should().BeSameAs(acceptedBoundaries[index]);
        AssertBookmark(); f.Owner.CanRedo.Should().BeFalse();

        void AssertBookmark()
        {
            f.Paragraph.BookmarkNames.Should().Equal("TailBookmark");
            f.Paragraph.BookmarkBoundaries.Select(value => value.PairKey).Should().Equal("tail-pair", "tail-pair");
            f.Paragraph.BookmarkBoundaries.Select(value => value.Kind).Should().Equal(BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End);
            var offsets = f.Paragraph.BookmarkBoundaries.Select(boundary => f.Paragraph.Runs.Take(boundary.RunIndex).Sum(run => run.Text.Length)).ToArray();
            offsets.Should().Equal(4, 8); f.Paragraph.PlainText[offsets[0]..offsets[1]].Should().Be("TAIL");
            f.Paragraph.Runs[0].Text.Should().BeEmpty(); f.Paragraph.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            f.Paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter");
            f.Paragraph.Runs[0].Formatting.Should().BeSameAs(original[0].Formatting); f.Paragraph.MarkFormatting.Should().BeSameAs(mark);
            f.Address.IsCurrent.Should().BeTrue(); f.Body.PlainText.Should().Be("BODY");
        }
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
