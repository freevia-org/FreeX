using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Cell commands treat a pivot report as Excel does. Each case below was run in Excel through COM
/// on a pivot with a Filters area in A1:B1 and its body in A3:B7. Typing over a value, pasting,
/// filling, cutting, clearing part of the report, Remove Duplicates, and inserting or deleting rows,
/// columns or cells through it are refused. Clearing or deleting the whole report removes the pivot,
/// and inserting rows or columns above or beside it moves it. FreeX used to apply all of these to
/// the report's cells as plain cells, leaving a report that no longer matched its pivot.
/// </summary>
public sealed class PivotReportCellEditGuardTests
{
    private const string ChangeMessage =
        "We can't make this change for the selected cells because it will affect a PivotTable. " +
        "Use the field list to change the report. If you are trying to insert or delete cells, " +
        "move the PivotTable and try again.";

    [Fact]
    public void TypingOverAValue_IsRefusedWithExcelsMessage()
    {
        var (workbook, sheet, _) = CreatePivot();
        var before = Snapshot(sheet);

        var outcome = new EditCellsCommand(sheet.Id, At(sheet, "B4"), new NumberValue(5)).Apply(Ctx(workbook));

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Be("We can't change this part of the PivotTable.");
        Snapshot(sheet).Should().Equal(before);
    }

    [Fact]
    public void TypingNextToTheReport_IsAllowed() =>
        Apply(CreatePivot(), (sheet) => new EditCellsCommand(sheet.Id, At(sheet, "C5"), new NumberValue(1)))
            .Success.Should().BeTrue();

    public static TheoryData<string> RefusedEdits() =>
    [
        "paste B5",
        "fill down B4:B6",
        "clear B4",
        "clear body A3:B7",
        "cut B5 to D10",
        "cut D1 to B5",
        "remove duplicates A3:B7",
        "sort A4:B6",
        "delete row 5",
        "delete rows 3:7",
        "insert row 3",
        "insert row 5",
        "delete column B",
        "insert column B",
        "delete cells A5:B5 up",
        "delete cells A5:C5 up",
        "insert cell A5 down",
    ];

    [Theory]
    [MemberData(nameof(RefusedEdits))]
    public void EditsThatWouldSplitOrOverwriteTheReport_AreRefused(string edit)
    {
        var (workbook, sheet, pivot) = CreatePivot();
        var before = Snapshot(sheet);

        var outcome = Build(sheet, edit).Apply(Ctx(workbook));

        outcome.Success.Should().BeFalse(edit);
        outcome.ErrorMessage.Should().Be(ChangeMessage);
        Snapshot(sheet).Should().Equal(before);
        sheet.PivotTables.Should().ContainSingle().Which.Should().BeSameAs(pivot);
    }

    public static TheoryData<string, string> MovingEdits() => new()
    {
        { "insert row 1", "A2:B8" },
        { "insert row 8", "A1:B7" },
        { "insert column A", "B1:C7" },
        { "insert column C", "A1:B7" },
        { "delete row 10", "A1:B7" },
        { "insert cells C3:C4 right", "A1:B7" },
        { "delete cells A8:B8 up", "A1:B7" },
    };

    [Theory]
    [MemberData(nameof(MovingEdits))]
    public void EditsAboveBesideOrBelowTheReport_MoveItWhole(string edit, string report)
    {
        var (workbook, sheet, pivot) = CreatePivot();

        Build(sheet, edit).Apply(Ctx(workbook)).Success.Should().BeTrue(edit);

        sheet.PivotTables.Should().ContainSingle();
        CommandGuards.PivotReportRange(pivot).Should().Be(GridRange.Parse(report, sheet.Id));
    }

    [Theory]
    [InlineData("clear A1:B7")]
    [InlineData("delete rows 1:7")]
    [InlineData("delete rows 1:10")]
    [InlineData("delete columns A:B")]
    public void ClearingOrDeletingTheWholeReport_RemovesThePivot_AndUndoBringsItBack(string edit)
    {
        var (workbook, sheet, pivot) = CreatePivot();
        var ctx = Ctx(workbook);
        var command = Build(sheet, edit);

        command.Apply(ctx).Success.Should().BeTrue(edit);
        sheet.PivotTables.Should().BeEmpty(edit);
        sheet.GetValue(4, 1).Should().NotBe(new TextValue("East"));

        command.Revert(ctx);
        sheet.PivotTables.Should().ContainSingle().Which.Should().BeSameAs(pivot);
        sheet.GetValue(4, 1).Should().Be(new TextValue("East"));
    }

