using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class TrackedNoteLiteralEditingTests
{
    private const string Author = "Review User", Date = "2026-12-06T10:00:00Z";

    public static IEnumerable<object[]> Locations() =>
        from footnote in new[] { false, true }
        from nested in new[] { false, true }
        select new object[] { footnote, nested };

    [Theory]
    [MemberData(nameof(Locations))]
    public void InsertionsPreserveMarkerFieldAndControlAndReplayTheSameAdmittedRuns(bool footnote, bool nested)
    {
        var f = Create(footnote, nested); var original = Snapshot(f.Paragraph);
        var originalRuns = f.Paragraph.Runs.ToArray(); var originalPayload = JsonSerializer.Serialize(originalRuns);
        var point = new NoteTextPoint(originalRuns[2], 2, 2);
        var plan = NoteEditorPlanner.TrackedLiteral(f.Address, point, point, "NEW", Author, Date)!;
        plan.Should().NotBeNull(); Snapshot(f.Paragraph).Should().Be(original, "preparation must be detached");
        plan.Execute(f.View, "tracked note insertion");
        var insertion = f.Paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        insertion.Text.Should().Be("NEW"); AssertMetadata(insertion, f.Control);
        AcceptedText(f.Paragraph).Should().Be("cached-sourceabNEWcdef");
        AssertEnvelope(f); var admitted = f.Paragraph.Runs.ToArray();
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Owner.Undo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(original);
            f.Owner.Redo().Should().BeTrue(); f.Paragraph.Runs.Should().Equal(admitted);
            f.Paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted).Should().BeSameAs(insertion);
        }
        JsonSerializer.Serialize(originalRuns).Should().Be(originalPayload, "admitted edits must not mutate retained caller runs");
    }

    [Theory]
    [MemberData(nameof(Locations))]
    public void ReplacementRetainsDeletedSourceAndKeepsBothRevisionAuthorsThroughHistory(bool footnote, bool nested)
    {
        var f = Create(footnote, nested); var source = f.Paragraph.Runs[2]; var before = Snapshot(f.Paragraph);
        var plan = NoteEditorPlanner.TrackedLiteral(f.Address, new(source, 2, 1), new(source, 2, 3), "NEW", Author, Date)!;
        plan.Execute(f.View, "tracked note replacement");
        var insertion = f.Paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        var deletion = f.Paragraph.Runs.Single(run => run.Revision == RevisionKind.Deleted);
        insertion.Text.Should().Be("NEW"); deletion.Text.Should().Be("bc");
        AssertMetadata(insertion, f.Control); AssertMetadata(deletion, f.Control);
        AcceptedText(f.Paragraph).Should().Be("cached-sourceaNEWdef");
        OriginalText(f.Paragraph).Should().Be("cached-sourceabcdef");
        plan.CaretSourceOffset.Should().Be("cached-sourceaNEW".Length);
        AssertEnvelope(f); var after = Snapshot(f.Paragraph);
        f.Owner.Undo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(before);
        f.Owner.Redo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(after);
    }

    [Theory]
    [InlineData(false, 14)]
    [InlineData(true, 16)]
    public void DeletionKeepsSourceTextAndUsesTheRequestedRawCaretPolicy(bool advance, int expectedCaret)
    {
        var f = Create(true, true); var source = f.Paragraph.Runs[2];
        var plan = NoteEditorPlanner.TrackedLiteral(f.Address, new(source, 2, 1), new(source, 2, 3), "", Author, Date,
            advancePastKeptText: advance)!;
        plan.Execute(f.View, "tracked note deletion");
        f.Paragraph.PlainText.Should().Be("cached-sourceabcdef");
        AcceptedText(f.Paragraph).Should().Be("cached-sourceadef");
        plan.CaretSourceOffset.Should().Be(expectedCaret);
        f.Paragraph.Runs.Single(run => run.Revision == RevisionKind.Deleted).Text.Should().Be("bc"); AssertEnvelope(f);
    }

    [Theory]
    [MemberData(nameof(Locations))]
    public void DeletingOwnPendingInsertionWithdrawsItInsteadOfCreatingADeletion(bool footnote, bool nested)
    {
        var f = Create(footnote, nested); var source = f.Paragraph.Runs[2]; var before = Snapshot(f.Paragraph);
        NoteEditorPlanner.TrackedLiteral(f.Address, new(source, 2, 2), new(source, 2, 2), "NEW", Author, Date)!.Execute(f.View, "insert");
        var insertion = f.Paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted); var index = f.Paragraph.Runs.IndexOf(insertion);
        NoteEditorPlanner.TrackedLiteral(f.Story.ParagraphAddress(f.Paragraph), new(insertion, index, 0), new(insertion, index, 3), "", Author, Date)!
            .Execute(f.View, "withdraw insertion");
        f.Paragraph.Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
        f.Paragraph.PlainText.Should().Be("cached-sourceabcdef"); AssertEnvelope(f);
        f.Owner.Undo().Should().BeTrue(); f.Paragraph.Runs.Should().Contain(insertion);
        f.Owner.Undo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(before);
        f.Owner.Redo().Should().BeTrue(); f.Owner.Redo().Should().BeTrue();
        f.Paragraph.Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void TrackedEditAndReviewComposeInOneOwnerGroupAcrossTwoHistoryCycles(bool accept, bool deletion)
    {
        var f = Create(true, true); var run = f.Paragraph.Runs[2]; var before = Snapshot(f.Paragraph);
        var plan = NoteEditorPlanner.TrackedLiteral(f.Address, new(run, 2, 1), new(run, 2, deletion ? 3 : 1),
            deletion ? "" : "NEW", Author, Date)!;
        f.Owner.BeginUndoGroup(); plan.Execute(f.View, "tracked edit");
        var revision = RevisionList.Enumerate(f.Document).Should().ContainSingle().Which;
        var admitted = revision.Run!;
        (accept ? RevisionResolutionCoordinator.Accept(f.Owner, f.Document, revision)
            : RevisionResolutionCoordinator.Reject(f.Owner, f.Document, revision)).Should().BeTrue();
        f.Owner.CommitUndoGroup("Edit and review note");
        var removed = deletion ? accept : !accept;
        f.Paragraph.Runs.Contains(admitted).Should().Be(!removed);
        var after = Snapshot(f.Paragraph);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Owner.Undo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(before);
            f.Owner.Redo().Should().BeTrue(); Snapshot(f.Paragraph).Should().Be(after);
            f.Paragraph.Runs.Contains(admitted).Should().Be(!removed);
            RevisionList.Enumerate(f.Document).Should().BeEmpty();
        }
        AssertEnvelope(f);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("move")]
    [InlineData("nested")]
    [InlineData("locked")]
    public void UnsupportedOrLockedRevisionTargetsRemainUnchangedAndPreserveRedo(string kind)
    {
        var f = Create(true, true); var source = f.Paragraph.Runs[2];
        if (kind == "foreign") { source.Revision = RevisionKind.Inserted; source.RevisionAuthor = "Other Reviewer"; }
        if (kind == "move") { source.Revision = RevisionKind.Inserted; source.RevisionAuthor = Author; source.MoveRevisionId = 5; }
        if (kind == "nested") source.NestedRevision = new(RevisionKind.Deleted, "Other Reviewer", Date);
        if (kind == "locked") source.Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        f.Owner.Execute(new InsertParagraphCommand(1, new Paragraph("undo trap"))); f.Owner.Undo();
        var before = Snapshot(f.Paragraph);
        NoteEditorPlanner.TrackedLiteral(f.Address, new(source, 2, 1), new(source, 2, 2), "X", Author, Date).Should().BeNull();
        Snapshot(f.Paragraph).Should().Be(before); f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void DeletingAlreadyDeletedOwnedTextIsANoOp()
    {
        var f = Create(false, false); var run = f.Paragraph.Runs[2]; run.Revision = RevisionKind.Deleted;
        run.RevisionAuthor = Author; run.RevisionDateXml = Date;
        NoteEditorPlanner.TrackedLiteral(f.Address, new(run, 2, 0), new(run, 2, run.Text.Length), "", Author, Date).Should().BeNull();
        f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void RichLiteralPasteKeepsFragmentFormattingAndTheExistingControlOwner()
    {
        var f = Create(false, true); var source = f.Paragraph.Runs[2];
        var first = new RunFormatting { ColorHex = "#235F91" };
        var second = new RunFormatting { Italic = true };
        NoteEditorPlanner.TrackedLiteralRuns(f.Address, new(source, 2, 1), new(source, 2, 3),
            [new("X", first), new("Y", second)], Author, Date)!.Execute(f.View, "paste tracked note literals");
        var inserted = f.Paragraph.Runs.Where(run => run.Revision == RevisionKind.Inserted).ToArray();
        inserted.Select(run => run.Text).Should().Equal("X", "Y");
        inserted.Select(run => run.Formatting).Should().Equal(first, second);
        inserted.Should().OnlyContain(run => ReferenceEquals(run.Control, f.Control) && run.StyleId == "LiteralCharacter"
            && run.RevisionAuthor == Author && run.RevisionDateXml == Date);
        AcceptedText(f.Paragraph).Should().Be("cached-sourceaXYdef"); AssertEnvelope(f);
    }

    [Fact]
    public void TrackedParagraphBoundariesRemainFencedWithoutChangingTheNote()
    {
        var f = Create(true, true); var source = f.Paragraph.Runs[2]; var point = new NoteTextPoint(source, 2, 2);
        var before = Snapshot(f.Paragraph);
        NoteEditorPlanner.Split(f.Address, point).Should().BeNull();
        NoteEditorPlanner.PasteLines(f.Address, point, point, ["first", "second"]).Should().BeNull();
        Snapshot(f.Paragraph).Should().Be(before); f.Owner.CanUndo.Should().BeFalse();
    }

    private static void AssertMetadata(Run run, ContentControl control)
    {
        run.RevisionAuthor.Should().Be(Author); run.RevisionDateXml.Should().Be(Date);
        run.StyleId.Should().Be("LiteralCharacter"); run.Control.Should().BeSameAs(control);
        run.HyperlinkUrl.Should().Be("https://example.test/notes"); run.Formatting.Bold.Should().BeTrue();
    }
    private static string AcceptedText(Paragraph p) => string.Concat(p.Runs.Where(r => r.Revision != RevisionKind.Deleted).Select(r => r.Text));
    private static string OriginalText(Paragraph p) => string.Concat(p.Runs.Where(r => r.Revision != RevisionKind.Inserted).Select(r => r.Text));
    private static string Snapshot(Paragraph p) => JsonSerializer.Serialize(p);
    private static void AssertEnvelope(Fixture f)
    {
        f.Story.ParagraphAddress(f.Paragraph).IsCurrent.Should().BeTrue();
        f.Paragraph.Runs[0].Text.Should().BeEmpty(); f.Paragraph.Runs[0].NoteReferenceMark.Should().NotBeNull();
        f.Paragraph.Runs[0].Revision.Should().Be(RevisionKind.None);
        f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");
        f.Paragraph.BlockContentControl!.Tag.Should().Be("note-envelope"); f.Paragraph.MarkFormatting!.Italic.Should().BeTrue();
        f.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY");
    }
    private static Fixture Create(bool footnote, bool nested)
    {
        var document = new TextDocument { TrackRevisions = true }; document.Blocks.Add(new Paragraph("BODY"));
        var control = new ContentControl(ContentControlKind.RichText, Tag: "literal-control", LockMode: ContentControlLockMode.ControlLocked);
        var paragraph = new Paragraph { MarkFormatting = new RunFormatting { Italic = true },
            BlockContentControl = new(BlockContentControlKind.Group, Tag: "note-envelope", LockMode: ContentControlLockMode.ControlLocked) };
        paragraph.Runs.Add(new Run("") { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run("abcdef", new RunFormatting { Bold = true })
        { StyleId = "LiteralCharacter", Control = control, HyperlinkUrl = "https://example.test/notes" });
        IReadOnlyList<Block> roots = [paragraph];
        if (nested)
        {
            var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; var inner = Table.Create(1, 1);
            cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0);
            inner.Rows[0].Cells[0].Paragraphs.Clear(); inner.Rows[0].Cells[0].Paragraphs.Add(paragraph); roots = [outer];
        }
        if (footnote) document.Footnotes[7] = Footnote.FromOrderedBlocks(7, roots);
        else document.Endnotes[7] = Endnote.FromOrderedBlocks(7, roots);
        var owner = new DocumentCommandBus(new Context(document)); var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 7, footnote, new Context(projection));
        var story = NoteStoryOwner.Capture(document, 7, footnote);
        return new(document, owner, view, story, story.ParagraphAddress(paragraph), paragraph, control);
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Owner, DocumentCommandBus View,
        NoteStoryOwner Story, NoteParagraphAddress Address, Paragraph Paragraph, ContentControl Control);
}
