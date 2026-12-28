using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Edits that cut through a table, each run in Excel through COM on a table at B2:D5 (Region,
/// Product, Revenue, three rows) and compared with FreeX.
/// </summary>
public sealed class TableCellEditExcelParityTests
{
    public static TheoryData<string, string, string, string> TableShifts() => new()
    {
        // edit, table range, headers, first data row
        { "delete B4 up", "B2:D4", "Region,Product,Revenue", "East,Pears,97" },
        { "delete B4:D4 up", "B2:D4", "Region,Product,Revenue", "East,Pears,97" },
        { "delete C3 left", "B2:C5", "Region,Revenue", "East,97" },
        { "delete C2:C5 left", "B2:C5", "Region,Revenue", "East,97" },
        { "delete B2:B5 left", "B2:C5", "Product,Revenue", "Pears,97" },
        { "delete B3:D5 up", "B2:D3", "Region,Product,Revenue", ",," },
        { "insert B4:D4 down", "B2:D6", "Region,Product,Revenue", "East,Pears,97" },
        { "insert B3:D3 down", "B2:D6", "Region,Product,Revenue", ",," },
        { "insert C2:C5 right", "B2:E5", "Region,Column1,Product,Revenue", "East,,Pears,97" },
    };

    [Theory]
    [MemberData(nameof(TableShifts))]
    public void InsertOrDeleteCellsInsideATable_ActsOnTableRowsAndColumns(string edit, string range, string headers, string firstRow)
    {
        using var session = CreateSessionWithTable(out var sheet);

        Run(session, sheet.Id, edit).Success.Should().BeTrue();

        Describe(sheet).Should().Be($"{range} {headers} {firstRow}");
    }

    [Theory]
    [InlineData("insert B4 down")]
    [InlineData("insert A4:D4 down")]
    [InlineData("insert C3 right")]
    [InlineData("delete A3 left")]
    [InlineData("insert C1 down")]
    public void ShiftsThatWouldTearATable_AreStillRefused(string edit)
    {
        using var session = CreateSessionWithTable(out var sheet);

        Run(session, sheet.Id, edit).Success.Should().BeFalse();

        Describe(sheet).Should().Be("B2:D5 Region,Product,Revenue East,Pears,97");
    }

    [Fact]
    public void InsertingTwoColumns_NamesThemWithTheLowestFreeNumbers()
    {
        using var session = CreateSessionWithTable(out var sheet);

        Run(session, sheet.Id, "insert C2:C5 right").Success.Should().BeTrue();
        Run(session, sheet.Id, "insert C2:C5 right").Success.Should().BeTrue();

        Describe(sheet).Should().StartWith("B2:F5 Region,Column2,Column1,Product,Revenue");
    }

    [Fact]
    public void DeletingTheHeadersSheetRow_IsRefused_ButDeletingTheWholeTableIsNot()
    {
        using var session = CreateSessionWithTable(out var sheet);

        var refused = session.DeleteRows(2);
        refused.Success.Should().BeFalse();
        refused.EditResult.ErrorMessage.Should().Be("This won't work because it would move cells in a table on your worksheet.");
        Describe(sheet).Should().Be("B2:D5 Region,Product,Revenue East,Pears,97");

        session.DeleteRows(2, 4).Success.Should().BeTrue();
        sheet.StructuredTables.Should().BeEmpty();
    }

    [Fact]
    public void AMultiCellArrayFormulaInATable_IsRefused()
    {
        using var session = CreateSessionWithTable(out var sheet);
        session.SelectRange(GridRange.Parse("C3:C4", sheet.Id));

        var result = session.CommitArrayFormulaAcrossSelection("=1");

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("Multi-cell array formulas aren't allowed in tables.");
    }

    [Fact]
    public void AMultiCellArrayFormulaBesideATable_DoesNotGrowTheTable()
    {
        using var session = CreateSessionWithTable(out var sheet);
        session.SelectRange(GridRange.Parse("E3:E4", sheet.Id));

        session.CommitArrayFormulaAcrossSelection("=1").Success.Should().BeTrue();

        sheet.StructuredTables.Single().Range.Should().Be(GridRange.Parse("B2:D5", sheet.Id));
    }

    [Theory]
    [InlineData("C2", "Region", "Region,Region2,Revenue")]
    [InlineData("B2", "Revenue", "Revenue,Product,Revenue2")]
    [InlineData("D2", "product", "Region,Product,product2")]
    [InlineData("C2", "", "Region,Column1,Revenue")]
    public void TypingAHeader_NamesColumnsLeftToRight(string cell, string text, string headers)
    {
        using var session = CreateSessionWithTable(out var sheet);
        session.SelectCell(CellAddress.Parse(cell, sheet.Id));

        session.CommitCellText(text).Success.Should().BeTrue();

        string.Join(",", sheet.StructuredTables.Single().Columns.Select(column => column.Name)).Should().Be(headers);
    }

    [Fact]
    public void ClearingTwoHeaders_NamesThemColumn1AndColumn2()
    {
        using var session = CreateSessionWithTable(out var sheet);
        session.SelectCell(CellAddress.Parse("C2", sheet.Id));
        session.CommitCellText("").Success.Should().BeTrue();
        session.SelectCell(CellAddress.Parse("D2", sheet.Id));
        session.CommitCellText("").Success.Should().BeTrue();

        string.Join(",", sheet.StructuredTables.Single().Columns.Select(column => column.Name)).Should().Be("Region,Column1,Column2");
    }

    private static WorkbookCellEditResult Run(WorkbookSession session, SheetId id, string edit)
    {
        var parts = edit.Split(' ');
        var range = GridRange.Parse(parts[1].Contains(':') ? parts[1] : parts[1] + ":" + parts[1], id);
        session.SelectRange(range);
        return (parts[0], parts[2]) switch
        {
            ("insert", "down") => session.InsertSelectedCells(InsertCellsShiftDirection.Down).EditResult,
            ("insert", _) => session.InsertSelectedCells(InsertCellsShiftDirection.Right).EditResult,
            ("delete", "up") => session.DeleteSelectedCells(DeleteCellsShiftDirection.Up).EditResult,
            _ => session.DeleteSelectedCells(DeleteCellsShiftDirection.Left).EditResult,
        };
    }

    private static string Describe(Sheet sheet)
    {
        var table = sheet.StructuredTables.Single();
        var range = table.Range;
        var firstRow = Enumerable.Range((int)range.Start.Col, (int)range.ColCount)
            .Select(col => sheet.GetValue(range.Start.Row + 1, (uint)col) switch
            {
                TextValue text => text.Value,
                NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => "",
            });
        return $"{range.Start.ToA1()}:{range.End.ToA1()} {string.Join(",", table.Columns.Select(column => column.Name))} {string.Join(",", firstRow)}";
    }

    private static WorkbookSession CreateSessionWithTable(out Sheet sheet)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var id = sheet.Id;
        string[][] rows = [["Region", "Product", "Revenue"], ["East", "Pears", "97"], ["West", "Apples", "55"], ["North", "Pears", "83"]];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                sheet.SetCell(
                    new CellAddress(id, (uint)r + 2, (uint)c + 2),
                    r > 0 && c == 2 ? new NumberValue(double.Parse(rows[r][c])) : new TextValue(rows[r][c]));
            }
        }

        session.ExecuteCommandPreservingSelection(new CreateStructuredTableCommand(id, GridRange.Parse("B2:D5", id))).Success.Should().BeTrue();
        return session;
    }
}
