using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

// Split panes and the scroll position of a split window, saved between .xls and .xlsx. Each case
// was checked in Excel 365 against a workbook Excel split, scrolled and saved in both formats:
// Excel writes the same xSplit/ySplit twips to .xlsx as the PANE record holds in .xls, and the
// same first cell of the window (WINDOW2 rwTop/colLeft, sheetView topLeftCell).
public class XlsSplitPaneAcrossFormatsTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void XlsSplit_SavedAsXlsx_KeepsItsTwipsPanesAndScroll()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(BuildXls(sheet =>
        {
            sheet.CreateSplitPane(3280, 1740, 3, 5, PanePosition.UpperLeft);
            sheet.TopRow = 9;
        })));
        var model = workbook.Sheets[0];
        model.SplitRow.Should().Be(6);
        model.SplitColumn.Should().Be(4);
        model.UnalignedSplitPane.Should().Be(new WorksheetSplitPaneGeometry(3280, 1740, "D6", null));
        model.ViewTopRow.Should().Be(10);
        model.ViewLeftCol.Should().Be(1);

        var view = SheetView(SaveXlsx(workbook));

        view.Attribute("topLeftCell")!.Value.Should().Be("A10");
        var pane = view.Element(Main + "pane")!;
        pane.Attribute("xSplit")!.Value.Should().Be("3280");
        pane.Attribute("ySplit")!.Value.Should().Be("1740");
        pane.Attribute("topLeftCell")!.Value.Should().Be("D6");
    }

    [Fact]
    public void XlsWindowScrolledRightOnly_SavedAsXlsx_KeepsItsFirstColumn()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(BuildXls(sheet =>
        {
            sheet.CreateSplitPane(2320, 0, 2, 0, PanePosition.UpperLeft);
            sheet.LeftCol = 5;
        })));

        var view = SheetView(SaveXlsx(workbook));

        view.Attribute("topLeftCell")!.Value.Should().Be("F1");
        view.Element(Main + "pane")!.Attribute("xSplit")!.Value.Should().Be("2320");
        view.Element(Main + "pane")!.Attribute("ySplit").Should().BeNull();
    }

    [Fact]
    public void SplitWindowScrolledDown_SavedAsXls_KeepsItsFirstRow()
    {
        // Excel's .xlsx: <sheetView topLeftCell="A10"><pane xSplit="3280" ySplit="1740" topLeftCell="D6"/>.
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.UnalignedSplitPane = new WorksheetSplitPaneGeometry(3280, 1740, "D6", null);
        sheet.ViewTopRow = 10;
        sheet.ViewLeftCol = 1;

        using var saved = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, saved);

        using var hssf = new HSSFWorkbook(new MemoryStream(saved.ToArray()));
        var target = hssf.GetSheetAt(0);
        target.TopRow.Should().Be(9);
        target.PaneInformation.VerticalSplitPosition.Should().Be(3280);
        target.PaneInformation.HorizontalSplitPosition.Should().Be(1740);
        target.PaneInformation.HorizontalSplitTopRow.Should().Be(5);
        target.PaneInformation.VerticalSplitLeftColumn.Should().Be(3);
    }

    [Fact]
    public void XlsSplitMovedInFreeX_IsWrittenAtTheNewBoundary()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(BuildXls(sheet =>
            sheet.CreateSplitPane(3280, 1740, 3, 5, PanePosition.UpperLeft))));
        var model = workbook.Sheets[0];
        // What Split does in FreeX (SetSplitPanesCommand): a new boundary, and no read geometry.
        model.SplitRow = 3;
        model.SplitColumn = null;
        model.UnalignedSplitPane = null;

        var pane = SheetView(SaveXlsx(workbook)).Element(Main + "pane")!;

        pane.Attribute("xSplit").Should().BeNull();
        pane.Attribute("ySplit")!.Value.Should().NotBe("1740");
    }

    private static byte[] BuildXls(Action<HSSFSheet> arrange)
    {
        using var workbook = new HSSFWorkbook();
        var sheet = (HSSFSheet)workbook.CreateSheet("Sheet1");
        for (var row = 0; row < 60; row++)
        {
            var cells = sheet.CreateRow(row);
            for (var col = 0; col < 20; col++)
                cells.CreateCell(col).SetCellValue(1);
        }
        arrange(sheet);
        using var stream = new MemoryStream();
        workbook.Write(stream);
        return stream.ToArray();
    }

    private static byte[] SaveXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static XElement SheetView(byte[] xlsx)
    {
        using var archive = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Root!.Element(Main + "sheetViews")!.Element(Main + "sheetView")!;
    }
}
