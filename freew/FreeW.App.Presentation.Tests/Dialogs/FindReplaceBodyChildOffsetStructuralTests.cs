using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceBodyChildOffsetStructuralTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void ReplaceAllParagraphSplitOrJoinKeepsTheChildAtItsAuthoredBoundaryAndUndoRestoresRawHints(int ancestorDepth, bool join)
    {
        var edited = CellTable(join ? [new Paragraph("LEFT"), new Paragraph("RIGHT"), new Paragraph("AFTER")]
            : [new Paragraph("LEFT|RIGHT"), new Paragraph("AFTER")]);
        var owner = edited.Rows[0].Cells[0]; owner.NestedTables.Add(CellTable(new Paragraph("NESTED")));
        owner.NestedTableParagraphOffsets.Add(join ? 2 : 1);
        var root = edited;
        if (ancestorDepth == 1)
        {
            root = CellTable(new Paragraph("OUTERBEFORE"), new Paragraph("OUTERAFTER"));
            root.Rows[0].Cells[0].NestedTables.Add(edited); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        }
        var document = new TextDocument(); document.Blocks.Clear(); document.Blocks.Add(root);
        var before = Snapshot(document); var rawOwner = JsonSerializer.Serialize(owner);
        var request = new FindReplaceReplaceRequest(join ? "LEFT^pRIGHT" : "|", join ? "JOINED" : "^p", new());
        var command = FindReplaceBodyPlanner.PlanReplaceAll(document, request);
        command.ReplacedCount.Should().Be(1); Snapshot(document).Should().Be(before, "planning is pure");
        var context = new Context(document); command.Apply(context);
        AssertResult(); var after = Snapshot(document);
        JsonSerializer.Serialize(owner).Should().Be(rawOwner, "Replace All's planned clones must not mutate the undo source graph");
        command.Revert(context); Snapshot(document).Should().Be(before); document.Blocks[0].Should().BeSameAs(root);
        command.Apply(context); Snapshot(document).Should().Be(after); AssertResult();

        void AssertResult()
        {
            var current = (Table)document.Blocks[0];
            if (ancestorDepth == 1)
            {
                current.Rows[0].Cells[0].Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("OUTERBEFORE", "OUTERAFTER");
                current.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1);
                current = current.Rows[0].Cells[0].NestedTables[0];
            }
            var cell = current.Rows[0].Cells[0];
            cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(join ? new[] { "JOINED", "AFTER" } : new[] { "LEFT", "RIGHT", "AFTER" });
            cell.NestedTableParagraphOffsets.Should().Equal(new[] { join ? 1 : 2 },
                "the child still follows all the authored before paragraphs and precedes AFTER");
            cell.NestedTables.Should().ContainSingle(); cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("NESTED");
        }
    }

    private static Table CellTable(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }
}
