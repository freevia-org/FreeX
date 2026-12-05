using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class ParagraphMarkResolutionAvailabilityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullyRefusedChildBoundaryLeavesTheRevisionPendingAndPreservesExistingRedo(bool accept)
    {
        var f = Create(accept); f.Bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph => paragraph.Runs.Insert(0, new Run("seed ")))); f.Bus.Undo().Should().BeTrue();
        var before = Snapshot(f.Document); f.Bus.CanRedo.Should().BeTrue();
        var entry = RevisionList.Enumerate(f.Document).Should().ContainSingle().Which;
        entry.Paragraph.Should().BeSameAs(f.Blocked); entry.Run.Should().BeNull();

        Resolve(f, accept).Should().BeFalse();

        Snapshot(f.Document).Should().Be(before); f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
        f.Blocked.MarkRevision.Should().Be(accept ? RevisionKind.Deleted : RevisionKind.Inserted);
        f.Bus.Redo().Should().BeTrue(); ((Paragraph)f.Document.Blocks[0]).PlainText.Should().Be("seed ordinary");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedResolutionRecordsOnlyActualSafeChangesAndKeepsTheBlockedOwnerPending(bool accept)
    {
        var f = Create(accept); var safe = new Paragraph("SAFE") { MarkRevision = f.Blocked.MarkRevision };
        var tail = new Paragraph("TAIL"); f.Document.Blocks.InsertRange(1, [safe, tail]);
        var before = Snapshot(f.Document); var changed = 0; f.Bus.Changed += () => changed++;

        Resolve(f, accept).Should().BeTrue();

        changed.Should().Be(1); f.Document.Blocks.Should().NotContain(safe); tail.PlainText.Should().Be("SAFETAIL");
        f.Blocked.MarkRevision.Should().Be(accept ? RevisionKind.Deleted : RevisionKind.Inserted);
        f.Cell.Paragraphs.Should().Equal(f.Blocked, f.Next); f.Cell.NestedTableParagraphOffsets.Should().Equal(1);
        f.Bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before); f.Bus.CanUndo.Should().BeFalse();
        f.Bus.Redo().Should().BeTrue(); tail.PlainText.Should().Be("SAFETAIL");
        f.Cell.Paragraphs.Should().Equal(f.Blocked, f.Next); f.Cell.NestedTableParagraphOffsets.Should().Equal(1);
        f.Blocked.MarkRevision.Should().Be(accept ? RevisionKind.Deleted : RevisionKind.Inserted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefusedMarkPreflightRunsBeforeAnyDeletionInThatParagraph(bool accept)
    {
        var f = Create(accept); var run = f.Blocked.Runs[0]; run.Revision = f.Blocked.MarkRevision;
        run.RevisionAuthor = "Fixture"; var before = Snapshot(f.Document);
        RevisionList.Enumerate(f.Document).Should().HaveCount(2);

        Resolve(f, accept).Should().BeFalse();

        Snapshot(f.Document).Should().Be(before); f.Blocked.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        f.Bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EqualButForeignWrapperOwnersDoNotAuthorizeAMarkMerge(bool accept)
    {
        var f = Create(accept); f.Cell.NestedTables.Clear(); f.Cell.NestedTableParagraphOffsets.Clear();
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "Owner");
        f.Blocked.BlockContentControl = wrapper; f.Next.BlockContentControl = wrapper with { };
        var before = Snapshot(f.Document);

        Resolve(f, accept).Should().BeFalse();

        Snapshot(f.Document).Should().Be(before); f.Bus.CanUndo.Should().BeFalse();
        f.Blocked.BlockContentControl.Should().BeSameAs(wrapper);
    }

    private static bool Resolve(Fixture f, bool accept) => accept
        ? RevisionResolutionCoordinator.AcceptAll(f.Bus, f.Document) : RevisionResolutionCoordinator.RejectAll(f.Bus, f.Document);
    private static Fixture Create(bool accept)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("ordinary"));
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        var first = new Paragraph("FIRST") { MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted,
            MarkRevisionAuthor = "Fixture", MarkRevisionDateXml = "2026-01-01T00:00:00Z" };
        var next = new Paragraph("NEXT"); cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, next]);
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(table);
        return new(document, new DocumentCommandBus(new Context(document)), cell, first, next);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Bus, TableCell Cell, Paragraph Blocked, Paragraph Next);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