    [Fact]
    public void ClearingTheWholeReport_DropsItsPivotFormatting()
    {
        var (workbook, sheet, _) = CreatePivot();
        sheet.GetCell(3, 1)!.StyleId.Should().NotBe(StyleId.Default, "the pivot style fills the header row");

        new ClearContentsCommand(sheet.Id, GridRange.Parse("A1:B7", sheet.Id)).Apply(Ctx(workbook)).Success.Should().BeTrue();

        (sheet.GetCell(3, 1)?.StyleId ?? StyleId.Default).Should().Be(StyleId.Default);
    }

    private static IWorkbookCommand Build(Sheet sheet, string edit)
    {
        var id = sheet.Id;
        GridRange R(string a1) => GridRange.Parse(a1.Contains(':') ? a1 : $"{a1}:{a1}", id);
        return edit switch
        {
            "paste B5" => new PasteCellsCommand(id, [(At(sheet, "B5"), Cell.FromValue(new NumberValue(1)))]),
            "fill down B4:B6" => new FillCellsCommand(id, R("B4:B6"), FillCellsDirection.Down),
            "clear B4" => new ClearContentsCommand(id, R("B4")),
            "clear body A3:B7" => new ClearContentsCommand(id, R("A3:B7")),
            "clear A1:B7" => new ClearContentsCommand(id, R("A1:B7")),
            "cut B5 to D10" => new MoveRangeCommand(id, R("B5"), At(sheet, "D10")),
            "cut D1 to B5" => new MoveRangeCommand(id, R("D1"), At(sheet, "B5")),
            "remove duplicates A3:B7" => new RemoveDuplicateRowsCommand(id, R("A3:B7")),
            "sort A4:B6" => new SortCommand(id, R("A4:B6"), 1, ascending: false),
            "delete row 5" => new DeleteRowsCommand(id, 5),
            "delete rows 3:7" => new DeleteRowsCommand(id, 3, 5),
            "delete rows 1:7" => new DeleteRowsCommand(id, 1, 7),
            "delete rows 1:10" => new DeleteRowsCommand(id, 1, 10),
            "delete row 10" => new DeleteRowsCommand(id, 10),
            "insert row 1" => new InsertRowsCommand(id, 1),
            "insert row 3" => new InsertRowsCommand(id, 3),
            "insert row 5" => new InsertRowsCommand(id, 5),
            "insert row 8" => new InsertRowsCommand(id, 8),
            "delete column B" => new DeleteColumnsCommand(id, 2),
            "delete columns A:B" => new DeleteColumnsCommand(id, 1, 2),
            "insert column A" => new InsertColumnsCommand(id, 1),
            "insert column B" => new InsertColumnsCommand(id, 2),
            "insert column C" => new InsertColumnsCommand(id, 3),
            "delete cells A5:B5 up" => new DeleteCellsCommand(id, R("A5:B5"), DeleteCellsShiftDirection.Up),
            "delete cells A5:C5 up" => new DeleteCellsCommand(id, R("A5:C5"), DeleteCellsShiftDirection.Up),
            "delete cells A8:B8 up" => new DeleteCellsCommand(id, R("A8:B8"), DeleteCellsShiftDirection.Up),
            "insert cell A5 down" => new InsertCellsCommand(id, R("A5"), InsertCellsShiftDirection.Down),
            "insert cells C3:C4 right" => new InsertCellsCommand(id, R("C3:C4"), InsertCellsShiftDirection.Right),
            _ => throw new ArgumentOutOfRangeException(nameof(edit), edit, null),
        };
    }

    private static CommandOutcome Apply((Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) setup, Func<Sheet, IWorkbookCommand> build) =>
        build(setup.Sheet).Apply(Ctx(setup.Workbook));

    // Excel's probe layout: Product filter in A1:B1, Region rows and Sum of Revenue from A3.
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
        sheet.SetCell(At(sheet, "D1"), new TextValue("x y"));
        var ctx = Ctx(workbook);
        new AddPivotTableCommand(
            sheet.Id,
            GridRange.Parse("A1:C4", data.Id),
            GridRange.Parse("A3:B7", sheet.Id),
            "PT1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2]).Apply(ctx).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.PageFields.Add(new PivotFieldModel(1));
        pivot.TargetRange = GridRange.Parse("A1:B7", sheet.Id);
        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();
        CommandGuards.PivotReportRange(pivot).Should().Be(GridRange.Parse("A1:B7", sheet.Id));
        sheet.GetValue(3, 1).Should().Be(new TextValue("Row Labels"));
        return (workbook, sheet, pivot);
    }

    private static List<string> Snapshot(Sheet sheet)
    {
        var values = new List<string>();
        for (uint row = 1; row <= 12; row++)
            for (uint col = 1; col <= 4; col++)
                values.Add(sheet.GetValue(row, col)?.ToString() ?? "");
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
