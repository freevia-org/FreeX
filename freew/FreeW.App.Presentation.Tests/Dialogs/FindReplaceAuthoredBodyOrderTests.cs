using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FindReplaceAuthoredBodyOrderTests
{
    private static readonly FindReplaceSearchRequest Token = new("TOKEN", new());

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SourceResumeAndWrapFollowExplicitParagraphChildParagraphOrder(int depth)
    {
        var before = new Paragraph("before TOKEN"); var after = new Paragraph("after TOKEN");
        var childBefore = new Paragraph("child before TOKEN"); var childAfter = new Paragraph("child after TOKEN");
        var leaf = new Paragraph("anchor TOKEN TOKEN");
        var child = CellTable(leaf);
        var expected = new List<Paragraph> { before };
        if (depth == 2)
        {
            var parent = CellTable(childBefore, childAfter);
            parent.Rows[0].Cells[0].NestedTables.Add(child);
            parent.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
            child = parent;
            expected.Add(childBefore);
        }
        expected.Add(leaf); expected.Add(leaf);
        if (depth == 2) expected.Add(childAfter);
        expected.Add(after);
        var root = CellTable(before, after);
        root.Rows[0].Cells[0].NestedTables.Add(child);
        root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        var document = Doc(root);
        Paragraph? source = null; var offset = 0;
        foreach (var paragraph in expected.Concat(expected))
        {
            var hit = FindReplaceBodyPlanner.FindNextOrdered(document, Token, 0, source, offset)
                ?? FindReplaceBodyPlanner.FindNextOrdered(document, Token, 0, source, offset, wrapped: true);
            hit.Should().NotBeNull(); hit!.First.Should().BeSameAs(paragraph);
            hit.Last.Should().BeSameAs(paragraph); paragraph.PlainText.Substring(hit.Start, hit.End - hit.Start).Should().Be("TOKEN");
            source = hit.Last; offset = hit.End;
        }
    }

    [Fact]
    public void ChildrenSeparateParentFlowsForParagraphCodesAndReplacement()
    {
        var root = CellTable(new Paragraph("before"), new Paragraph("after"), new Paragraph("adjacent"));
        var cell = root.Rows[0].Cells[0]; cell.NestedTables.Add(CellTable(new Paragraph("child")));
        cell.NestedTableParagraphOffsets.Add(1); var document = Doc(root);
        var crossChild = new FindReplaceSearchRequest("before^pafter", new());
        FindReplaceBodyPlanner.FindNextOrdered(document, crossChild).Should().BeNull();
        FindReplaceBodyPlanner.CountMatches(document, crossChild).Should().Be(0);
        FindReplaceDialogPlanner.FindNextMatch(document, crossChild, 0, 0).Should().BeNull();
        var adjacent = new FindReplaceSearchRequest("after^padjacent", new());
        var hit = FindReplaceBodyPlanner.FindNextOrdered(document, adjacent)!;
        hit.First.Should().BeSameAs(cell.Paragraphs[1]); hit.Last.Should().BeSameAs(cell.Paragraphs[2]);
        var plan = FindReplaceBodyPlanner.PlanReplaceAll(document, new("before^pafter", "joined", new()));
        plan.ReplacedCount.Should().Be(0);
    }

    [Fact]
    public void NestedFragmentKeepsItsStableCellOrdinalAndReplacementContainerIndices()
    {
        var nested = CellTable(new Paragraph("before TOKEN"), new Paragraph("after TOKEN"));
        nested.Rows[0].Cells[0].NestedTables.Add(CellTable(new Paragraph("deep TOKEN")));
        nested.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
        var root = CellTable(new Paragraph("root")); root.Rows[0].Cells[0].NestedTables.Add(nested);
        var document = Doc(root);
        var first = FindReplaceBodyPlanner.FindNextNested(document, Token)!;
        var deep = FindReplaceBodyPlanner.FindNextNested(document, Token, first.End)!;
        var after = FindReplaceBodyPlanner.FindNextNested(document, Token, deep.End)!;
        first.Flow.Should().Be(1); deep.Flow.Should().Be(2); after.Flow.Should().Be(1);
        after.Segment.Should().Be(1); after.FirstParagraph.Should().Be(1);
        after.SourceFirstParagraph.Should().BeSameAs(nested.Rows[0].Cells[0].Paragraphs[1]);
        var command = FindReplaceBodyPlanner.PlanReplaceNested(document, new("TOKEN", "EDITED", new()), after);
        command.ReplacedCount.Should().Be(1); var context = new Context(document); command.Apply(context);
        var output = ((Table)document.Blocks[0]).Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0];
        output.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before TOKEN", "after EDITED");
        output.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("deep TOKEN");
        command.Revert(context); document.Blocks[0].Should().BeSameAs(root);
    }

    [Fact]
    public void OrderedWalkRetainsFormattingFiltersAndMasksDeletedSourceRuns()
    {
        var deleted = new Paragraph(); deleted.Runs.Add(new("TOKEN") { Revision = RevisionKind.Deleted });
        var bold = new Paragraph(); bold.Runs.Add(new("TOKEN", RunFormatting.Default with { Bold = true }));
        var plain = new Paragraph("TOKEN"); var root = CellTable(plain);
        root.Rows[0].Cells[0].NestedTables.Add(CellTable(deleted, bold));
        var document = Doc(root);
        var request = new FindReplaceSearchRequest("TOKEN", new(), new FindFormat { Bold = true });
        var hit = FindReplaceBodyPlanner.FindNextOrdered(document, request)!;
        hit.First.Should().BeSameAs(bold);
        FindReplaceBodyPlanner.FindNextOrdered(document, request, 0, bold, 5).Should().BeNull();
        FindReplaceBodyPlanner.CountMatches(document, Token).Should().Be(2);
    }

    [Fact]
    public void TextlessMarksAtTheSameSourceOffsetResumeByRunIdentity()
    {
        var source = new Paragraph(); source.Runs.Add(Run.FromImage(new InlineImage([1], 10, 10)));
        source.Runs.Add(Run.FromImage(new InlineImage([2], 10, 10)));
        var document = Doc(source); var request = new FindReplaceSearchRequest("^g", new());
        var first = FindReplaceBodyPlanner.FindNextOrdered(document, request)!;
        var second = FindReplaceBodyPlanner.FindNextOrdered(document, request, 0, source, 0, first.LastMarkRun)!;
        first.Ordinary!.Value.MarkRunIndex.Should().Be(0); second.Ordinary!.Value.MarkRunIndex.Should().Be(1);
        FindReplaceBodyPlanner.FindNextOrdered(document, request, 0, source, 0, second.LastMarkRun).Should().BeNull();
        var wrapped = FindReplaceBodyPlanner.FindNextOrdered(document, request, 0, source, 0, second.LastMarkRun, wrapped: true);
        wrapped.Should().NotBeNull(); wrapped!.FirstMarkRun.Should().Be(0);
    }

    private static TextDocument Doc(params Block[] blocks)
    { var document = new TextDocument(); document.Blocks.Clear(); document.Blocks.AddRange(blocks); return document; }
    private static Table CellTable(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }
}
