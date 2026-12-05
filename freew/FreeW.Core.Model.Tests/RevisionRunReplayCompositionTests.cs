using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class RevisionRunReplayCompositionTests
{
    public static IEnumerable<object[]> Producers() =>
        from producer in new[] { "splice", "runEdit", "noteEdit" }
        from kind in new[] { "insert", "delete", "format" }
        from accept in new[] { true, false }
        select new object[] { producer, kind, accept };

    [Theory]
    [MemberData(nameof(Producers))]
    public void CreatedRunReviewReplaysTheSameAcceptedRunThroughTwoHistoryCycles(string producer, string kind, bool accept)
    {
        var document = new TextDocument(); var paragraph = new Paragraph("ORIGINAL");
        var payload = new Paragraph(); payload.Runs.Add(Marked(kind)); payload.Runs.Add(new Run(" tail"));
        var payloadBefore = JsonSerializer.Serialize(payload);
        IDocumentCommand edit;
        if (producer == "splice")
        {
            var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph); document.Blocks.Add(table);
            edit = SourceBoundCellParagraphSpliceCommand.TryCreate(document, 0, [], 0, 0, 0, [paragraph], [payload])!;
        }
        else if (producer == "runEdit")
        {
            document.Blocks.Add(paragraph);
            edit = SourceBoundParagraphRunEditCommand.ForBody(document, 0, paragraph,
                new(payload.Runs.ToArray(), [], 0, paragraph.PlainText.Length, 0));
        }
        else
        {
            document.Blocks.Add(new Paragraph("BODY")); paragraph.Runs.Clear();
            paragraph.Runs.Add(Marked(kind)); paragraph.Runs.Add(new Run(" tail"));
            document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [paragraph]);
            var address = NoteStoryOwner.Capture(document, 7, true).ParagraphAddress(paragraph);
            edit = NoteLiteralEditPlanner.PrepareFormatting(address, "SOURCE".Length, paragraph.PlainText.Length,
                format => format with { Italic = true })!;
        }
        edit.Should().NotBeNull();
        var bus = new DocumentCommandBus(new Context(document)); var before = Snapshot(document);
        bus.BeginUndoGroup(); bus.Execute(edit);
        var entry = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        var acceptedParagraph = entry.Paragraph; var acceptedRun = entry.Run;
        acceptedRun.Should().NotBeNull();
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry)
            : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        bus.CommitUndoGroup("Create run and review");
        var removed = kind == "insert" && !accept || kind == "delete" && accept;
        acceptedParagraph.PlainText.Should().Be(removed ? " tail" : "SOURCE tail");
        RevisionList.Enumerate(document).Should().BeEmpty();
        if (kind == "format") acceptedParagraph.Runs[0].Formatting.Bold.Should().Be(accept);
        var after = Snapshot(document);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
            bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
            bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
            RevisionList.Enumerate(document).Should().BeEmpty();
            acceptedParagraph.Runs.Contains(acceptedRun!).Should().Be(!removed);
        }
        JsonSerializer.Serialize(payload).Should().Be(payloadBefore, "accepted history must not mutate the caller's payload");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameDataForeignRunCannotAcquireARecordedReviewGroup(bool redo)
    {
        var document = new TextDocument(); var paragraph = new Paragraph("ORIGINAL"); document.Blocks.Add(paragraph);
        var bus = new DocumentCommandBus(new Context(document));
        var source = Snapshot(document);
        bus.BeginUndoGroup();
        bus.Execute(SourceBoundParagraphRunEditCommand.ForBody(document, 0, paragraph,
            new([Marked("insert")], [], 0, paragraph.PlainText.Length, 0)));
        RevisionResolutionCoordinator.Accept(bus, document, RevisionList.Enumerate(document).Single()).Should().BeTrue();
        bus.Execute(new InsertParagraphCommand(0, new Paragraph("SIBLING")));
        bus.CommitUndoGroup("Create, review and insert");
        var applied = Snapshot(document);
        if (redo) bus.Undo().Should().BeTrue();
        var original = paragraph.Runs[0]; var foreign = RevisionEditPlanner.CloneRunWithText(original, original.Text);
        paragraph.Runs[0] = foreign; var before = Snapshot(document); var notifications = 0;
        bus.Changed += () => notifications++;
        Action replay = () => { if (redo) bus.Redo(); else bus.Undo(); };
        replay.Should().Throw<InvalidOperationException>(); Snapshot(document).Should().Be(before);
        paragraph.Runs[0].Should().BeSameAs(foreign); notifications.Should().Be(0);
        bus.CanUndo.Should().Be(!redo); bus.CanRedo.Should().Be(redo);
        paragraph.Runs[0] = original;
        if (redo) bus.Redo().Should().BeTrue(); else bus.Undo().Should().BeTrue();
        Snapshot(document).Should().Be(redo ? applied : source);
    }

    [Fact]
    public void ForeignRunInADetachedCreatedParagraphRefusesRedoBeforeSpliceRestoration()
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var cell = table.Rows[0].Cells[0]; var original = cell.Paragraphs.Single();
        var payload = new Paragraph(); payload.Runs.Add(Marked("insert"));
        var splice = SourceBoundCellParagraphSpliceCommand.TryCreate(document, 0, [], 0, 0, 0, [original], [payload]);
        splice.Should().NotBeNull(); var bus = new DocumentCommandBus(new Context(document));
        bus.BeginUndoGroup(); bus.Execute(splice!); var created = cell.Paragraphs.Single(); var accepted = created.Runs.Single();
        RevisionResolutionCoordinator.Accept(bus, document, RevisionList.Enumerate(document).Single()).Should().BeTrue();
        bus.CommitUndoGroup("Create and accept"); var after = Snapshot(document);
        bus.Undo().Should().BeTrue(); cell.Paragraphs.Should().Equal(original);
        created.Runs[0] = RevisionEditPlanner.CloneRunWithText(accepted, accepted.Text);
        var before = Snapshot(document); var detached = JsonSerializer.Serialize(created);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); JsonSerializer.Serialize(created).Should().Be(detached);
        bus.CanRedo.Should().BeTrue(); bus.CanUndo.Should().BeFalse();
        created.Runs[0] = accepted; bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearedPendingRevisionRefusesRedoBeforeItsFormattingSibling(bool paragraphMark)
    {
        var document = new TextDocument(); var first = new Paragraph("SOURCE"); document.Blocks.Add(first);
        if (paragraphMark) { first.MarkRevision = RevisionKind.Deleted; document.Blocks.Add(new Paragraph("LAST")); }
        else first.Runs[0].Revision = RevisionKind.Inserted;
        var bus = new DocumentCommandBus(new Context(document)); bus.BeginUndoGroup();
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true }));
        RevisionResolutionCoordinator.Accept(bus, document, RevisionList.Enumerate(document).Single()).Should().BeTrue();
        bus.CommitUndoGroup("Format and accept"); var after = Snapshot(document); bus.Undo().Should().BeTrue();
        if (paragraphMark) first.MarkRevision = RevisionKind.None; else first.Runs[0].Revision = RevisionKind.None;
        var before = Snapshot(document); Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); first.Runs[0].Formatting.Bold.Should().BeFalse();
        if (paragraphMark) first.MarkRevision = RevisionKind.Deleted; else first.Runs[0].Revision = RevisionKind.Inserted;
        bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrackedFormattingThenReviewReplaysTheRecordedAuthorDespiteLaterAuthorChanges(bool accept)
    {
        var document = new TextDocument { TrackRevisions = true }; document.Blocks.Add(new Paragraph("SOURCE"));
        var context = new Context(document) { RevisionAuthor = "Initial fixture" }; var bus = new DocumentCommandBus(context);
        var before = Snapshot(document); bus.BeginUndoGroup();
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true }));
        var entry = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        entry.Run!.FormatRevision!.Author.Should().Be("Initial fixture");
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry)
            : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        bus.CommitUndoGroup("Tracked format and review"); var after = Snapshot(document);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
            context.RevisionAuthor = "Later fixture";
            bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
        }
    }

    private static Run Marked(string kind) => kind switch
    {
        "insert" => new("SOURCE") { Revision = RevisionKind.Inserted },
        "delete" => new("SOURCE") { Revision = RevisionKind.Deleted },
        "format" => new("SOURCE", RunFormatting.Default with { Bold = true })
        { FormatRevision = new(RunFormatting.Default, "Fixture", "2026-01-01T00:00:00Z") },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), notes = document.Footnotes.OrderBy(pair => pair.Key).ToArray() });
    private sealed record Context(TextDocument Document) : IDocumentCommandContext
    { public string? RevisionAuthor { get; set; } }
}
