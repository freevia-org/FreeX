namespace FreeW.Core.Model.Tests;

public sealed class TableFormulaRefreshTests
{
    [Fact]
    public void CellParagraphSplice_RefreshesAndRestoresDependentFormula()
    {
        var table = Table.Create(2, 1);
        SetText(table, 0, 0, "4");
        var formula = SetFormula(table, 1, 0, "=A1*2", "8");
        var bus = new DocumentCommandBus(new Context(new TextDocument { Blocks = { table } }));

        bus.Execute(new SpliceCellParagraphsCommand(0, 0, 0, 0, 1, [new Paragraph("6")]));
        formula.Text.Should().Be("12");
        bus.Undo().Should().BeTrue();
        formula.Text.Should().Be("8");
        bus.Redo().Should().BeTrue();
        formula.Text.Should().Be("12");
    }

    [Fact]
    public void SplitWithDeletedSelection_RefreshesDependentFormula()
    {
        var table = Table.Create(2, 1);
        SetText(table, 0, 0, "123");
        var formula = SetFormula(table, 1, 0, "=A1*2", "246");
        var bus = new DocumentCommandBus(new Context(new TextDocument { Blocks = { table } }));
        bus.Execute(new SplitTableCellParagraphCommand(0, new TableParagraphAddress(0, 0, 0), 1, 2));
        formula.Text.Should().Be("26");
        bus.Undo().Should().BeTrue();
        formula.Text.Should().Be("246");
    }

    [Fact]
    public void CellEdit_RefreshesDependentResultsOnly_AndRestoresThemWithHistory()
    {
        var table = Table.Create(4, 2);
        SetText(table, 0, 0, "10");
        SetText(table, 1, 0, "20");
        SetText(table, 0, 1, "7");
        var sum = SetFormula(table, 2, 0, "=SUM(ABOVE)", "30");
        var dependent = SetFormula(table, 3, 0, "=A3*2", "60");
        var unrelated = SetFormula(table, 1, 1, "=B1+1", "imported");
        var locked = SetFormula(table, 2, 1, "=A1+1", "locked");
        locked.FieldLocked = true;
        var unsupported = SetFormula(table, 3, 1, "=UNSUPPORTED(A1)", "original");
        var document = new TextDocument { Blocks = { table } };
        var bus = new DocumentCommandBus(new Context(document));
        var replacement = new Paragraph("15");

        bus.Execute(new SetTableCellContentCommand(0, 0, 0, [replacement]));
        new[] { sum.Text, dependent.Text, unrelated.Text, locked.Text, unsupported.Text }
            .Should().Equal("35", "70", "imported", "locked", "original");
        bus.Undo().Should().BeTrue();
        new[] { sum.Text, dependent.Text }.Should().Equal("30", "60");
        table.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("10");
        bus.Redo().Should().BeTrue();
        new[] { sum.Text, dependent.Text }.Should().Equal("35", "70");
    }

    [Fact]
    public void ParagraphEdit_RefreshesNestedTableWithoutChangingOtherTables()
    {
        var outer = Table.Create(1, 1);
        var nested = Table.Create(2, 1);
        outer.Rows[0].Cells[0].NestedTables.Add(nested);
        SetText(nested, 0, 0, "2");
        var formula = SetFormula(nested, 1, 0, "=SUM(ABOVE)", "2");
        var document = new TextDocument { Blocks = { outer } };
        var bus = new DocumentCommandBus(new Context(document));
        var address = new TableParagraphAddress(0, 0, 0, 0, new TableParagraphAddress(0, 0, 0));

        bus.Execute(new ReplaceTableCellParagraphRunsCommand(0, address, paragraph =>
        {
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("9"));
        }));
        formula.Text.Should().Be("9");
        bus.Undo().Should().BeTrue();
        formula.Text.Should().Be("2");
        bus.Redo().Should().BeTrue();
        formula.Text.Should().Be("9");
    }

    private static void SetText(Table table, int row, int column, string text)
    {
        var paragraph = table.Rows[row].Cells[column].Paragraphs[0];
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run(text));
    }

    private static Run SetFormula(Table table, int row, int column, string expression, string cached)
    {
        var paragraph = table.Rows[row].Cells[column].Paragraphs[0];
        paragraph.Runs.Clear();
        var run = Run.TableFormulaFieldRun(new TableFormulaField(expression), cached);
        paragraph.Runs.Add(run);
        return run;
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
