using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel with panes frozen at C4 (3 rows, 2 columns): a delete shrinks the frozen band
/// by the rows or columns it takes from it, but never below one. FreeX unfroze that side when a
/// delete took the whole band, and saved a half-frozen pane (xSplit 0 with the bottom-right pane
/// active) that Excel would not open.
/// </summary>
public sealed class FrozenPanesAfterDeleteTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(true, 1u, 1u, 2u, 2u)]
    [InlineData(true, 2u, 2u, 1u, 2u)]
    [InlineData(true, 1u, 3u, 1u, 2u)]
    [InlineData(true, 1u, 5u, 1u, 2u)]
    [InlineData(true, 3u, 3u, 2u, 2u)]
    [InlineData(true, 4u, 1u, 3u, 2u)]
    [InlineData(true, 6u, 1u, 3u, 2u)]
    [InlineData(false, 1u, 1u, 3u, 1u)]
    [InlineData(false, 1u, 2u, 3u, 1u)]
    [InlineData(false, 1u, 4u, 3u, 1u)]
    [InlineData(false, 2u, 2u, 3u, 1u)]
    [InlineData(false, 3u, 1u, 3u, 2u)]
    [InlineData(false, 5u, 1u, 3u, 2u)]
    public void DeletingRowsOrColumns_ShrinksTheFrozenPanes_AsExcelDoes_ButKeepsThemFrozen(
        bool rows, uint start, uint count, uint frozenRows, uint frozenCols)
    {
        var workbook = new Workbook("frozen");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 10; row++)
            for (uint col = 1; col <= 8; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(1));
        sheet.FrozenRows = 3;
        sheet.FrozenCols = 2;
        var context = new TestCommandContext(workbook);

        IWorkbookCommand delete = rows ? new DeleteRowsCommand(sheet.Id, start, count) : new DeleteColumnsCommand(sheet.Id, start, count);
        delete.Apply(context).Success.Should().BeTrue();

        (sheet.FrozenRows, sheet.FrozenCols).Should().Be((frozenRows, frozenCols));
        var pane = SavedPane(workbook);
        ((string?)pane.Attribute("state")).Should().BeOneOf("frozen", "frozenSplit");
        ((uint?)pane.Attribute("ySplit")).Should().Be(frozenRows);
        ((uint?)pane.Attribute("xSplit")).Should().Be(frozenCols);
        ((string?)pane.Attribute("activePane")).Should().Be("bottomRight");
        var reopened = new XlsxFileAdapter().Load(new MemoryStream(Save(workbook))).GetSheet("Sheet1")!;
        (reopened.FrozenRows, reopened.FrozenCols).Should().Be((frozenRows, frozenCols));

        delete.Revert(context);
        (sheet.FrozenRows, sheet.FrozenCols).Should().Be((3u, 2u));
    }

    private static XElement SavedPane(Workbook workbook)
    {
        using var archive = new ZipArchive(new MemoryStream(Save(workbook)), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Descendants(S + "pane").Single();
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
