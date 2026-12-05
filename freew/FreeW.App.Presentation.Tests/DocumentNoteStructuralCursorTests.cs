using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentNoteStructuralCursorTests
{
    [Fact]
    public void ChildTableIntervalsKeepCanonicalContainersAndDoNotRenderTheirBoundingParentText()
    {
        var document = TextDocument.CreateEmpty(); var outer = Table.Create(1, 1); var child = Table.Create(2, 1);
        var cell = outer.Rows[0].Cells[0]; cell.Paragraphs[0].Runs.Add(new Run("before")); cell.Paragraphs.Add(new Paragraph("after"));
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        var paragraph = child.Rows[0].Cells[0].Paragraphs[0]; paragraph.Runs.Add(new Run("A"));
        child.Rows[1].Cells[0].Paragraphs[0].Runs.Add(new Run("B"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Footnotes);
        var source = DocumentNoteBlockProjection.Create(document, text)!;
        var snapshot = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph));
        var childUnit = new DocumentNoteBlockUnit(child, snapshot.DisplayStartUtf16, 1, 0, 1)
        { CellLineOrdinal = 0, CellLines = new[] { new DocumentNoteCellLineRange(child.Rows[0].Cells[0], paragraph, snapshot.DisplayStartUtf16, 1) } };
        var container = source.Owner.CellContainer(cell);
        var parentUnit = source.Units[0] with
        { StructuralGrid = HeaderFooterTableLayoutPlanner.Build(outer, 240, false), CellLineOrdinal = 0,
            StructuralCells = new[] { new DocumentNoteCellContentSlice(container, cell, NestedTable: child, NestedUnits: new[] { childUnit }) } };
        var captured = source.WithMeasuredUnits([parentUnit]);
        captured.Owner.Should().BeSameAs(source.Owner); captured.TextProjection.Should().BeSameAs(text);
        captured.Slice(0, 1).Text.Should().Be("A"); captured.Slice(0, 1).TextRange.Text.Should().Be("A");
        captured.Units[0].StructuralCells![0].Container.Should().BeSameAs(container);
        captured.Units[0].StructuralCells![0].NestedTable.Should().BeSameAs(child);
        source.Owner.ParagraphAddress(paragraph).IsCurrent.Should().BeTrue();
        Action foreign = () => source.WithMeasuredUnits([parentUnit with { StructuralCells =
            new[] { new DocumentNoteCellContentSlice(container, cell, NestedTable: Table.Create(1, 1), NestedUnits: new[] { childUnit }) } }]);
        foreign.Should().Throw<InvalidOperationException>();
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [Table.Create(1, 1)]);
        Action stale = () => source.WithMeasuredUnits([parentUnit]); stale.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void VerticalGroupCanCaptureTheLaterSourceRowWithoutAcceptingItInAnEarlierRowInterval()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(2, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        var cell = table.Rows[1].Cells[1]; var paragraph = cell.Paragraphs[0]; paragraph.Runs.Add(new Run("lower"));
        document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Endnotes);
        var source = DocumentNoteBlockProjection.Create(document, text)!;
        var snapshot = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph));
        var unit = source.Units[0] with
        { StructuralGrid = HeaderFooterTableLayoutPlanner.Build(table, 240, false), CellLineOrdinal = 0,
            StructuralCells = new[] { new DocumentNoteCellContentSlice(source.Owner.CellContainer(cell), cell,
                Line: new DocumentNoteCellLineRange(cell, paragraph, snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16)) } };
        unit.TableRowCount.Should().Be(2);
        var captured = source.WithMeasuredUnits([unit]);
        captured.Slice(0, 1).Text.Should().Be("lower");
        captured.Units[0].StructuralCells![0].SourceCell.Should().BeSameAs(table.Rows[1].Cells[1]);
        Action wrongRow = () => source.WithMeasuredUnits([unit with { TableRowCount = 1 }]);
        wrongRow.Should().Throw<InvalidOperationException>();
        table.Rows[0].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
        table.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
    }

    [Fact]
    public void ForeignMeasuredGridAndAmbiguousContentCannotRetargetTheCapturedSource()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0]; var paragraph = cell.Paragraphs[0]; paragraph.Runs.Add(new Run("source"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Footnotes);
        var source = DocumentNoteBlockProjection.Create(document, text)!;
        var snapshot = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph));
        var line = new DocumentNoteCellLineRange(cell, paragraph, snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16);
        var unit = source.Units[0] with
        { StructuralGrid = HeaderFooterTableLayoutPlanner.Build(table, 240, false), CellLineOrdinal = 0,
            StructuralCells = new[] { new DocumentNoteCellContentSlice(source.Owner.CellContainer(cell), cell, Line: line) } };
        source.WithMeasuredUnits([unit]).Slice(0, 1).Text.Should().Be("source");
        Action foreignGrid = () => source.WithMeasuredUnits([unit with
            { StructuralGrid = HeaderFooterTableLayoutPlanner.Build(Table.Create(1, 1), 240, false) }]);
        foreignGrid.Should().Throw<InvalidOperationException>();
        Action ambiguous = () => source.WithMeasuredUnits([unit with { CellLines = new[] { line } }]);
        ambiguous.Should().Throw<InvalidOperationException>();
        Action empty = () => source.WithMeasuredUnits([unit with { StructuralCells = Array.Empty<DocumentNoteCellContentSlice>() }]);
        empty.Should().Throw<InvalidOperationException>();
        Action invalidAdvance = () => source.WithMeasuredUnits([unit with { PreparedAdvanceDip = double.NaN }]);
        invalidAdvance.Should().Throw<InvalidOperationException>();
        paragraph.PlainText.Should().Be("source"); source.Owner.ParagraphAddress(paragraph).IsCurrent.Should().BeTrue();
    }

}
