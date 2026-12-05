using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceBackwardPlannerTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void ReverseAndWrapVisitIndependentAuthoredLeafOrder(bool missingHint, bool deep, bool tied)
    {
        var (document, expected) = Tree(missingHint, deep, tied); var before = Snapshot(document);
        var request = new FindReplaceSearchRequest("TOKEN", new());
        Paragraph? source = null; var block = int.MaxValue; var offset = int.MaxValue; FindReplaceNestedPosition? nested = null;
        foreach (var paragraph in expected.AsEnumerable().Reverse())
        {
            var found = FindReplaceBodyPlanner.FindPreviousOrdered(document, request, block, source, offset, resumeNested: nested);
            found.Should().NotBeNull(); found!.First.Should().BeSameAs(paragraph); found.Last.Should().BeSameAs(paragraph);
            found.Start.Should().Be(paragraph.PlainText.IndexOf("TOKEN", StringComparison.Ordinal)); found.End.Should().Be(found.Start + 5);
            block = found.Ordinary?.Block ?? found.Nested!.Block; source = found.First; offset = found.Start; nested = found.Nested?.Beginning;
        }
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, block, source, offset, resumeNested: nested).Should().BeNull();
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, block, source, offset, wrapped: true, resumeNested: nested)!.First.Should().BeSameAs(expected[^1]);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    [InlineData(4, 2)]
    [InlineData(5, 4)]
    public void CandidateMustEndBeforeTheCanonicalSelectionStart(int endpoint, int expected)
    {
        var paragraph = new Paragraph("x x x"); var document = new TextDocument(); document.Blocks.Add(paragraph);
        var found = FindReplaceBodyPlanner.FindPreviousOrdered(document, new("x", new()), 0, paragraph, endpoint);
        if (expected < 0) found.Should().BeNull(); else found!.Start.Should().Be(expected);
    }

    [Fact]
    public void SameOffsetBreakMarksResumeInDescendingRunOrderAndWrapSeparately()
    {
        var paragraph = new Paragraph("A"); paragraph.Runs.AddRange([Run.PageBreak(), Run.ColumnBreak(), Run.PageBreak()]);
        var document = new TextDocument(); document.Blocks.Add(paragraph); var request = new FindReplaceSearchRequest("^m", new());
        var last = FindReplaceBodyPlanner.FindPreviousOrdered(document, request)!.Ordinary!.Value;
        last.Start.Should().Be(1); last.MarkRunIndex.Should().Be(3);
        var first = FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 0, paragraph, 1, 3)!;
        first.FirstMarkRun.Should().Be(1); first.LastMarkRun.Should().Be(1);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 0, paragraph, 1, 1).Should().BeNull();
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 0, paragraph, 1, 1, wrapped: true)!.FirstMarkRun.Should().Be(3);
    }

    [Fact]
    public void StaleCanonicalAndGeneratedNestedSourcesNeverWrapToAnEqualReplacement()
    {
        var (document, _) = Tree(false, true, false); var request = new FindReplaceSearchRequest("TOKEN", new());
        var nested = FindReplaceBodyPlanner.FindPreviousNested(document, request)!; var old = nested.SourceFirstParagraph!;
        var root = (Table)document.Blocks[1]; var child = root.Rows[0].Cells[0].NestedTables[0];
        var cell = child.Rows[0].Cells[0]; var index = cell.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, old));
        index.Should().BeGreaterThanOrEqualTo(0); cell.Paragraphs[index] = DocumentModelCloner.CloneParagraph(old, RevisionClonePolicy.Preserve);
        var before = Snapshot(document);
        FindReplaceBodyPlanner.FindPreviousNested(document, request, nested.Beginning).Should().BeNull();
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, nested.Block, old, nested.Start, wrapped: true).Should().BeNull();
        Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void GeneratedNestedBeginningWalksAcrossChildAndParentFragmentsWithoutOrdinalSorting()
    {
        var (document, expected) = Tree(false, true, true); var request = new FindReplaceSearchRequest("TOKEN", new());
        var root = (Table)document.Blocks[1]; var child = root.Rows[0].Cells[0].NestedTables[0];
        var childParagraphs = new[] { child.Rows[0].Cells[0].Paragraphs[0], child.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0], child.Rows[0].Cells[0].Paragraphs[1], root.Rows[0].Cells[0].NestedTables[1].Rows[0].Cells[0].Paragraphs[0] };
        FindReplaceNestedPosition? point = null;
        foreach (var source in childParagraphs.Reverse())
        {
            var hit = FindReplaceBodyPlanner.FindPreviousNested(document, request, point)!;
            hit.SourceFirstParagraph.Should().BeSameAs(source); point = hit.Beginning;
        }
        FindReplaceBodyPlanner.FindPreviousNested(document, request, point).Should().BeNull();
        expected.Should().HaveCount(8);
    }

    [Fact]
    public void CrossParagraphPatternUsesItsActualEndAndDoesNotCrossAChildTable()
    {
        var first = new Paragraph("LEFT"); var last = new Paragraph("RIGHT"); var document = new TextDocument(); document.Blocks.AddRange([first, last]);
        var request = new FindReplaceSearchRequest("LEFT^pRIGHT", new());
        var hit = FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 1, last, 5)!;
        hit.First.Should().BeSameAs(first); hit.Last.Should().BeSameAs(last); hit.End.Should().Be(5);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 1, last, 4).Should().BeNull();
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, last]);
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1); document.Blocks.Clear(); document.Blocks.Add(table);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request).Should().BeNull();
    }

    [Fact]
    public void FormattingWildcardAndFieldCacheUseTheProjectedSourceWithoutMutation()
    {
        var paragraph = new Paragraph(); var field = Run.ComplexFieldRun(" PAGE ", "CACHE"); paragraph.Runs.Add(field);
        paragraph.Runs.Add(new Run(" cat1 ")); paragraph.Runs.Add(new Run("cat2", RunFormatting.Default with { Bold = true }));
        paragraph.Runs.Add(new Run(" CACHE") { Revision = RevisionKind.Deleted });
        var document = new TextDocument(); document.Blocks.Add(paragraph); var before = Snapshot(document);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, new("cat[0-9]", new(false, false, true)))!.Start.Should().Be(11);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, new("", new(), new FindFormat { Bold = true }))!.Start.Should().Be(11);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, new("CACHE", new()))!.Start.Should().Be(0);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, new("^d", new()))!.First.Should().BeSameAs(paragraph);
        Snapshot(document).Should().Be(before); paragraph.Runs[0].Should().BeSameAs(field); field.Text.Should().Be("CACHE");
    }

    [Fact]
    public void BackwardLiteralChoosesTheLastOverlappingOccurrence()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("ababa"));
        var request = new FindReplaceSearchRequest("aba", new()); var source = (Paragraph)document.Blocks[0];
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request)!.Start.Should().Be(2);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 0, source, 3)!.Start.Should().Be(0);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, request, 0, source, 3, wrapped: true)!.Start.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AmbiguousAliasedSourceParagraphNeverChoosesAnotherCell(bool wrapped)
    {
        var table = Table.Create(1, 2); var source = new Paragraph("TOKEN");
        foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs.Clear(); cell.Paragraphs.Add(source); }
        var document = new TextDocument(); document.Blocks.Add(table); var before = Snapshot(document);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, new("TOKEN", new()), 0, source, 5, wrapped: wrapped).Should().BeNull();
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PositiveExtentBeginningRetainsItsLeadingMarkWithoutChangingMarkOnlyFlags(bool backward)
    {
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.PageBreak()); paragraph.Runs.Add(new Run("TOKEN"));
        var document = new TextDocument(); document.Blocks.Add(paragraph); var request = new FindReplaceSearchRequest("^mTOKEN", new());
        var match = backward ? FindReplaceBodyPlanner.FindPreviousOrdered(document, request)! : FindReplaceBodyPlanner.FindNextOrdered(document, request)!;
        match.Start.Should().Be(0); match.End.Should().Be(5); match.FirstMarkRun.Should().Be(-1); match.Ordinary!.Value.MarkRunIndex.Should().BeNull();
        match.BeginningMarkRunIndex.Should().Be(0);
        FindReplaceBodyPlanner.FindPreviousOrdered(document, new("^m", new()), 0, paragraph, match.Start, match.BeginningMarkRunIndex).Should().BeNull();
    }

    private static (TextDocument Document, List<Paragraph> Expected) Tree(bool missingHint, bool deep, bool tied)
    {
        var document = new TextDocument(); var top = new Paragraph("top TOKEN"); var tail = new Paragraph("tail TOKEN");
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; var before = new Paragraph("before TOKEN"); var after = new Paragraph("after TOKEN");
        cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([before, after]);
        var child = Table.Create(1, 1); var childCell = child.Rows[0].Cells[0]; var childBefore = new Paragraph("child before TOKEN"); var childAfter = new Paragraph("child after TOKEN");
        childCell.Paragraphs.Clear(); childCell.Paragraphs.AddRange([childBefore, childAfter]);
        var middle = new List<Paragraph> { childBefore };
        if (deep)
        {
            var grandchild = Table.Create(1, 1); var grand = new Paragraph("deep TOKEN"); grandchild.Rows[0].Cells[0].Paragraphs.Clear(); grandchild.Rows[0].Cells[0].Paragraphs.Add(grand);
            childCell.NestedTables.Add(grandchild); childCell.NestedTableParagraphOffsets.Add(1); middle.Add(grand);
        }
        middle.Add(childAfter); cell.NestedTables.Add(child);
        if (!missingHint) cell.NestedTableParagraphOffsets.Add(1);
        if (tied)
        {
            var sibling = Table.Create(1, 1); var siblingParagraph = new Paragraph("tied TOKEN"); sibling.Rows[0].Cells[0].Paragraphs.Clear(); sibling.Rows[0].Cells[0].Paragraphs.Add(siblingParagraph);
            cell.NestedTables.Add(sibling); cell.NestedTableParagraphOffsets.Add(1); middle.Add(siblingParagraph);
        }
        document.Blocks.AddRange([top, outer, tail]);
        return (document, missingHint ? [top, .. middle, before, after, tail] : [top, before, .. middle, after, tail]);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
