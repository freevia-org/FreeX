using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Typing over a pivot's caption renames it, as in Excel. Each case was run in Excel through COM on
/// a compact pivot at A3 with Region on rows, Product on columns and Sum of Revenue as the value:
/// A3 renames the value field, A4 the "Row Labels" caption, B3 the "Column Labels" caption, and A8
/// or D4 "Grand Total". A blank name and a value name that a source field already has are refused
/// with Excel's messages.
/// </summary>
public sealed class PivotCaptionRenameTests
{
    [Theory]
    [InlineData("A3", "Total Rev")]
    [InlineData("A4", "Regions")]
    [InlineData("B3", "Products")]
    [InlineData("A8", "All")]
    [InlineData("D4", "All")]
    public void TypingOverACaption_RenamesIt(string cell, string text)
    {
        var (workbook, sheet, pivot) = CreatePivot();

        var outcome = new RenamePivotCaptionCommand(sheet.Id, At(sheet, cell), text).Apply(Ctx(workbook));

        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetValue(At(sheet, cell).Row, At(sheet, cell).Col).Should().Be(new TextValue(text));
        switch (cell)
        {
            case "A3":
                pivot.DataFields.Single().Name.Should().Be(text);
                break;
            case "A4":
                pivot.RowHeaderCaption.Should().Be(text);
                break;
            case "B3":
                pivot.ColumnHeaderCaption.Should().Be(text);
                break;
            default:
                pivot.GrandTotalCaption.Should().Be(text);
                sheet.GetValue(8, 1).Should().Be(new TextValue(text));
                sheet.GetValue(4, 4).Should().Be(new TextValue(text));
                break;
        }
    }

    [Fact]
    public void Undo_PutsTheCaptionBack()
    {
        var (workbook, sheet, pivot) = CreatePivot();
        var before = Snapshot(sheet);
        var command = new RenamePivotCaptionCommand(sheet.Id, At(sheet, "A4"), "Regions");

        command.Apply(Ctx(workbook)).Success.Should().BeTrue();
        command.Revert(Ctx(workbook));

        pivot.RowHeaderCaption.Should().BeNull();
        Snapshot(sheet).Should().Equal(before);
    }

    [Fact]
    public void ARenamedCaption_SurvivesARefresh()
    {
        var (workbook, sheet, pivot) = CreatePivot();
        new RenamePivotCaptionCommand(sheet.Id, At(sheet, "B3"), "Products").Apply(Ctx(workbook)).Success.Should().BeTrue();

        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(Ctx(workbook)).Success.Should().BeTrue();

        sheet.GetValue(3, 2).Should().Be(new TextValue("Products"));
    }

    [Theory]
    [InlineData("A3", "  ", "Cannot enter a null value as an item or field name in a PivotTable report.")]
    [InlineData("A3", "Revenue", "PivotTable field name already exists.")]
    [InlineData("A3", "region", "PivotTable field name already exists.")]
    [InlineData("B5", "9", "We can't change this part of the PivotTable.")]
    [InlineData("E8", "9", "We can't change this part of the PivotTable.")]
    public void RefusedRenames_LeaveTheReportAlone(string cell, string text, string message)
    {
        var (workbook, sheet, pivot) = CreatePivot();
        var before = Snapshot(sheet);

        var outcome = new RenamePivotCaptionCommand(sheet.Id, At(sheet, cell), text).Apply(Ctx(workbook));

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Be(message);
        Snapshot(sheet).Should().Equal(before);
        pivot.DataFields.Single().Name.Should().Be("Sum of Revenue");
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreatePivot()
    {
        var workbook = new Workbook("Book");
        var data = workbook.AddSheet("Data");
        string[][] rows =
        [
            ["Region", "Product", "Revenue"],
            ["East", "Pears", "97"],
            ["West", "Apples", "55"],
            ["North", "Pears", "83"],
        ];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                ScalarValue value = r > 0 && c == 2 ? new NumberValue(double.Parse(rows[r][c])) : new TextValue(rows[r][c]);
                data.SetCell(new CellAddress(data.Id, (uint)r + 1, (uint)c + 1), value);
            }
        }

        var sheet = workbook.AddSheet("Pivot");
        var ctx = Ctx(workbook);
        new AddPivotTableCommand(
            sheet.Id,
            GridRange.Parse("A1:C4", data.Id),
            GridRange.Parse("A3:D8", sheet.Id),
            "PT1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2]).Apply(ctx).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.ReportLayout = PivotReportLayout.Compact;
        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();
        string.Join("|", Snapshot(sheet)).Should().StartWith(
            "||||||||Sum of Revenue|Column Labels|||Row Labels|Apples|Pears|Grand Total|East||97|97|North||83|83|West|55||55|Grand Total|55|180|235");
        return (workbook, sheet, pivot);
    }

    private static List<string> Snapshot(Sheet sheet)
    {
        var values = new List<string>();
        for (uint row = 1; row <= 9; row++)
            for (uint col = 1; col <= 4; col++)
                values.Add(sheet.GetValue(row, col) switch
                {
                    TextValue text => text.Value,
                    NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _ => "",
                });
        return values;
    }

    private static CellAddress At(Sheet sheet, string a1) => CellAddress.Parse(a1, sheet.Id);

    private static TestCommandContext Ctx(Workbook workbook) => new(workbook);

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
