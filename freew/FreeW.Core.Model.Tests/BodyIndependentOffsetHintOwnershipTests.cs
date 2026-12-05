using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class BodyIndependentOffsetHintOwnershipTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void IndependentExplicitAndMissingZeroHintsAuthorizeTheSameOriginalChildEditWithoutRewritingHints(bool explicitZero, int childIndex)
    {
        Exercise(Create(explicitZero));

        void Exercise(Fixture f)
        {
            var source = f.Children[childIndex].Rows[0].Cells[0].Paragraphs[0]; var rawMark = source.MarkFormatting;
            var rawFormat = source.Runs[1].Formatting; var before = Snapshot(f.Document);
            var raw = source.Runs[1].Text; var inserted = RevisionEditPlanner.CloneRunWithText(source.Runs[1], "EDITED");
            var plan = StoryParagraphRunEditPlanner.PlanReplace(source, 13, 13 + raw.Length, [inserted]); plan.Should().NotBeNull();
            var command = SourceBoundParagraphRunEditCommand.ForCellPath(f.Document, 0, [(0, 0, childIndex)], 0, 0, 0, source, plan!);
            var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(command);
            source.PlainText.Should().Be("cached-sourceEDITED"); source.Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
            source.Runs[0].Text.Should().Be("cached-source"); source.Runs[1].Formatting.Should().BeSameAs(rawFormat);
            source.MarkFormatting.Should().BeSameAs(rawMark); f.Parent.NestedTableParagraphOffsets.Should().Equal(f.Hints);
            f.Root.Rows[0].Cells[0].Should().BeSameAs(f.Parent); f.Parent.NestedTables[childIndex].Should().BeSameAs(f.Children[childIndex]);
            f.Children[childIndex].Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(source);
            var after = Snapshot(f.Document); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
            bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
            bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
            f.Parent.NestedTableParagraphOffsets.Should().Equal(f.Hints);
        }
    }

    private sealed record Fixture(TextDocument Document, Table Root, TableCell Parent, Table[] Children, int[] Hints);
    private static Fixture Create(bool explicitZero)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var root = Table.Create(1, 1);
        var parent = root.Rows[0].Cells[0]; parent.Paragraphs.Clear();
        parent.Paragraphs.AddRange([new Paragraph("PARENTBEFORE"), new Paragraph("PARENTAFTER")]);
        var children = new[] { Table.Create(1, 1), Table.Create(1, 1) };
        for (var index = 0; index < children.Length; index++)
        {
            var fmt = RunFormatting.Default with { Italic = index == 0, ColorHex = index == 0 ? "#602B80" : "#196B51" };
            var paragraph = new Paragraph { StyleId = "ChildStyle" + index, MarkFormatting = fmt };
            paragraph.Runs.Add(new Run("cached-source", fmt) { FieldKind = RunFieldKind.PageNumber });
            paragraph.Runs.Add(new Run(index == 0 ? "FIRSTCHILD" : "SECONDCHILD", fmt));
            children[index].Rows[0].Cells[0].Paragraphs.Clear(); children[index].Rows[0].Cells[0].Paragraphs.Add(paragraph);
        }
        var hints = explicitZero ? new[] { 1, 0 } : new[] { 1 };
        parent.NestedTables.AddRange(children); parent.NestedTableParagraphOffsets.AddRange(hints); document.Blocks.Add(root);
        return new(document, root, parent, children, hints);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
