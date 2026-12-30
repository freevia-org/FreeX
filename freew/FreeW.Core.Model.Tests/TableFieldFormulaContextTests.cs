namespace FreeW.Core.Model.Tests;

public sealed class TableFieldFormulaContextTests
{
    [Fact]
    public void BookmarkedTables_ResolveCellsRangesAndReferencedFormulas()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var source = Grid(["3", "4"], ["", "6"]);
        source.Rows[0].Cells[0].Paragraphs[0].BookmarkName = "sales";
        document.Blocks.Add(source);
        SetField(source, 1, 0, " =R1C1*2 ", "stale");
        var destination = Grid(["", ""]);
        document.Blocks.Add(destination);
        var cell = SetField(destination, 0, 0, " =sales R2C1+1 ", "cached");
        var range = SetField(destination, 0, 1, " =SUM(sales R1C1:R2C2) ", "cached");

        ComplexFieldEngine.Recompute(document, 1, cell).Should().Be("7");
        ComplexFieldEngine.Recompute(document, 1, range).Should().Be("19");
        var body = Run.ComplexFieldRun(" =sales R1C2 ", "cached");
        var paragraph = new Paragraph();
        paragraph.Runs.Add(body);
        document.Blocks.Add(paragraph);
        ComplexFieldEngine.Recompute(document, 2, body).Should().Be("4");
    }

    [Fact]
    public void BookmarkedTables_MissingTargetsAndCrossTableCyclesKeepCachedResults()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var first = Grid([""]);
        var second = Grid([""]);
        first.Rows[0].Cells[0].Paragraphs[0].BookmarkName = "first";
        second.Rows[0].Cells[0].Paragraphs[0].BookmarkName = "second";
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var field = SetField(first, 0, 0, " =second R1C1 ", "cached");
        SetField(second, 0, 0, " =first R1C1 ", "other");
        ComplexFieldEngine.Recompute(document, 0, field).Should().Be("cached");
        var missing = Run.ComplexFieldRun(" =missing R1C1 ", "missing cache");
        ComplexFieldEngine.Recompute(document, 0, missing).Should().Be("missing cache");
    }

    [Fact]
    public void FormulaBookmarks_ResolveInBodyAndTableAndGuardMissingValues()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("12.5") { BookmarkName = "gross_income" });
        var body = new Paragraph();
        var field = Run.ComplexFieldRun(" =IF(DEFINED(gross_income),gross_income*2,missing) ", "old");
        body.Runs.Add(field);
        document.Blocks.Add(body);
        var table = Grid(["3", ""]);
        document.Blocks.Add(table);
        var tableField = SetField(table, 0, 1, " =A1+gross_income ", "old");

        ComplexFieldEngine.Recompute(document, 1, field).Should().Be("25");
        ComplexFieldEngine.Recompute(document, 2, tableField).Should().Be("15.5");
        document.Blocks[0] = new Paragraph("not numeric") { BookmarkName = "gross_income" };
        ComplexFieldEngine.Recompute(document, 1, field).Should().Be("old");
        var guarded = Run.ComplexFieldRun(" =IF(DEFINED(gross_income),gross_income,7) ", "old");
        body.Runs.Add(guarded);
        ComplexFieldEngine.Recompute(document, 1, guarded).Should().Be("7");
    }

    [Theory]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "-4")]
    [InlineData("(2+3)^2", "25")]
    [InlineData("200*12.5%", "25")]
    [InlineData("IF(AND(2<=3,4<>5),10,20)", "10")]
    [InlineData("IF(OR(1>2,NOT(1=1)),10,20)", "20")]
    [InlineData("IF(TRUE(),3,4)+FALSE()", "3")]
    public void ConditionalExpressions_RespectOperatorPrecedence(string expression, string expected)
    {
        TableFormulaEvaluator.EvaluateLiteralExpression(expression).Should().Be(expected);
    }

    [Fact]
    public void ConditionalExpressions_ResolveCellReferences()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Grid(["10", "20"], ["", ""]);
        document.Blocks.Add(table);
        var field = SetField(table, 1, 0, " =IF(A1<B1,B1-A1,0) ", "old");
        ComplexFieldEngine.Recompute(document, 0, field).Should().Be("10");
        table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Text = "30";
        ComplexFieldEngine.Recompute(document, 0, field).Should().Be("0");
    }

    [Theory]
    [InlineData("ABS(-12)", "12")]
    [InlineData("INT(-1.2)", "-2")]
    [InlineData("SIGN(-3)+SIGN(0)+SIGN(7)", "0")]
    [InlineData("MOD(-7,3)", "2")]
    [InlineData("MOD(7,-3)", "-2")]
    [InlineData("ROUND(12.345,2)", "12.35")]
    [InlineData("ROUND(-125,-1)", "-130")]
    [InlineData("ABS(INT(-2.2))+ROUND(1.25,1)", "4.3")]
    public void ScalarFunctions_EvaluateLiteralExpressions(string expression, string expected)
    {
        TableFormulaEvaluator.EvaluateLiteralExpression(expression).Should().Be(expected);
    }

    [Fact]
    public void ScalarFunctions_UseOwningCellsAndPreserveUnsupportedResults()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Grid(["-12", "3"], ["", ""]);
        document.Blocks.Add(table);
        var field = SetField(table, 1, 0, " =ROUND(ABS(A1)/B1,0) ", "old");
        var invalid = SetField(table, 1, 1, " =MOD(A1,0) ", "cached");

        ComplexFieldEngine.Recompute(document, 0, field).Should().Be("4");
        ComplexFieldEngine.Recompute(document, 0, invalid).Should().Be("cached");
        TableFormulaEvaluator.EvaluateLiteralExpression("ROUND(1,99)").Should().Be("!Syntax Error");
    }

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
