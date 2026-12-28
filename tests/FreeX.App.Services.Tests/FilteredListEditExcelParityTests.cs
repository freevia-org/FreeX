using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Edits on a list filtered to Region = East (rows 3, 5 and 7 hidden), each run in Excel through
/// COM on the same list and compared with FreeX. Excel acts only on the visible rows.
/// </summary>
public sealed class FilteredListEditExcelParityTests
{
    private const string Untouched = "East,a,1/West,b,2/East,c,3/West,d,4/East,e,5/West,f,6";

    public static TheoryData<string, string> Edits() => new()
    {
        { "clear contents B2:B7", "East,,1/West,b,2/East,,3/West,d,4/East,,5/West,f,6" },
        { "clear all B2:B7", "East,,1/West,b,2/East,,3/West,d,4/East,,5/West,f,6" },
        { "clear contents B2:C7", "East,,/West,b,2/East,,/West,d,4/East,,/West,f,6" },
        { "ctrl-enter B2:B7", "East,z,1/West,b,2/East,z,3/West,d,4/East,z,5/West,f,6" },
        { "paste E1 B2:B7", "East,p1,1/West,b,2/East,p1,3/West,d,4/East,p1,5/West,f,6" },
        { "delete rows 2:7", "West,b,2/West,d,4/West,f,6/,,/,,/,," },
        { "delete rows 3:5", "East,a,1/West,b,2/West,d,4/East,e,5/West,f,6/,," },
        { "delete cells B2:B4", "West,b,2/West,d,4/East,e,5/West,f,6/,,/,," },
    };

    [Theory]
    [MemberData(nameof(Edits))]
    public void EditsOnAFilteredList_TouchOnlyTheVisibleRows(string edit, string expected)
    {
        using var session = CreateFilteredList(out var sheet);

        Run(session, sheet.Id, edit).Success.Should().BeTrue();

        Rows(sheet).Should().Be(expected);

        session.UndoLastEdit().Success.Should().BeTrue();
        Rows(sheet).Should().Be(Untouched);
    }

    [Fact]
    public void BoldOnAFilteredList_FormatsOnlyTheVisibleRows()
    {
        using var session = CreateFilteredList(out var sheet);
        session.SelectRange(GridRange.Parse("B2:B7", sheet.Id));

        session.SetSelectedRangeBold(true).Success.Should().BeTrue();

        Enumerable.Range(2, 6)
            .Where(row => IsBold(session, sheet, (uint)row))
            .Should().Equal(2, 4, 6);
    }

    [Fact]
    public void WithoutAFilter_HiddenRowsAreStillCleared()
    {
        using var session = CreateFilteredList(out var sheet, filter: false);
        sheet.HiddenRows.Add(3);
        session.SelectRange(GridRange.Parse("B2:B7", sheet.Id));

        session.ClearSelectedRangeContents().Success.Should().BeTrue();

        Rows(sheet).Should().Be("East,,1/West,,2/East,,3/West,,4/East,,5/West,,6");
    }

    private static WorkbookCellEditResult Run(WorkbookSession session, SheetId id, string edit)
    {
        var range = edit.Split(' ')[^1];
        switch (edit[..edit.LastIndexOf(' ')])
        {
            case "clear contents":
                session.SelectRange(GridRange.Parse(range, id));
                return session.ClearSelectedRangeContents();
            case "clear all":
                session.SelectRange(GridRange.Parse(range, id));
                return session.ClearSelectedRangeAll();
            case "ctrl-enter":
                session.SelectRange(GridRange.Parse(range, id));
                return session.CommitCellTextAcrossSelection("z");
            case "paste E1":
                session.SelectCell(CellAddress.Parse("E1", id));
                var copied = session.TryCopySelectedRangeText();
                session.SelectRange(GridRange.Parse(range, id));
                return session.PasteClipboardTextAtActiveCell(copied.Text, clipboardMarker: copied.ClipboardMarker);
            case "delete rows":
                var rows = range.Split(':').Select(uint.Parse).ToArray();
                session.SelectRange(new GridRange(new CellAddress(id, rows[0], 1), new CellAddress(id, rows[1], CellAddress.MaxCol)));
                return session.DeleteSelectedRows().EditResult;
            default:
                session.SelectRange(GridRange.Parse(range, id));
                return session.DeleteSelectedCells(DeleteCellsShiftDirection.Up).EditResult;
        }
    }

    private static bool IsBold(WorkbookSession session, Sheet sheet, uint row) =>
        sheet.GetCell(new CellAddress(sheet.Id, row, 2)) is { } cell && session.Workbook.GetStyle(cell.StyleId).Bold;

    private static string Rows(Sheet sheet) =>
        string.Join("/", Enumerable.Range(2, 6).Select(row => string.Join(",", Enumerable.Range(1, 3).Select(col =>
            sheet.GetValue((uint)row, (uint)col) switch
            {
                TextValue text => text.Value,
                NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => "",
            }))));

    private static WorkbookSession CreateFilteredList(out Sheet sheet, bool filter = true)
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        sheet = session.ActiveSheet;
        var id = sheet.Id;
        object[][] rows = [["Region", "Item", "Qty"], ["East", "a", 1.0], ["West", "b", 2.0], ["East", "c", 3.0], ["West", "d", 4.0], ["East", "e", 5.0], ["West", "f", 6.0]];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                sheet.SetCell(
                    new CellAddress(id, (uint)r + 1, (uint)c + 1),
                    rows[r][c] is double number ? new NumberValue(number) : new TextValue((string)rows[r][c]));
            }
        }

        sheet.SetCell(CellAddress.Parse("E1", id), new TextValue("p1"));
        if (filter)
            session.ExecuteCommandPreservingSelection(new FilterCommand(id, GridRange.Parse("A1:C7", id), 0, ["East"])).Success.Should().BeTrue();
        return session;
    }
}
