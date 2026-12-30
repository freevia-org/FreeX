namespace FreeW.Core.Model.Tests;

public class TableFormulaEvaluatorTests
{
    [Fact]
    public void MergedCells_ResolveLogicalReferencesAndCountEachCellOnce()
    {
        var table = Grid(["10", "20"], ["", "", ""]);
        table.Rows[0].Cells[0].GridSpan = 2;

        TableFormulaEvaluator.Evaluate(table, 1, 0, new("=SUM(A1:C1)"))
            .Should().Be("30");
        TableFormulaEvaluator.Evaluate(table, 1, 0, new("=C1+B1"))
            .Should().Be("30");
        TableFormulaEvaluator.Evaluate(table, 0, 0, new("=SUM(RIGHT)"))
            .Should().Be("20");
        TableLayoutOperations.BuildFormulaRun(table, 0, 1, new("=SUM(LEFT)"))
            .Text.Should().Be("10");
    }

    [Fact]
    public void SkippedLeadingColumns_ShiftFormulaReferences()
    {
        var table = Grid(["12", "8"], ["", "", ""]);
        table.Rows[0].GridBefore = 1;

        TableFormulaEvaluator.Evaluate(table, 1, 0, new("=B1+C1"))
            .Should().Be("20");
        TableFormulaEvaluator.Evaluate(table, 1, 2, new("=SUM(ABOVE)"))
            .Should().Be("8");
    }

    [Fact]
    public void ExplicitRangesAndReferences_EvaluateWithArithmeticAndFormatting()
    {
        var table = Grid(["10", "20"], ["30", "40"], ["", ""]);

        TableFormulaEvaluator.Evaluate(table, 2, 0, new TableFormulaField("=SUM(a1:b2)", "0.00"))
            .Should().Be("100.00");
        TableFormulaEvaluator.Evaluate(table, 2, 0, new TableFormulaField("=(A1+B1)*2-B2/2"))
            .Should().Be("40");
        TableFormulaEvaluator.Evaluate(table, 2, 0, new TableFormulaField("=MAX(B2:A1)+MIN(A1,B1)"))
            .Should().Be("50");
    }

    [Fact]
    public void Aggregates_HandleMultipleRangesAndMultiLetterColumns()
    {
        var cells = Enumerable.Repeat("", 27).ToArray();
        cells[0] = "2";
        cells[25] = "4";
        cells[26] = "6";
        var table = Grid(cells, Enumerable.Repeat("", 27).ToArray());

        TableFormulaEvaluator.Evaluate(table, 1, 0, new TableFormulaField("=AVERAGE(A1, Z1:AA1)"))
            .Should().Be("4");
        TableFormulaEvaluator.Evaluate(table, 1, 0, new TableFormulaField("=COUNT(Z1:AA1)"))
            .Should().Be("2");
        TableFormulaEvaluator.Evaluate(table, 1, 0, new TableFormulaField("=PRODUCT(Z1:AA1)"))
            .Should().Be("24");
    }

    [Theory]
    [InlineData("=A0")]
    [InlineData("=A3")]
    [InlineData("=SUM(A1:C2)")]
    [InlineData("=SUM(A1:)")]
    [InlineData("=ZZZZZZZZZZZZZZZZ1")]
    [InlineData("=A99999999999999999999")]
    [InlineData("=UNKNOWN(A1)")]
    [InlineData("=1/0")]
    public void InvalidReferencesAndExpressions_ReturnSyntaxError(string expression)
    {
        var table = Grid(["10", "20"], ["30", ""]);
        TableFormulaEvaluator.Evaluate(table, 1, 1, new TableFormulaField(expression))
            .Should().Be("!Syntax Error");
    }

    [Fact]
    public void ReferencedFormula_RecalculatesAndRejectsCircularDependencies()
    {
        var table = Grid(["", "", ""]);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Clear();
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.TableFormulaFieldRun(new("=B1+1"), "999"));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Clear();
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(Run.TableFormulaFieldRun(new("=2*3"), "999"));

        TableFormulaEvaluator.Evaluate(table, 0, 2, new TableFormulaField("=A1+1"))
            .Should().Be("8");

