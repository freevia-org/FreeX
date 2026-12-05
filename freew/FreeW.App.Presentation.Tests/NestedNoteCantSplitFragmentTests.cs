using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class NestedNoteCantSplitFragmentTests
{
    [Theory]
    [InlineData(true, 60, 1)]
    [InlineData(false, 60, 1)]
    [InlineData(true, 25, 2)]
    [InlineData(false, 25, 2)]
    public void ChildCantSplitStartsFreshBeforeWholeRowOrMeasuredOversizedFlow(bool footnote,
        double freshCapacity, int childContentPages)
    {
        var fixture = Create(footnote);
        var plan = Plan(fixture, footnote, initialCapacity: 25, freshCapacity);
        plan.Failure.Should().BeNull();
        var fragments = plan.Pages.SelectMany((page, index) => page.Fragments.Select(fragment => (Page: index, Fragment: fragment))).ToArray();
        var before = fragments.Single(item => item.Fragment.Text.Contains("BEFORE", StringComparison.Ordinal));
        var child = fragments.Where(item => item.Fragment.BlockRange!.Units.Any(IsChild)).ToArray();
        before.Page.Should().Be(0, "the preceding authored paragraph fits the supplied initial band");
        before.Fragment.Text.Should().Be("BEFORE", "an outer allowSplit row must not hide its child row's cantSplit boundary");
        child.Min(item => item.Page).Should().BeGreaterThan(before.Page,
            "the child row either fits whole on a fresh band or must begin there before oversized flow");
        child.Select(item => item.Page).Distinct().Should().HaveCount(childContentPages);
        child.Should().OnlyContain(item => item.Fragment.BlockRange!.Units.Where(IsChild)
            .SelectMany(unit => unit.StructuralCells!).SelectMany(slice => slice.NestedUnits!)
            .All(unit => unit.KeepRowTogetherWhenPossible));
        plan.Pages.Where(page => page.HasContent).Should().OnlyContain(page => page.EstimatedHeightDip <= page.AvailableHeightDip);
        AssertSourceAndConsumption(fixture, fragments.Select(item => item.Fragment).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheSameChildRowStaysOnTheCurrentBandWhenItsWholeMeasuredContentFits(bool footnote)
    {
        var fixture = Create(footnote);
        var plan = Plan(fixture, footnote, initialCapacity: 60, freshCapacity: 60);
        plan.Failure.Should().BeNull(); plan.Pages.Should().ContainSingle();
        plan.Pages[0].EstimatedHeightDip.Should().Be(60);
        var fragments = plan.Pages[0].Fragments;
        fragments.Should().ContainSingle(); fragments[0].Text.Should().Be("BEFOREABCDAFTER");
        AssertSourceAndConsumption(fixture, fragments);
    }

    private static bool IsChild(DocumentNoteBlockUnit unit) => unit.StructuralCells!.Any(slice => slice.NestedTable is not null);

    private static DocumentFootnoteContinuationPlan Plan(Fixture fixture, bool footnote,
        double initialCapacity, double freshCapacity)
    {
        DocumentFootnotePageCapacity Capacity(int page) => new(page, page == 0 ? initialCapacity : freshCapacity);
        DocumentFootnoteMeasurement Measure(DocumentFootnoteMeasureRequest request)
        {
            // Deliberate host-contract measurements, not inferred font metrics or expected Word
            // pagination: Before10 + four captured child intervals40 + After10.
            var measured = request.Fragments.Sum(fragment => fragment.BlockRange!.Units.Count) * 10d;
            return new(measured, 0, measured);
        }
        DocumentNoteBlockProjection Prepare(DocumentNoteBlockProjection original, NoteRowLayout _, string label)
        {
            original.Owner.ContainerBlocks(original.Owner.CellContainer(fixture.Cell))
                .Should().Equal(fixture.Before, fixture.Child, fixture.After);
            var outerGrid = HeaderFooterTableLayoutPlanner.Build(fixture.Outer, 240, false);
            var outerContainer = original.Owner.CellContainer(fixture.Cell);
            var childCell = fixture.Child.Rows[0].Cells[0];
            var childSnapshot = original.TextProjection.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, fixture.ChildParagraph));
            var units = new List<DocumentNoteBlockUnit>();
            void Add(DocumentNoteCellContentSlice content) => units.Add(original.Units[0] with
            { StructuralGrid = outerGrid, StructuralCells = new[] { content }, CellLineOrdinal = units.Count,
                PreparedAdvanceDip = (units.Count + 1) * 10d });
            void Paragraph(Paragraph paragraph)
            {
                var snapshot = original.TextProjection.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph));
                Add(new(outerContainer, fixture.Cell, Line: new(fixture.Cell, paragraph,
                    snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16)));
            }
            Paragraph(fixture.Before);
            for (var index = 0; index < 4; index++)
            {
                var childUnit = new DocumentNoteBlockUnit(fixture.Child, childSnapshot.DisplayStartUtf16 + index, 1, 0, 1)
                { CellLineOrdinal = index, KeepRowTogetherWhenPossible = true, PreparedAdvanceDip = (index + 1) * 10d,
                    CellLines = new[] { new DocumentNoteCellLineRange(childCell, fixture.ChildParagraph,
                        childSnapshot.DisplayStartUtf16 + index, 1) } };
                Add(new(outerContainer, fixture.Cell, NestedTable: fixture.Child, NestedUnits: new[] { childUnit }));
            }
            Paragraph(fixture.After);
            var captured = original.WithMeasuredUnits(units);
            captured.Units.Should().OnlyContain(unit => !unit.KeepRowTogetherWhenPossible,
                "the outer row is authored allowSplit; only the nested source row supplies cantSplit");
            captured.Slice(0, captured.Units.Count).Text.Should().Be("BEFOREABCDAFTER");
            return captured;
        }
        return footnote
            ? DocumentNoteRegionPlanner.BuildFootnoteContinuation(fixture.Document, [47], 240, Capacity, Measure, Prepare)
            : DocumentNoteRegionPlanner.BuildEndnoteContinuation(fixture.Document, [47], 240, Capacity, Measure, Prepare);
    }

    private static void AssertSourceAndConsumption(Fixture fixture, IReadOnlyList<DocumentFootnoteContinuationFragment> fragments)
    {
        string.Concat(fragments.Select(fragment => fragment.Text)).Should().Be("BEFOREABCDAFTER");
        var lines = fragments.SelectMany(fragment => DocumentNoteBlockRange.LeafRanges(fragment.BlockRange!.Units)).ToArray();
        lines.Select(piece => (piece.Start, piece.Length)).Should().OnlyHaveUniqueItems();
        var owner = NoteStoryOwner.Capture(fixture.Document, 47, fixture.Footnote);
        owner.Roots.Should().ContainSingle().Which.Should().BeSameAs(fixture.Outer);
        owner.ContainerBlocks(owner.CellContainer(fixture.Cell)).Should().Equal(fixture.Before, fixture.Child, fixture.After);
        owner.ParagraphAddress(fixture.ChildParagraph).IsCurrent.Should().BeTrue();
        fixture.Cell.NestedTableParagraphOffsets.Should().Equal(1);
        fixture.Cell.Paragraphs.Should().Equal(fixture.Before, fixture.After);
        fixture.Before.PlainText.Should().Be("BEFORE"); fixture.ChildParagraph.PlainText.Should().Be("ABCD"); fixture.After.PlainText.Should().Be("AFTER");
        fixture.Outer.Rows[0].AllowBreakAcrossPages.Should().BeTrue(); fixture.Child.Rows[0].AllowBreakAcrossPages.Should().BeFalse();
        fixture.Child.Rows[0].HeightRule.Should().Be(TableRowHeightRule.Auto); fixture.Child.Rows[0].HeightPt.Should().BeNull();
    }

    private static Fixture Create(bool footnote)
    {
        var document = TextDocument.CreateEmpty(); var outer = Table.Create(1, 1); var child = Table.Create(1, 1);
        outer.Rows[0].AllowBreakAcrossPages = true; child.Rows[0].AllowBreakAcrossPages = false;
        var cell = outer.Rows[0].Cells[0]; var before = cell.Paragraphs[0]; before.Runs.Add(new Run("BEFORE"));
        var after = new Paragraph("AFTER"); cell.Paragraphs.Add(after);
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        var childParagraph = child.Rows[0].Cells[0].Paragraphs[0]; childParagraph.Runs.Add(new Run("ABCD"));
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]);
        else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [outer]);
        return new(document, footnote, outer, child, cell, before, childParagraph, after);
    }

    private sealed record Fixture(TextDocument Document, bool Footnote, Table Outer, Table Child,
        TableCell Cell, Paragraph Before, Paragraph ChildParagraph, Paragraph After);
}
