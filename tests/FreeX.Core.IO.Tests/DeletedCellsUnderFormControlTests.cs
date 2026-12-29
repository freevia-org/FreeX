using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel, for buttons and check boxes: deleting rows that hold only part of a control
/// that moves with cells keeps it, with its top where the deleted rows started. A control that
/// sizes with cells (a button set to "move and size") loses the part that was inside them; a check
/// box, which never sizes with cells, keeps its size. Deleting every row under it removes only a
/// control that sizes with cells. FreeX removed any control whose rows were all deleted, kept its
/// offset into the deleted first row, and shrank a check box; and a delete that removed every
/// control wrote an empty controls block, which Excel refuses to open.
/// </summary>
public sealed class DeletedCellsUnderFormControlTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    // Excel's check box runs from A1 + 127000 EMU to C2 + 171450 EMU.
    private static (Workbook Workbook, Sheet Sheet, FormControlModel Box) Load(bool sizesWithCells)
    {
        using var source = ExcelMadeFormControlResaveTests.CreateExcelMadePackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        var box = sheet.FormControls.Should().ContainSingle().Subject;
        box.SizesWithCells = sizesWithCells;
        return (workbook, sheet, box);
    }

    private static double Top(Sheet sheet, DrawingAnchorPoint point) =>
        WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, point.Row) + point.RowOffsetEmu / 9525.0;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeletingItsFirstRow_KeepsIt_AtTheDeletedRow_SizedAsExcelDoes(bool sizesWithCells)
    {
        var (workbook, sheet, box) = Load(sizesWithCells);
        var before = box.AnchorOffsets!;
        var height = Top(sheet, before.To) - Top(sheet, before.From);
        var context = new TestCommandContext(workbook);

        var delete = new DeleteRowsCommand(sheet.Id, 1, 1);
        delete.Apply(context).Success.Should().BeTrue();

        sheet.FormControls.Should().ContainSingle();
        var after = box.AnchorOffsets!;
        (after.From.Row, after.From.RowOffsetEmu).Should().Be((0u, 0L), "its top moves to where the deleted row was");
        after.From.Column.Should().Be(before.From.Column);
        after.From.ColumnOffsetEmu.Should().Be(before.From.ColumnOffsetEmu);
        var expected = sizesWithCells ? 171450 / 9525.0 : height;
        (Top(sheet, after.To) - Top(sheet, after.From)).Should().BeApproximately(expected, 0.01);
        box.Anchor!.Value.Start.Row.Should().Be(1u);

        delete.Revert(context);
        box.AnchorOffsets.Should().Be(before);
    }

    [Fact]
    public void DeletingEveryRowUnderIt_KeepsACheckBox_AtTheDeletedRows()
    {
        var (workbook, sheet, box) = Load(sizesWithCells: false);
        var before = box.AnchorOffsets!;
        var height = Top(sheet, before.To) - Top(sheet, before.From);

        new DeleteRowsCommand(sheet.Id, 1, 2).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sheet.FormControls.Should().ContainSingle();
        (box.AnchorOffsets!.From.Row, box.AnchorOffsets.From.RowOffsetEmu).Should().Be((0u, 0L));
        (Top(sheet, box.AnchorOffsets.To) - Top(sheet, box.AnchorOffsets.From)).Should().BeApproximately(height, 0.01);
    }

    [Fact]
    public void DeletingEveryRowUnderAControlThatSizesWithCells_RemovesIt_AndWritesNoEmptyControlsBlock()
    {
        var (workbook, sheet, _) = Load(sizesWithCells: true);
        var context = new TestCommandContext(workbook);
        var delete = new DeleteRowsCommand(sheet.Id, 1, 2);
        delete.Apply(context).Success.Should().BeTrue();
        sheet.FormControls.Should().BeEmpty();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        using (var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            XDocument.Load(stream).Root!.Descendants(Ns + "controls").Should().BeEmpty("Excel refuses an empty controls block");

        delete.Revert(context);
        sheet.FormControls.Should().ContainSingle();
    }
}
