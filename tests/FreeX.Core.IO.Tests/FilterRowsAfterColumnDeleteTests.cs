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

    private static List<uint> HiddenRows(Sheet sheet) =>
        Enumerable.Range(2, 8).Select(row => (uint)row).Where(row => sheet.IsRowEffectivelyHidden(row)).ToList();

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
