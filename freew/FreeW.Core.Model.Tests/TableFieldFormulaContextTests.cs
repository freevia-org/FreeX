namespace FreeW.Core.Model.Tests;

public sealed class TableFieldFormulaContextTests
{
    [Fact]
    public void Refresh_UsesOwningGridAndReevaluatesReferencedComplexFields()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Grid(["10", "20"], ["", ""]);
        document.Blocks.Add(table);
        var first = SetField(table, 1, 0, " =SUM(ABOVE) ", "999");
        var second = SetField(table, 1, 1, " =A2+B1 \\# \"0.00\" ", "stale");

        ComplexFieldEngine.Recompute(document, 0, second).Should().Be("30.00");
        table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "15";
        ComplexFieldEngine.Recompute(document, 0, second).Should().Be("35.00");
        ComplexFieldEngine.Recompute(document, 0, first).Should().Be("15");
        TableFormulaEvaluator.Evaluate(table, 1, 1, new("=A2+B1")).Should().Be("35");
    }

    [Fact]
    public void NestedTable_UsesInnerGridNotTheOuterCellOrAnotherStory()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var outer = Grid(["100"], [""]);
        var inner = Grid(["3"], ["4"], [""]);
        outer.Rows[1].Cells[0].NestedTables.Add(inner);
        document.Blocks.Add(outer);
        var field = SetField(inner, 2, 0, " =SUM(ABOVE) ", "old");
        var outside = Run.ComplexFieldRun(" =SUM(ABOVE) ", "outside");
        var paragraph = new Paragraph();
        paragraph.Runs.Add(outside);
        document.Blocks.Add(paragraph);

        ComplexFieldEngine.Recompute(document, 0, field).Should().Be("7");
        ComplexFieldEngine.Recompute(document, 1, outside).Should().Be("outside");
    }

    [Fact]
    public void HeaderTable_UsesItsOwnGrid()
    {
        var document = TextDocument.CreateEmpty();
        var table = Grid(["8"], [""]);
        var header = new HeaderFooter { Table = table };
        document.Header = header;
        var field = SetField(table, 1, 0, " =SUM(ABOVE) ", "old");
        header.Paragraphs.Add(table.Rows[1].Cells[0].Paragraphs[0]);

        ComplexFieldEngine.Recompute(document, -1, field).Should().Be("8");
    }

    [Fact]
    public void UnsupportedCircularAndLockedFields_PreserveCachedResults()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Grid(["", "", ""]);
        document.Blocks.Add(table);
        var a = SetField(table, 0, 0, " =B1 ", "cached A");
        SetField(table, 0, 1, " =A1 ", "cached B");
        var unsupported = SetField(table, 0, 2, " =UNKNOWN(A1) ", "cached C");

        ComplexFieldEngine.Recompute(document, 0, a).Should().Be("cached A");
        ComplexFieldEngine.Recompute(document, 0, unsupported).Should().Be("cached C");
        a.ComplexField = a.ComplexField!.WithLock(true);
        ComplexFieldEngine.Recompute(document, 0, a).Should().Be("cached A");
    }

    [Fact]
    public void NestedInstructionField_InheritsItsRealOwnersCell()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Grid(["12"], [""]);
        document.Blocks.Add(table);
        var field = SetField(table, 1, 0, " =stale+1 ", "old");
        field.ComplexField = field.ComplexField! with
        {
            NestedFields =
            [
                new NestedComplexField(new ComplexField(" =SUM(ABOVE) "), "stale",
                    NestedComplexFieldPlacement.Instruction, Offset: 2, Length: 5)
            ]
        };

        ComplexFieldEngine.Recompute(document, 0, field).Should().Be("13");
    }

    private static Run SetField(Table table, int row, int column, string instruction, string cached)
    {
        var runs = table.Rows[row].Cells[column].Paragraphs[0].Runs;
        runs.Clear();
        var field = Run.ComplexFieldRun(instruction, cached);
        runs.Add(field);
        return field;
    }

    private static Table Grid(params string[][] rows)
    {
        var table = new Table();
        foreach (var values in rows)
        {
            var row = new TableRow();
            foreach (var value in values)
                row.Cells.Add(new TableCell(value));
            table.Rows.Add(row);
        }
        return table;
    }
}
