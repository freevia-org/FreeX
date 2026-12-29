using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Checked in Excel: a filter on A1:C9 sorted by B2:B9 over A4:C8, and a custom view printing
/// A1:D8 and F1:F2. Inserting a row at 3 and a column at B moves the sort to A5:D9 by C2:C10 and the
/// view's print area to A1:E9 and G1:G2. FreeX left both where they were, so the saved file sorted and
/// printed the wrong cells.
/// </summary>
public sealed class FilterSortAndCustomViewFollowInsertsTests
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static GridRange Range(Sheet sheet, uint row1, uint col1, uint row2, uint col2) =>
        new(new CellAddress(sheet.Id, row1, col1), new CellAddress(sheet.Id, row2, col2));

    private static (Workbook Workbook, Sheet Sheet) Build()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:C9", null)
        {
            NativeChildXmls =
            [
                $"<sortState xmlns=\"{Main}\" ref=\"A4:C8\"><sortCondition descending=\"1\" ref=\"B2:B9\" /></sortState>"
            ]
        };
        workbook.CustomViews.Add(new WorkbookCustomView(
            "Print",
            [
                new WorksheetCustomViewState("Data", WorksheetViewMode.Normal, 0, 0, null, null,
                    HiddenRows: [6u], PrintAreas: [Range(sheet, 1, 1, 8, 4), Range(sheet, 1, 6, 2, 6)])
            ]));
        return (workbook, sheet);
    }

    private static (string Ref, string ConditionRef) Sort(Sheet sheet)
    {
        var sortState = XElement.Parse(sheet.AutoFilter!.NativeChildXmls!.Single());
        return ((string)sortState.Attribute("ref")!, (string)sortState.Element(XName.Get("sortCondition", Main))!.Attribute("ref")!);
    }

    [Fact]
    public void RowAndColumnInsert_MoveTheFiltersSortAndTheViewsPrintArea_AsExcelDoes()
    {
        var (workbook, sheet) = Build();
        var ctx = new TestCommandContext(workbook);

        new InsertRowsCommand(sheet.Id, beforeRow: 3, count: 1).Apply(ctx).Success.Should().BeTrue();
        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(ctx).Success.Should().BeTrue();

        Sort(sheet).Should().Be(("A5:D9", "C2:C10"));
        var view = workbook.CustomViews.Single().Sheets.Single();
        view.PrintAreas.Should().Equal(Range(sheet, 1, 1, 9, 5), Range(sheet, 1, 7, 2, 7));
        view.HiddenRows.Should().Equal(7u);
    }

    [Fact]
    public void Undo_PutsTheSortAndThePrintAreaBack()
    {
        var (workbook, sheet) = Build();
        var ctx = new TestCommandContext(workbook);

        var insert = new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1);
        insert.Apply(ctx).Success.Should().BeTrue();
        insert.Revert(ctx);

        Sort(sheet).Should().Be(("A4:C8", "B2:B9"));
        workbook.CustomViews.Single().Sheets.Single().PrintAreas.Should().Equal(Range(sheet, 1, 1, 8, 4), Range(sheet, 1, 6, 2, 6));
    }

    [Fact]
    public void InsertOnAnotherSheet_LeavesTheViewAlone()
    {
        var (workbook, sheet) = Build();
        var other = workbook.AddSheet("Other");

        new InsertRowsCommand(other.Id, beforeRow: 1, count: 2).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        workbook.CustomViews.Single().Sheets.Single().PrintAreas.Should().Equal(Range(sheet, 1, 1, 8, 4), Range(sheet, 1, 6, 2, 6));
    }
}
