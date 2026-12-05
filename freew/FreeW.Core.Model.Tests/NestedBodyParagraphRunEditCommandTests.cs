using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class NestedBodyParagraphRunEditCommandTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void NormalNestedEditReplaysOnlyTheOriginalParagraphAndKeepsFieldAndMarkMetadata(int depth)
    {
        var f = Create(depth); var before = Snapshot(f.Document);
        var field = f.Source.Runs[0]; var formatting = f.Source.Runs[1].Formatting;
        var bus = new DocumentCommandBus(new Context(f.Document));
        bus.Execute(Command(f)); var after = Snapshot(f.Document);
        f.Source.PlainText.Should().Be("cached-sourceafter");
        f.Source.Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
        f.Source.Runs[0].Text.Should().Be(field.Text);
        f.Source.Runs[1].Formatting.Should().BeSameAs(formatting);
        f.Source.MarkFormatting.Should().BeSameAs(formatting);
        bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
        f.Leaf.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(f.Source);
        f.Source.BookmarkNames.Should().ContainSingle().Which.Should().Be("nested-source");
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("offset")]
    [InlineData("wrapper")]
    public void OriginalGroupRefusesStaleAncestorsBeforeOrdinarySiblingOnUndoAndRedo(string mutation)
    {
        var f = Create(2); var bus = new DocumentCommandBus(new Context(f.Document));
        var before = Snapshot(f.Document);
        bus.BeginUndoGroup(); bus.Execute(Command(f));
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true }));
        bus.CommitUndoGroup("Nested source and ordinary sibling");
        var after = Snapshot(f.Document);
        var restore = ReplaceAncestor(f, mutation); var staleAfter = Snapshot(f.Document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(staleAfter); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        ((Paragraph)f.Document.Blocks[0]).Runs[0].Formatting.Bold.Should().BeTrue();
        restore(); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        restore = ReplaceAncestor(f, mutation); var staleBefore = Snapshot(f.Document);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(staleBefore); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        ((Paragraph)f.Document.Blocks[0]).Runs[0].Formatting.Bold.Should().BeFalse();
        restore(); bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
    }

    [Fact]
    public void StaleCapturedSourceAndLateAncestorLockRefuseApplyWithoutDestroyingRedo()
    {
        var f = Create(1); var bus = new DocumentCommandBus(new Context(f.Document));
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true })); bus.Undo();
        var command = Command(f);
        var original = f.Root.Rows[0].Cells[0];
        var replacement = ((Table)DocumentModelCloner.CloneBlock(f.Root, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
        f.Root.Rows[0].Cells[0] = replacement; var replaced = Snapshot(f.Document);
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(replaced); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        f.Root.Rows[0].Cells[0] = original;
        original.CellContentControl = new(new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked));
        var locked = Snapshot(f.Document); apply.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(locked); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void InvalidNestedOffsetCannotAcquireSourceAuthority()
    {
        var f = Create(1); f.Root.Rows[0].Cells[0].NestedTableParagraphOffsets[0] = 2;
        var before = Snapshot(f.Document);
        Action capture = () => Command(f); capture.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(before);
    }

    private sealed record Fixture(TextDocument Document, Table Root, Table Leaf, Paragraph Source,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> Path);
    private static Fixture Create(int depth)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("ordinary sibling"));
        var root = Table.Create(1, 1); document.Blocks.Add(root); var leaf = root;
        for (var index = 0; index < depth; index++)
        {
            var cell = leaf.Rows[0].Cells[0]; cell.Paragraphs.Clear();
            cell.Paragraphs.Add(new Paragraph("before")); cell.Paragraphs.Add(new Paragraph("after"));
            var child = Table.Create(1, 1); cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1); leaf = child;
        }
        var format = RunFormatting.Default with { Italic = true, ColorHex = "#602B80" };
        var source = new Paragraph { StyleId = "NestedSource", MarkFormatting = format };
        source.Runs.Add(new Run("cached-source", format) { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run("before", format) { StyleId = "NestedCharacter" });
        source.BookmarkNames.Add("nested-source"); leaf.Rows[0].Cells[0].Paragraphs.Clear(); leaf.Rows[0].Cells[0].Paragraphs.Add(source);
        return new(document, root, leaf, source, Enumerable.Repeat((0, 0, 0), depth).ToArray());
    }
    private static SourceBoundParagraphRunEditCommand Command(Fixture f)
    {
        var plan = StoryParagraphRunEditPlanner.PlanReplace(f.Source, 13, 19,
            [RevisionEditPlanner.CloneRunWithText(f.Source.Runs[1], "after")])!;
        return SourceBoundParagraphRunEditCommand.ForCellPath(f.Document, 1, f.Path, 0, 0, 0, f.Source, plan);
    }
    private static Action ReplaceAncestor(Fixture f, string mutation)
    {
        var cell = f.Root.Rows[0].Cells[0];
        if (mutation == "offset")
        { cell.NestedTableParagraphOffsets[0] = 0; return () => cell.NestedTableParagraphOffsets[0] = 1; }
        if (mutation == "wrapper")
        {
            var old = f.Root.BlockContentControl; f.Root.BlockContentControl = new(BlockContentControlKind.Group, Tag: "replacement");
            return () => f.Root.BlockContentControl = old;
        }
        var replacement = ((Table)DocumentModelCloner.CloneBlock(f.Root, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
        replacement.NestedTables.Clear(); replacement.NestedTables.AddRange(cell.NestedTables);
        f.Root.Rows[0].Cells[0] = replacement; return () => f.Root.Rows[0].Cells[0] = cell;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