        table.Rows[0].Cells[1].Paragraphs[0].Runs.Clear();
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(Run.TableFormulaFieldRun(new("=A1")));
        TableFormulaEvaluator.Evaluate(table, 0, 2, new TableFormulaField("=A1"))
            .Should().Be("!Syntax Error");
        TableFormulaEvaluator.Evaluate(table, 0, 2, new TableFormulaField("=C1"))
            .Should().Be("!Syntax Error");
    }

    // Build a table whose cell texts are taken row-major from the given grid.
    private static Table Grid(params string[][] rows)
    {
        var table = new Table();
        foreach (var cells in rows)
        {
            var row = new TableRow();
            foreach (var text in cells)
                row.Cells.Add(new TableCell(text));
            table.Rows.Add(row);
        }
        return table;
    }

    [Fact]
    public void Sum_Above_AddsNumericCellsInTheColumn()
    {
        var table = Grid(["10"], ["20"], ["30"], [""]);
        var formula = new TableFormulaField("=SUM(ABOVE)");

        // Formula sits in the last row (index 3); it sums the three cells above it.
        TableFormulaEvaluator.Evaluate(table, 3, 0, formula).Should().Be("60");
    }

    [Fact]
    public void Sum_Left_AddsNumericCellsInTheRow()
    {
        var table = Grid(["1", "2", "3", ""]);
        var formula = new TableFormulaField("=SUM(LEFT)");

        TableFormulaEvaluator.Evaluate(table, 0, 3, formula).Should().Be("6");
    }

    [Fact]
    public void PositionalArguments_CanBeCombinedWithEachOtherAndExpressions()
    {
        var table = Grid(["10", "20", "30"], ["1", "2", "3"], ["4", "5", ""]);

        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(LEFT, ABOVE)")).Should().Be("42");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(left, 7, A1, ABOVE)")).Should().Be("59");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=COUNT(LEFT, ABOVE)")).Should().Be("4");
    }

    [Fact]
    public void PositionalArguments_ExcludeContiguousRepeatingHeaderRows()
    {
        var table = Grid(["100", "200"], ["300", "400"], ["1", "2"], ["3", ""]);
        table.Rows[0].IsRepeatingHeader = true;
        table.Rows[1].IsRepeatingHeader = true;

        TableFormulaEvaluator.Evaluate(table, 3, 1, new("=SUM(LEFT, ABOVE)")).Should().Be("5");
        TableFormulaEvaluator.Evaluate(table, 0, 0, new("=SUM(BELOW)")).Should().Be("4");
        TableFormulaEvaluator.Evaluate(table, 1, 1, new("=SUM(LEFT)")).Should().Be("0");
        TableFormulaEvaluator.Evaluate(table, 3, 1, new("=SUM(A1:A3)")).Should().Be("401");
    }

    [Fact]
    public void WordReferences_SupportCellsRangesRowsColumnsAndCurrentAxes()
    {
        var table = Grid(["1", "2", "3"], ["4", "5", "6"], ["7", "8", ""]);

        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=R1C2+R2C3")).Should().Be("8");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(R1C1:R2C2)")).Should().Be("12");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(R2)")).Should().Be("15");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(C2)")).Should().Be("15");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(R)+SUM(C)")).Should().Be("24");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(R1C1:R3C3)")).Should().Be("36");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(A1:C3)")).Should().Be("36");
        TableFormulaEvaluator.Evaluate(table, 2, 2, new("=SUM(C1:C2)")).Should().Be("9");
    }

    [Fact]
    public void Average_Above_AveragesTheColumn()
    {
        var table = Grid(["2"], ["4"], ["6"], [""]);
        var formula = new TableFormulaField("=AVERAGE(ABOVE)");

        TableFormulaEvaluator.Evaluate(table, 3, 0, formula).Should().Be("4");
    }

    [Fact]
    public void Count_Above_CountsNumericCells()
    {
        var table = Grid(["5"], ["7"], ["9"], [""]);
        var formula = new TableFormulaField("=COUNT(ABOVE)");

        TableFormulaEvaluator.Evaluate(table, 3, 0, formula).Should().Be("3");
    }

    [Fact]
    public void Product_Left_MultipliesTheRow()
    {
        var table = Grid(["2", "3", "4", ""]);
        var formula = new TableFormulaField("=PRODUCT(LEFT)");

        TableFormulaEvaluator.Evaluate(table, 0, 3, formula).Should().Be("24");
    }

    [Fact]
    public void MaxAndMin_Above_PickExtremes()
    {
        var table = Grid(["3"], ["9"], ["1"], [""]);

        TableFormulaEvaluator.Evaluate(table, 3, 0, new TableFormulaField("=MAX(ABOVE)")).Should().Be("9");
        TableFormulaEvaluator.Evaluate(table, 3, 0, new TableFormulaField("=MIN(ABOVE)")).Should().Be("1");
    }

    [Fact]
    public void Range_StopsAtFirstNonNumericCell()
    {
        // A header label terminates the ABOVE range, matching Word: only the contiguous numbers count.
        var table = Grid(["Score"], ["10"], ["20"], [""]);
        var formula = new TableFormulaField("=SUM(ABOVE)");

        TableFormulaEvaluator.Evaluate(table, 3, 0, formula).Should().Be("30");
    }

    [Fact]
    public void NumericCells_ToleranceCurrencyAndThousands()
    {
        var table = Grid(["$1,200.50"], ["$2,000.00"], [""]);
        var formula = new TableFormulaField("=SUM(ABOVE)", "#,##0.00");

        TableFormulaEvaluator.Evaluate(table, 2, 0, formula).Should().Be("3,200.50");
    }

    [Fact]
    public void PlainArithmeticExpression_IsEvaluated()
    {
        var table = Grid([""]);
        var formula = new TableFormulaField("=2*(3+4)");

        TableFormulaEvaluator.Evaluate(table, 0, 0, formula).Should().Be("14");
    }

    [Fact]
    public void LiteralExpression_UsesSameBoundedParserAndNumberFormatting()
    {
        TableFormulaEvaluator.EvaluateLiteralExpression("2*(3+4)", "0.00")
            .Should().Be("14.00");
        TableFormulaEvaluator.EvaluateLiteralExpression("2 +* 3")
            .Should().Be("!Syntax Error");
    }

    [Fact]
    public void NumberFormat_AppliesPicture()
    {
        var table = Grid(["1234.5"], [""]);
        var formula = new TableFormulaField("=SUM(ABOVE)", "#,##0.00");

        TableFormulaEvaluator.Evaluate(table, 1, 0, formula).Should().Be("1,234.50");
    }

    [Fact]
    public void GeneralFormat_DropsTrailingZeros()
    {
        var table = Grid(["1.5"], ["1.5"], [""]);
        var formula = new TableFormulaField("=SUM(ABOVE)");

        TableFormulaEvaluator.Evaluate(table, 2, 0, formula).Should().Be("3");
    }

    [Fact]
    public void SyntaxError_ReturnsWordErrorMarker()
    {
        var table = Grid([""]);
        var formula = new TableFormulaField("=2 +* 3");

        TableFormulaEvaluator.Evaluate(table, 0, 0, formula).Should().Be("!Syntax Error");
    }

    [Fact]
    public void BareExpression_StripsLeadingEquals()
    {
        new TableFormulaField("=SUM(ABOVE)").BareExpression.Should().Be("SUM(ABOVE)");
        new TableFormulaField("SUM(LEFT)").BareExpression.Should().Be("SUM(LEFT)");
    }

    // The expression text comes straight out of a w:instrText field instruction in an opened .docx,
    // and the arithmetic parser recurses one stack frame per nesting level. Without a depth cap a
    // crafted document overflows the stack, and StackOverflowException is uncatchable — it kills the
    // process instead of surfacing as the FormatException the evaluator already renders as
    // "!Syntax Error". Verified to abort the test host when the cap is removed.
    [Fact]
    public void Evaluate_DeeplyNestedParentheses_ReportsSyntaxErrorInsteadOfOverflowingTheStack()
    {
        var table = Grid(["1"], [""]);
        var expression = "=" + new string('(', 50_000) + "1" + new string(')', 50_000);

        TableFormulaEvaluator.Evaluate(table, 1, 0, new TableFormulaField(expression))
            .Should().Be("!Syntax Error");
    }

    [Fact]
    public void Evaluate_DeeplyChainedUnarySigns_ReportsSyntaxErrorInsteadOfOverflowingTheStack()
    {
        var table = Grid(["1"], [""]);
        var expression = "=" + new string('-', 50_000) + "1";

        TableFormulaEvaluator.Evaluate(table, 1, 0, new TableFormulaField(expression))
            .Should().Be("!Syntax Error");
    }

    [Fact]
    public void Evaluate_OrdinaryNestedParentheses_StillEvaluates()
    {
        var table = Grid(["1"], [""]);

        // The cap must not reject expressions a real document would contain.
        TableFormulaEvaluator.Evaluate(table, 1, 0, new TableFormulaField("=((2+3)*(4-1))"))
            .Should().Be("15");
    }
}
