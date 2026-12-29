using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A hidden column is zero pixels wide, so one at a shape's right edge could belong to the shape or
/// to the cells after it. Excel keeps the difference in the shape's to-marker: a shape over B:C whose
/// column C is hidden still ends after C, and grows back to its width when C is shown again (checked
/// in Excel: 174 px, back from 64). FreeX measured the shape from its width alone, so it stayed 64 px.
/// The same holds for rows, for the Hide and Unhide commands, and for a file saved while the column
/// is hidden.
/// </summary>
public sealed class DrawingHiddenEdgeTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string WideC = """<col min="3" max="3" width="15.7109375" customWidth="1"/>""";
    private const string HiddenWideC = """<col min="3" max="3" width="15.7109375" hidden="1" customWidth="1"/>""";

    [Fact]
    public void HidingTheLastColumnUnderAShapeWithAZeroWidth_AndShowingItAgain_RestoresTheShape()
    {
        // B (64 px) and C (110 px).
        var workbook = Load(cols: WideC);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        var shownWidth = sheet.ColumnWidths[3];

        new SetColumnWidthCommand(sheet.Id, 3, 3, 0).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(64, 0.01);
        var show = new SetColumnWidthCommand(sheet.Id, 3, 3, shownWidth);
        show.Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);

        show.Revert(context);
        shape.Width.Should().BeApproximately(64, 0.01);
        shape.HiddenColumnsAtRightEdge.Should().Be(1u);
    }

    [Fact]
    public void HideAndUnhideColumns_SizeTheShapeAsExcelDoes()
    {
        var workbook = Load(cols: WideC);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);

        var hide = new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: true);
        hide.Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(64, 0.01);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);

        hide.Apply(context).Success.Should().BeTrue();
        hide.Revert(context);
        shape.Width.Should().BeApproximately(174, 0.01);
        shape.HiddenColumnsAtRightEdge.Should().Be(0u);
    }

    [Fact]
    public void AFileSavedWhileTheColumnIsHidden_KeepsTheShapeOverIt()
    {
        var workbook = Load(cols: WideC);
        var sheet = workbook.GetSheetAt(0);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: true).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var saved = Save(workbook);
        Marker(Anchor(saved), "to", "col").Should().Be((3, 0));

        var reopened = Reload(saved);
        var reopenedSheet = reopened.GetSheetAt(0);
        var shape = reopenedSheet.DrawingShapes.Single();
        shape.Width.Should().BeApproximately(64, 0.01);
        new SetColumnsHiddenCommand(reopenedSheet.Id, 3, 3, hidden: false).Apply(new TestCommandContext(reopened)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);
    }

    [Fact]
    public void AHiddenColumnJustAfterAShapeItDoesNotSpan_StaysOutOfIt()
    {
        // The shape covers B only; C was hidden in the file and is not under it.
        var workbook = Load(cols: HiddenWideC, toColumn: 2);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        shape.Width.Should().BeApproximately(64, 0.01);

        // Widening B measures the shape again on save; its end stays before C.
        new SetColumnWidthCommand(sheet.Id, 2, 2, 10).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        Marker(Anchor(Save(workbook)), "to", "col").Should().Be((2, 0));

        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(75, 0.01, "B is 10 characters, 75 px, and C is not under the shape");
    }

    [Fact]
    public void AFileWhoseShapeEndsAfterAHiddenColumn_GrowsWhenItIsShown()
    {
        var workbook = Load(cols: HiddenWideC);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        shape.Width.Should().BeApproximately(64, 0.01);

        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);
    }

    [Fact]
    public void HidingTheLastRowUnderAShape_AndShowingItAgain_RestoresTheShape()
    {
        // Rows 2 and 3, 20 px each.
        var workbook = Load(cols: WideC, toRow: 3);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        shape.Height.Should().BeApproximately(40, 0.01);

        new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: true).Apply(context).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(20, 0.01);
        Marker(Anchor(Save(workbook)), "to", "row").Should().Be((3, 0));
        new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(40, 0.01);

        new SetRowHeightCommand(sheet.Id, 3, 3, 0).Apply(context).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(20, 0.01);
        new SetRowHeightCommand(sheet.Id, 3, 3, 20).Apply(context).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(40, 0.01);
    }

    [Fact]
    public void AShapeThatDoesNotSizeWithCells_KeepsItsSizeWhenAColumnUnderItIsHidden()
    {
        var workbook = Load(cols: WideC, editAs: "oneCell");
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();

        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: true).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);
    }

    [Fact]
    public void DeletingTheHiddenColumnAtTheEdge_LeavesTheNextHiddenColumnOutOfTheShape()
    {
        // Checked in Excel: a shape over B:C with C:D hidden spans C only; after C is deleted, the
        // old D (now C) is not under it, so showing it leaves the shape at B's 64 px.
        var workbook = Load(cols: WideC);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        new SetColumnsHiddenCommand(sheet.Id, 3, 4, hidden: true).Apply(context).Success.Should().BeTrue();
        shape.HiddenColumnsAtRightEdge.Should().Be(1u);

        var delete = new DeleteColumnsCommand(sheet.Id, 3, 1);
        delete.Apply(context).Success.Should().BeTrue();
        shape.HiddenColumnsAtRightEdge.Should().Be(0u);
        Marker(Anchor(Save(workbook)), "to", "col").Should().Be((2, 0));
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(64, 0.01);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: true).Apply(context).Success.Should().BeTrue();

        delete.Revert(context);
        shape.HiddenColumnsAtRightEdge.Should().Be(1u);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);
    }

    [Fact]
    public void InsertingAColumnAtTheHiddenEdge_PutsItInsideTheShape()
    {
        // Checked in Excel: with C hidden under a shape over B:C, a column inserted at C lands
        // inside the shape, before the hidden column, so the shape takes its width and still grows
        // over the hidden column when it is shown.
        var workbook = Load(cols: WideC);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: true).Apply(context).Success.Should().BeTrue();

        var insert = new InsertColumnsCommand(sheet.Id, beforeCol: 3, count: 1);
        insert.Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(128, 0.01);
        shape.HiddenColumnsAtRightEdge.Should().Be(1u);
        Marker(Anchor(Save(workbook)), "to", "col").Should().Be((4, 0));
        new SetColumnsHiddenCommand(sheet.Id, 4, 4, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(238, 0.01);
        new SetColumnsHiddenCommand(sheet.Id, 4, 4, hidden: true).Apply(context).Success.Should().BeTrue();

        insert.Revert(context);
        shape.Width.Should().BeApproximately(64, 0.01);
        shape.HiddenColumnsAtRightEdge.Should().Be(1u);
    }

    [Fact]
    public void InsertingAColumnAfterTheHiddenEdge_LeavesTheShapeAsItWas()
    {
        var workbook = Load(cols: WideC);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: true).Apply(context).Success.Should().BeTrue();

        new InsertColumnsCommand(sheet.Id, beforeCol: 4, count: 1).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(64, 0.01);
        shape.HiddenColumnsAtRightEdge.Should().Be(1u);
        new SetColumnsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(174, 0.01);
    }

    [Fact]
    public void DeletingAndInsertingRowsAtTheHiddenEdge_KeepTheShapesRowsRight()
    {
        // Rows 2 and 3 (20 px each), with rows 3:4 hidden: the shape spans row 3 only.
        var workbook = Load(cols: WideC, toRow: 3);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        new SetRowsHiddenCommand(sheet.Id, 3, 4, hidden: true).Apply(context).Success.Should().BeTrue();
        shape.HiddenRowsAtBottomEdge.Should().Be(1u);

        var delete = new DeleteRowsCommand(sheet.Id, 3, 1);
        delete.Apply(context).Success.Should().BeTrue();
        shape.HiddenRowsAtBottomEdge.Should().Be(0u);
        delete.Revert(context);
        shape.HiddenRowsAtBottomEdge.Should().Be(1u);

        var insert = new InsertRowsCommand(sheet.Id, beforeRow: 3, count: 1);
        insert.Apply(context).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(40, 0.01);
        shape.HiddenRowsAtBottomEdge.Should().Be(1u);
        insert.Revert(context);
        shape.Height.Should().BeApproximately(20, 0.01);

        new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: false).Apply(context).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(40, 0.01);
    }

    private static (int Index, long Offset) Marker(XElement anchor, string name, string axis)
    {
        var marker = anchor.Element(Xdr + name)!;
        return (int.Parse(marker.Element(Xdr + axis)!.Value), long.Parse(marker.Element(Xdr + axis + "Off")!.Value));
    }

    private static Workbook Load(string cols, int toColumn = 3, int toRow = 2, string? editAs = null)
    {
        var drawing = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><xdr:twoCellAnchor{(editAs is null ? "" : $" editAs=\"{editAs}\"")}><xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{toColumn}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{toRow}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="Rectangle 1"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/></Types>""",
            ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Shapes" sheetId="1" r:id="rId1"/></sheets></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
            ["xl/worksheets/sheet1.xml"] = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><cols>{cols}</cols><sheetData><row r="1"><c r="A1"><v>1</v></c></row></sheetData><drawing r:id="rId1"/></worksheet>""",
            ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
            ["xl/drawings/drawing1.xml"] = drawing,
        };
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(xml);
            }
        }

        return Reload(stream.ToArray());
    }

    private static Workbook Reload(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return new XlsxFileAdapter().Load(stream);
    }

    private static byte[] Save(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        return saved.ToArray();
    }

    private static XElement Anchor(byte[] saved)
    {
        using var archive = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        var entry = archive.Entries.Single(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
        using var stream = entry.Open();
        return XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor").Single();
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
