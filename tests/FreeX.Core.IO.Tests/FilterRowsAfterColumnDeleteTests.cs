using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: with AutoFilter criteria on Score (B) and Grade (C), deleting column B drops
/// the Score criterion, and the rows only it hid are shown again; Grade's criterion still hides
/// its rows. FreeX dropped the criterion but left its rows hidden, and saved them hidden.
/// </summary>
public sealed class FilterRowsAfterColumnDeleteTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void DeletingAFilteredColumn_ShowsTheRowsOnlyItsCriterionHid_InTheSavedFileToo_AndUndoHidesThemAgain()
    {
        var workbook = new Workbook("filter");
        var sheet = workbook.AddSheet("Filter");
        var context = new TestCommandContext(workbook);
        string[] names = ["ann", "bob", "cid", "dee", "eve", "fay", "gus", "hal"];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Name"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Score"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Grade"));
        for (uint i = 0; i < 8; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 1), new TextValue(names[i]));
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 2), new NumberValue(40 + i * 13 % 60));
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 3), new TextValue(new[] { "A", "B", "C" }[i % 3]));
        }

        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:C9", null);
        var range = GridRange.Parse("A1:C9", sheet.Id);
        new FilterCommand(sheet.Id, range, 1, ["53", "66", "79"]).Apply(context).Success.Should().BeTrue();
        new FilterCommand(sheet.Id, range, 2, ["A", "C"]).Apply(context).Success.Should().BeTrue();
        HiddenRows(sheet).Should().Equal([2u, 3, 6, 7, 8, 9], "Score keeps rows 3-5 and Grade keeps rows 2, 4, 5, 7, 8");

        var delete = new DeleteColumnsCommand(sheet.Id, 2);
        delete.Apply(context).Success.Should().BeTrue();

        HiddenRows(sheet).Should().Equal([3u, 6, 9], "only Grade's criterion is left, hiding the B grades");
        var saved = Save(workbook);
        SavedHiddenRows(saved).Should().Equal([3u, 6, 9]);
        new XlsxFileAdapter().Load(new MemoryStream(saved)).GetSheet("Filter")!.FilterHiddenRows.Order()
            .Should().Equal([3u, 6, 9], "the file reopens with the same rows hidden");

        delete.Revert(context);
        HiddenRows(sheet).Should().Equal([2u, 3, 6, 7, 8, 9], "undo brings back the Score criterion's rows");
        SavedHiddenRows(Save(workbook)).Should().Equal([2u, 3, 6, 7, 8, 9]);
    }

    /// <summary>
    /// Checked in Excel: deleting every column of a filtered range (A:C), or of a filtered table,
    /// removes the AutoFilter (or the table) and shows every row its criteria hid; a row hidden by
    /// hand stays hidden.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingEveryFilteredColumn_ShowsEveryFilteredRow_KeepsRowsHiddenByHand_AndUndoBringsTheFilterBack(bool table)
    {
        var workbook = new Workbook("filter");
        var sheet = workbook.AddSheet("Filter");
        var context = new TestCommandContext(workbook);
        string[] headers = ["Name", "Score", "Grade"];
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue(headers[col - 1]));
        for (uint i = 0; i < 8; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 1), new TextValue($"n{i}"));
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 2), new NumberValue(40 + i * 13 % 60));
            sheet.SetCell(new CellAddress(sheet.Id, i + 2, 3), new TextValue(new[] { "A", "B", "C" }[i % 3]));
        }

        var range = GridRange.Parse("A1:C9", sheet.Id);
        if (table)
        {
            var model = new StructuredTableModel { Id = 1, Name = "T", DisplayName = "T", Range = range, HasAutoFilter = true };
            for (uint col = 1; col <= 3; col++)
                model.Columns.Add(new StructuredTableColumnModel((int)col, headers[col - 1]));
            sheet.StructuredTables.Add(model);
        }
        else
        {
            sheet.AutoFilter = new WorksheetAutoFilterModel("A1:C9", null);
        }

        new FilterCommand(sheet.Id, range, 2, ["A", "C"]).Apply(context).Success.Should().BeTrue();
        sheet.HiddenRows.Add(11);
        HiddenRows(sheet, 12).Should().Equal([3u, 6, 9, 11], "Grade hides the B grades, and row 11 is hidden by hand");

        var delete = new DeleteColumnsCommand(sheet.Id, 1, 3);
        delete.Apply(context).Success.Should().BeTrue();

        HiddenRows(sheet, 12).Should().Equal([11u], "the filter went with its columns; the row hidden by hand stays hidden");
        var reopened = new XlsxFileAdapter().Load(new MemoryStream(Save(workbook))).GetSheet("Filter")!;
        HiddenRows(reopened, 12).Should().Equal([11u], "the file reopens the same way");

        delete.Revert(context);
        HiddenRows(sheet, 12).Should().Equal([3u, 6, 9, 11], "undo brings back the filter and the rows it hid");
        AutoFilterRangeResolver.TryGetEffectiveAutoFilterRange(sheet, out var restored).Should().BeTrue();
        restored.Should().Be(range);
        HiddenRows(new XlsxFileAdapter().Load(new MemoryStream(Save(workbook))).GetSheet("Filter")!, 12)
            .Should().Equal([3u, 6, 9, 11]);
    }

    private static List<uint> HiddenRows(Sheet sheet, int last = 9) =>
        Enumerable.Range(2, last - 1).Select(row => (uint)row).Where(row => sheet.IsRowEffectivelyHidden(row)).ToList();

    private static List<uint> SavedHiddenRows(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Descendants(S + "row")
            .Where(row => (string?)row.Attribute("hidden") is "1" or "true")
            .Select(row => (uint)row.Attribute("r")!)
            .ToList();
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
