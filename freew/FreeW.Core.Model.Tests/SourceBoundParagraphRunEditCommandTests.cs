using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class SourceBoundParagraphRunEditCommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalHistoryPreservesRawMetadataAndDoesNotAliasTheCallerPlanOrReplayedRuns(bool cell)
    {
        var fixture = Create(cell); var before = Snapshot(fixture.Document);
        var control = fixture.Source.Runs[2].Control;
        var plan = Plan(fixture.Source); var command = Command(fixture, plan);
        var expected = DocumentModelCloner.CloneParagraph(fixture.Source, RevisionClonePolicy.Preserve);
        expected.Runs[2].HyperlinkUrl = "https://example.invalid/after";
        expected.Runs[2].HyperlinkTooltip = "After tip";
        var expectedParagraph = JsonSerializer.Serialize(expected);
        // The plan belongs to the caller. Changing it after command creation grants no new edit.
        plan.Runs[2].Text = "CALLER_CHANGED"; plan.Runs[2].Control = new(ContentControlKind.RichText, Tag: "caller");
        var bus = new DocumentCommandBus(new Context(fixture.Document));
        bus.Execute(command);
        JsonSerializer.Serialize(fixture.Source).Should().Be(expectedParagraph);
        fixture.Source.Runs[2].Control.Should().BeSameAs(control);
        fixture.Source.BookmarkBoundaries[0].OwnerControl.Should().BeSameAs(control);
        var after = Snapshot(fixture.Document); var appliedRun = fixture.Source.Runs[2];
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        bus.Undo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(before);
        fixture.Source.Runs[2].Control.Should().BeSameAs(control);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        appliedRun.Text = "ORPHANED_APPLIED_RUN";
        bus.Redo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(after);
        fixture.Source.Runs[2].Control.Should().BeSameAs(control);
        bus.Undo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(before);
    }

    [Fact]
    public void EqualDataCellReplacementBeforeApplyPreservesBothGraphsAndExistingRedo()
    {
        var fixture = Create(cell: true); var bus = new DocumentCommandBus(new Context(fixture.Document));
        bus.Execute(SiblingEdit()); bus.Undo().Should().BeTrue();
        var command = Command(fixture, Plan(fixture.Source));
        var before = Snapshot(fixture.Document); var sourceBefore = JsonSerializer.Serialize(fixture.Source);
        var restore = ReplaceOwner(fixture, "cell"); Snapshot(fixture.Document).Should().Be(before);
        var notifications = 0; bus.Changed += () => notifications++;
        Action execute = () => bus.Execute(command);
        execute.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(before); JsonSerializer.Serialize(fixture.Source).Should().Be(sourceBefore);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue(); notifications.Should().Be(0);
        restore(); bus.Redo().Should().BeTrue(); Sibling(fixture).Runs[0].Formatting.Bold.Should().BeTrue();
        JsonSerializer.Serialize(fixture.Source).Should().Be(sourceBefore);
    }

    [Theory]
    [InlineData("body", "paragraph")]
    [InlineData("cell", "paragraph")]
    [InlineData("cell", "cell")]
    public void ReplacedOwnersRefuseUndoAndRedoAndTheOriginalGraphCanResumeHistory(string story, string replacement)
    {
        var fixture = Create(story == "cell"); var bus = new DocumentCommandBus(new Context(fixture.Document));
        var before = Snapshot(fixture.Document); bus.Execute(Command(fixture, Plan(fixture.Source)));
        var after = Snapshot(fixture.Document); var afterSource = JsonSerializer.Serialize(fixture.Source);
        var restore = ReplaceOwner(fixture, replacement); Snapshot(fixture.Document).Should().Be(after);
        var notifications = 0; bus.Changed += () => notifications++;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(after); JsonSerializer.Serialize(fixture.Source).Should().Be(afterSource);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
        restore(); bus.Undo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(before);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        var beforeSource = JsonSerializer.Serialize(fixture.Source);
        restore = ReplaceOwner(fixture, replacement); Snapshot(fixture.Document).Should().Be(before);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(before); JsonSerializer.Serialize(fixture.Source).Should().Be(beforeSource);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue(); notifications.Should().Be(1);
        restore(); bus.Redo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(after);
        notifications.Should().Be(2);
    }

    [Fact]
    public void AForeignDocumentCannotExecuteACommandEvenWhenItContainsTheSameSourceObject()
    {
        var fixture = Create(cell: false); var command = Command(fixture, Plan(fixture.Source));
        var foreign = TextDocument.CreateEmpty(); foreign.Blocks.Clear(); foreign.Blocks.AddRange(fixture.Document.Blocks);
        var before = Snapshot(fixture.Document); var foreignBefore = Snapshot(foreign);
        var bus = new DocumentCommandBus(new Context(foreign));
        Action execute = () => bus.Execute(command); execute.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(before); Snapshot(foreign).Should().Be(foreignBefore);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void CompositeApplyChecksALateSourceOwnerBeforeAnOrdinaryEarlierSibling()
    {
        var fixture = Create(cell: true); var bus = new DocumentCommandBus(new Context(fixture.Document));
        var before = Snapshot(fixture.Document);
        var composite = new CompositeDocumentCommand("Outer", [SiblingEdit(), Command(fixture, Plan(fixture.Source))]);
        var restore = ReplaceOwner(fixture, "cell");
        Action apply = () => bus.Execute(composite); apply.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(before); Sibling(fixture).Runs[0].Formatting.Bold.Should().BeFalse();
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
        restore(); bus.Execute(composite); Sibling(fixture).Runs[0].Formatting.Bold.Should().BeTrue();
        bus.Undo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(before);
        bus.Redo().Should().BeTrue(); Sibling(fixture).Runs[0].Formatting.Bold.Should().BeTrue();
    }

    [Fact]
    public void AQuietScopeOpaqueDecoratorKeepsSourcePreflightVisibleToTheGenuineOuterGroup()
    {
        var fixture = Create(cell: true); var bus = new DocumentCommandBus(new Context(fixture.Document));
        var before = Snapshot(fixture.Document); bus.BeginUndoGroup();
        using (var scope = bus.BeginCommandScope())
        {
            bus.Execute(Command(fixture, Plan(fixture.Source)));
            scope.Commit("Inner", child => new OpaqueForwarder(child)).Should().BeTrue();
        }
        bus.Execute(SiblingEdit()); bus.CommitUndoGroup("Outer");
        var after = Snapshot(fixture.Document); var restore = ReplaceOwner(fixture, "table");
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(after); Sibling(fixture).Runs[0].Formatting.Bold.Should().BeTrue();
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        restore(); bus.Undo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(before);
        restore = ReplaceOwner(fixture, "table");
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(fixture.Document).Should().Be(before); Sibling(fixture).Runs[0].Formatting.Bold.Should().BeFalse();
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        restore(); bus.Redo().Should().BeTrue(); Snapshot(fixture.Document).Should().Be(after);
    }

    private sealed record Fixture(TextDocument Document, Paragraph Source, Table? Table, TableRow? Row, TableCell? Cell);
    private static Fixture Create(bool cell)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("ordinary sibling"));
        var format = RunFormatting.Default with { FontSizePt = 18, Bold = true, ColorHex = "#235F91" };
        var control = new ContentControl(ContentControlKind.RichText, Tag: "source-owner");
        var paragraph = new Paragraph { StyleId = "SourceParagraph", MarkFormatting = format,
            Formatting = ParagraphFormatting.Default with { IndentLeftPt = 11, IndentLeftIsSet = true } };
        paragraph.Runs.Add(new Run("before "));
        paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run("link", format) { StyleId = "SourceCharacter", Control = control,
            HyperlinkUrl = "https://example.invalid/before", HyperlinkTooltip = "Before tip",
            Revision = RevisionKind.Inserted, RevisionAuthor = "Reviewer", RevisionDateXml = "2026-12-04T00:00:00Z" });
        paragraph.Runs.Add(new Run(string.Empty) { Control = control });
        paragraph.BookmarkBoundaries.Add(new("pair", BookmarkBoundaryKind.Start, 2, "SourceBookmark", OwnerControl: control));
        paragraph.BookmarkBoundaries.Add(new("pair", BookmarkBoundaryKind.End, 4, OwnerControl: control));
        if (!cell) { document.Blocks.Add(paragraph); return new(document, paragraph, null, null, null); }
        var table = Table.Create(1, 2); var row = table.Rows[0]; row.Cells[0].GridSpan = 2;
        var target = row.Cells[1]; target.Paragraphs.Clear(); target.Paragraphs.Add(paragraph); document.Blocks.Add(table);
        return new(document, paragraph, table, row, target);
    }
    private static StoryParagraphRunEditPlan Plan(Paragraph source)
    {
        var edited = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        edited.Runs[2].HyperlinkUrl = "https://example.invalid/after"; edited.Runs[2].HyperlinkTooltip = "After tip";
        return new(edited.Runs.ToArray(), edited.BookmarkBoundaries.ToArray(), 20, 24, 24);
    }
    private static SourceBoundParagraphRunEditCommand Command(Fixture fixture, StoryParagraphRunEditPlan plan) =>
        fixture.Cell is null ? SourceBoundParagraphRunEditCommand.ForBody(fixture.Document, 1, fixture.Source, plan)
            : SourceBoundParagraphRunEditCommand.ForCell(fixture.Document, 1, 0, 2, 0, fixture.Source, plan);
    private static Paragraph Sibling(Fixture fixture) => (Paragraph)fixture.Document.Blocks[0];
    private static FormatParagraphRunsCommand SiblingEdit() => new(0, format => format with { Bold = true });
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());

    private static Action ReplaceOwner(Fixture fixture, string kind)
    {
        var paragraph = fixture.Source;
        if (kind == "paragraph")
        {
            var replacement = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
            if (fixture.Cell is null)
            {
                fixture.Document.Blocks[1] = replacement;
                return () => fixture.Document.Blocks[1] = paragraph;
            }
            fixture.Cell.Paragraphs[0] = replacement;
            return () => fixture.Cell.Paragraphs[0] = paragraph;
        }
        var table = fixture.Table!; var row = fixture.Row!; var cell = fixture.Cell!;
        var clonedTable = (Table)DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve);
        if (kind == "cell")
        {
            var replacement = clonedTable.Rows[0].Cells[1]; replacement.Paragraphs.Clear(); replacement.Paragraphs.AddRange(cell.Paragraphs);
            row.Cells[1] = replacement; replacement.Paragraphs[0].Should().BeSameAs(paragraph);
            return () => row.Cells[1] = cell;
        }
        kind.Should().Be("table"); clonedTable.Rows.Clear(); clonedTable.Rows.AddRange(table.Rows);
        fixture.Document.Blocks[1] = clonedTable; clonedTable.Rows[0].Should().BeSameAs(row);
        return () => fixture.Document.Blocks[1] = table;
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private sealed class OpaqueForwarder(IDocumentCommand child) : IDocumentCommand
    {
        public string Label => child.Label;
        public int EstimatedBytes => child.EstimatedBytes;
        public DocumentCommandMutationKind MutationKind => child.MutationKind;
        public void Apply(IDocumentCommandContext context) => child.Apply(context);
        public void Revert(IDocumentCommandContext context) => child.Revert(context);
    }
}
