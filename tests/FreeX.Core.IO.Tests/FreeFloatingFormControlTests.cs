using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: a form control set to "don't move or size with cells" (Placement 3, saved as a
/// controlPr anchor with no moveWithCells) stays where it is when rows or columns are inserted or
/// deleted before it. FreeX moved it like any other control.
/// </summary>
public sealed class FreeFloatingFormControlTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    private static MemoryStream FreeFloatingPackage()
    {
        using var source = ExcelMadeFormControlResaveTests.CreateExcelMadePackage();
        var stream = new MemoryStream();
        using (var input = new ZipArchive(source, ZipArchiveMode.Read))
        using (var output = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                string text;
                using (var reader = new StreamReader(entry.Open()))
                    text = reader.ReadToEnd();
                text = text.Replace("<anchor moveWithCells=\"1\">", "<anchor>")
                    .Replace("<x:SizeWithCells/>", "<x:MoveWithCells/><x:SizeWithCells/>");
                using var writer = new StreamWriter(output.CreateEntry(entry.FullName).Open());
                writer.Write(text);
            }
        }

        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void InsertsAndDeletesBeforeIt_LeaveTheControlWhereItIs()
    {
        using var source = FreeFloatingPackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        var control = sheet.FormControls.Should().ContainSingle().Subject;
        control.MovesWithCells.Should().BeFalse();
        var anchor = control.Anchor;
        var offsets = control.AnchorOffsets;
        var context = new TestCommandContext(workbook);

        new InsertColumnsCommand(sheet.Id, beforeCol: 1, count: 2).Apply(context).Success.Should().BeTrue();
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(context).Success.Should().BeTrue();
        new DeleteColumnsCommand(sheet.Id, startCol: 1, count: 1).Apply(context).Success.Should().BeTrue();
        control = sheet.FormControls.Should().ContainSingle().Subject;
        control.Anchor.Should().Be(anchor);
        control.AnchorOffsets.Should().Be(offsets);
        control.LinkedCell.Should().Be("Controls!$E$2", "the cell it is linked to still moves");

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        XElement worksheet;
        using (var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            worksheet = XDocument.Load(stream).Root!;
        var saveAnchor = worksheet.Descendants(Ns + "anchor").Single();
        saveAnchor.Attribute("moveWithCells").Should().BeNull();
        saveAnchor.Element(Ns + "from")!.Element(Xdr + "col")!.Value.Should().Be("0");
        saveAnchor.Element(Ns + "from")!.Element(Xdr + "row")!.Value.Should().Be("0");
        string vml;
        using (var reader = new StreamReader(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!.Open()))
            vml = reader.ReadToEnd();
        Regex.Match(vml, @"<x:Anchor>\s*([^<]*)</x:Anchor>").Groups[1].Value.Replace(" ", "").Should().Be("0,20,0,20,2,28,1,27");
    }

    [Fact]
    public void RowsAndColumnsOfOtherSizesShiftingUnderIt_KeepItOnTheSamePixels()
    {
        using var source = FreeFloatingPackage();
        var workbook = new XlsxFileAdapter().Load(source);
        var sheet = workbook.GetSheetAt(0);
        sheet.RowHeights[1] = 40;
        sheet.ColumnWidths[1] = 20;
        var control = sheet.FormControls.Single();
        var before = Edges(sheet, control.AnchorOffsets!);

        var context = new TestCommandContext(workbook);
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(context).Success.Should().BeTrue();
        new InsertColumnsCommand(sheet.Id, beforeCol: 1, count: 1).Apply(context).Success.Should().BeTrue();
        control = sheet.FormControls.Single();
        var after = Edges(sheet, control.AnchorOffsets!);
        after.Left.Should().BeApproximately(before.Left, 0.01);
        after.Top.Should().BeApproximately(before.Top, 0.01);
        after.Right.Should().BeApproximately(before.Right, 0.01);
        after.Bottom.Should().BeApproximately(before.Bottom, 0.01);
        control.Anchor!.Value.Start.Row.Should().Be(control.AnchorOffsets!.From.Row + 1);
        control.Anchor!.Value.End.Col.Should().Be(control.AnchorOffsets!.To.Column + 1);

        new DeleteRowsCommand(sheet.Id, startRow: 2, count: 1).Apply(context).Success.Should().BeTrue();
        var afterDelete = Edges(sheet, sheet.FormControls.Single().AnchorOffsets!);
        afterDelete.Top.Should().BeApproximately(before.Top, 0.01);
        afterDelete.Bottom.Should().BeApproximately(before.Bottom, 0.01);

        // The file's VML says the same as the worksheet anchor.
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        string vml;
        using (var reader = new StreamReader(archive.GetEntry("xl/drawings/vmlDrawing1.vml")!.Open()))
            vml = reader.ReadToEnd();
        var cells = Regex.Match(vml, @"<x:Anchor>\s*([^<]*)</x:Anchor>").Groups[1].Value.Split(',').Select(v => v.Trim()).ToArray();
        var offsets = sheet.FormControls.Single().AnchorOffsets!;
        (cells[0], cells[2], cells[4], cells[6]).Should().Be((
            offsets.From.Column.ToString(), offsets.From.Row.ToString(), offsets.To.Column.ToString(), offsets.To.Row.ToString()));
    }

    private static (double Left, double Top, double Right, double Bottom) Edges(Sheet sheet, DrawingAnchorRange offsets) => (
        WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, offsets.From.Column) + offsets.From.ColumnOffsetEmu / 9525.0,
        WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, offsets.From.Row) + offsets.From.RowOffsetEmu / 9525.0,
        WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, offsets.To.Column) + offsets.To.ColumnOffsetEmu / 9525.0,
        WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, offsets.To.Row) + offsets.To.RowOffsetEmu / 9525.0);

    [Fact]
    public void NewControlThatDoesNotMove_IsSavedAsExcelWritesIt_AndKeepsTheSettingInFreexFiles()
    {
        var workbook = new Workbook("controls");
        var sheet = workbook.AddSheet("Sheet1");
        new AddFormControlCommand(sheet.Id, new CellAddress(sheet.Id, 2, 2), FormControlKind.CheckBox)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.FormControls.Single().MovesWithCells = false;

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var anchor = XDocument.Load(stream).Descendants(Ns + "anchor").Single();
            anchor.Attribute("moveWithCells").Should().BeNull();
            anchor.Attribute("sizeWithCells").Should().BeNull();
        }

        saved.Position = 0;
        new XlsxFileAdapter().Load(saved).GetSheetAt(0).FormControls.Single().MovesWithCells.Should().BeFalse();
        using var native = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, native);
        native.Position = 0;
        new NativeJsonAdapter().Load(native).GetSheetAt(0).FormControls.Single().MovesWithCells.Should().BeFalse();
    }
}
