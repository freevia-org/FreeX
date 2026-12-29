using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The rectangle, oval and connector grouped in Excel (see <see cref="ExcelMadeShapeGroupSaveTests"/>),
/// with the group placed "Don't move or size with cells" (editAs="absolute"). Checked in Excel: a
/// row or column inserted or deleted before such a group leaves the group, and every shape in it,
/// where it was on the sheet; only the group's anchor cells change, and each shape's place inside
/// the group is unchanged. FreeX kept each shape's place in the model but left the group's frame on
/// its old cells, so on save every shape was rewritten to a different place inside the group and
/// the shapes no longer sat where they had been.
/// </summary>
public sealed class AbsoluteShapeGroupShiftTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const double EmuPerPixel = 9525;
    private static readonly string[] OriginalChildOffsets = ["1905000,1016000", "2667000,1016000", "2540000,1206500"];

    public static TheoryData<string> Edits => ["insert column", "insert row", "delete column", "delete rows"];

    [Theory]
    [MemberData(nameof(Edits))]
    public void ARowOrColumnChangeBeforeTheGroup_LeavesItAndItsShapesWhereTheyWere(string edit)
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        // Uneven widths and heights, so the group's cells change while its place does not.
        sheet.ColumnWidths[1] = 20;
        sheet.RowHeights[2] = 25;
        var (left, top) = GroupCorner(sheet, SaveGroupAnchor(workbook));
        var context = new TestCommandContext(workbook);

        IWorkbookCommand command = edit switch
        {
            "insert column" => new InsertColumnsCommand(sheet.Id, beforeCol: 1, count: 1),
            "insert row" => new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1),
            "delete column" => new DeleteColumnsCommand(sheet.Id, startCol: 1, count: 2),
            _ => new DeleteRowsCommand(sheet.Id, startRow: 1, count: 2),
        };
        command.Apply(context).Success.Should().BeTrue();

        var anchor = SaveGroupAnchor(workbook);
        var (newLeft, newTop) = GroupCorner(sheet, anchor);
        newLeft.Should().BeApproximately(left, 0.5, "the group keeps its place across the sheet");
        newTop.Should().BeApproximately(top, 0.5, "and down the sheet");
        ChildOffsets(anchor).Should().Equal(OriginalChildOffsets, "each shape keeps its place inside the group");

        command.Revert(context);
        var reverted = SaveGroupAnchor(workbook);
        reverted.Element(Xdr + "from")!.Element(Xdr + "col")!.Value.Should().Be("3");
        reverted.Element(Xdr + "from")!.Element(Xdr + "row")!.Value.Should().Be("5");
        ChildOffsets(reverted).Should().Equal(OriginalChildOffsets);
    }

    [Fact]
    public void MovingOneShapeOfTheGroup_LeavesTheGroupWhereItIs()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var oval = sheet.DrawingShapes.Single(s => s.Name == "Oval 3");
        new RepositionShapeCommand(sheet.Id, oval.Id, new CellAddress(sheet.Id, 10, 2))
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var anchor = SaveGroupAnchor(workbook);
        anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value.Should().Be("3", "the group stays on D");
        anchor.Element(Xdr + "from")!.Element(Xdr + "row")!.Value.Should().Be("5");
        ChildOffsets(anchor)[0].Should().Be("1905000,1016000", "the rectangle stays");
    }

    // The group's top-left corner in pixels from the sheet's top-left, measured as the drawing
    // writer measures cells (a column is Excel's width * 7 + 5 px, a row its height).
    private static (double Left, double Top) GroupCorner(Sheet sheet, XElement anchor)
    {
        var from = anchor.Element(Xdr + "from")!;
        var col = uint.Parse(from.Element(Xdr + "col")!.Value);
        var row = uint.Parse(from.Element(Xdr + "row")!.Value);
        var left = Enumerable.Range(1, (int)col).Sum(c => ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault((uint)c, sheet.DefaultColumnWidth)));
        var top = Enumerable.Range(1, (int)row).Sum(r => sheet.RowHeights.GetValueOrDefault((uint)r, sheet.DefaultRowHeight));
        return (left + double.Parse(from.Element(Xdr + "colOff")!.Value) / EmuPerPixel,
            top + double.Parse(from.Element(Xdr + "rowOff")!.Value) / EmuPerPixel);
    }

    private static Workbook Load()
    {
        var parts = (Dictionary<string, string>)typeof(ExcelMadeShapeGroupSaveTests)
            .GetField("Parts", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in parts)
            {
                var text = path == "xl/drawings/drawing1.xml"
                    ? xml.Replace("<xdr:twoCellAnchor>", "<xdr:twoCellAnchor editAs=\"absolute\">", StringComparison.Ordinal)
                    : xml;
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(text);
            }
        }

        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static XElement SaveGroupAnchor(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        var entry = archive.Entries.Single(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
        using var stream = entry.Open();
        return XDocument.Load(stream).Descendants(Xdr + "grpSp").Single().Parent!;
    }

    private static string[] ChildOffsets(XElement anchor) =>
        anchor.Descendants().Where(e => e.Name == Xdr + "sp" || e.Name == Xdr + "cxnSp")
            .Select(sp => sp.Element(Xdr + "spPr")!.Element(A + "xfrm")!.Element(A + "off")!)
            .Select(off => off.Attribute("x")!.Value + "," + off.Attribute("y")!.Value)
            .ToArray();

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
