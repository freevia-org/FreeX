using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel places drawings on its own column pixels: a column of width w characters is w * 7 + 5
/// pixels at 96 DPI (64 px for the default 8.43; checked in Excel, where a default column is 48 pt).
/// FreeX measured a column as w * 8 (67.44 px for 8.43) when placing pictures, shapes, charts and
/// controls, so every object read its size from its anchor about 5% too wide and, when its anchor
/// was measured again (a resize, or a "don't move" object after an insert), came back a different
/// size in Excel.
/// </summary>
public sealed class DrawingColumnPixelTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Fact]
    public void AShapeAnchoredAcrossTwoColumns_IsAsWideAsExcelMakesThem()
    {
        var sheet = Load(editAs: null, withExtent: false).GetSheetAt(0);

        sheet.DrawingShapes.Should().ContainSingle().Which.Width.Should().BeApproximately(174, 0.01, "B is 64 px and C (15 characters) 110 px");
    }

    [Fact]
    public void ADontMoveShape_KeepsItsSizeWhenAColumnIsInsertedBeforeIt()
    {
        // An 80 x 40 pt (106.67 x 53.33 px) shape, "Don't move or size with cells", at D3, with
        // column C 15 characters (110 px) wide: it starts 238 px from the sheet's left edge. After a
        // column is inserted at A, C's width has moved to D, so the shape starts 46 px into D and
        // ends 42.67 px into E, the same place and size.
        var workbook = Load(editAs: "absolute", withExtent: true);
        var sheet = workbook.GetSheetAt(0);
        new InsertColumnsCommand(sheet.Id, beforeCol: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var anchor = SavedAnchor(workbook);
        var (fromColumn, fromOffset) = Marker(anchor, "from");
        fromColumn.Should().Be(3);
        fromOffset.Should().BeCloseTo(46 * 9525, 9525);
        var (toColumn, toOffset) = Marker(anchor, "to");
        toColumn.Should().Be(4);
        toOffset.Should().BeCloseTo(406400, 9525);
    }

    [Fact]
    public void AFileSavedWithoutEdits_KeepsItsAnchors()
    {
        var workbook = Load(editAs: null, withExtent: false);
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new NumberValue(1));

        var anchor = SavedAnchor(workbook);
        Marker(anchor, "from").Should().Be((1, 0));
        Marker(anchor, "to").Should().Be((3, 0));
    }

    [Theory]
    [InlineData(20.0, 209.0)] // C becomes 145 px
    [InlineData(0.5, 70.0)] // under one character Excel uses width * 12: 6 px
    [InlineData(0.0, 64.0)] // hidden
    public void ResizingAColumnUnderAShape_SizesItAsExcelDoes(double width, double expected)
    {
        // The shape covers B (64 px) and C (110 px): 174 px.
        var workbook = Load(editAs: null, withExtent: false);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);

        var resize = new SetColumnWidthCommand(sheet.Id, 3, 3, width);
        resize.Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(expected, 0.01);

        resize.Revert(context);
        shape.Width.Should().BeApproximately(174, 0.01);
    }

    [Fact]
    public void ShowingAHiddenColumnAgain_RestoresTheShapesWidth()
    {
        // The shape covers B (64 px), C (110 px) and D (64 px): 238 px.
        var workbook = Load(editAs: null, withExtent: false, toColumn: 4);
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var context = new TestCommandContext(workbook);
        var shownWidth = sheet.ColumnWidths[3];

        new SetColumnWidthCommand(sheet.Id, 3, 3, 0).Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(128, 0.01);
        var show = new SetColumnWidthCommand(sheet.Id, 3, 3, shownWidth);
        show.Apply(context).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(238, 0.01);

        show.Revert(context);
        shape.Width.Should().BeApproximately(128, 0.01);
    }

    private static (int Column, long Offset) Marker(XElement anchor, string name)
    {
        var marker = anchor.Element(Xdr + name)!;
        return (int.Parse(marker.Element(Xdr + "col")!.Value), long.Parse(marker.Element(Xdr + "colOff")!.Value));
    }

    private static Workbook Load(string? editAs, bool withExtent, int toColumn = 3)
    {
        var from = withExtent ? (3, 0, 2, 0) : (1, 0, 0, 0);
        var to = withExtent ? (4, 406400, 4, 139700) : (toColumn, 0, 2, 0);
        var drawing = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><xdr:twoCellAnchor{(editAs is null ? "" : $" editAs=\"{editAs}\"")}><xdr:from><xdr:col>{from.Item1}</xdr:col><xdr:colOff>{from.Item2}</xdr:colOff><xdr:row>{from.Item3}</xdr:row><xdr:rowOff>{from.Item4}</xdr:rowOff></xdr:from><xdr:to><xdr:col>{to.Item1}</xdr:col><xdr:colOff>{to.Item2}</xdr:colOff><xdr:row>{to.Item3}</xdr:row><xdr:rowOff>{to.Item4}</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="Rectangle 1"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr>{(withExtent ? """<a:xfrm><a:off x="2286000" y="381000"/><a:ext cx="1016000" cy="508000"/></a:xfrm>""" : "")}<a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/></Types>""",
            ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Shapes" sheetId="1" r:id="rId1"/></sheets></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
            ["xl/worksheets/sheet1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><cols><col min="3" max="3" width="15.7109375" customWidth="1"/></cols><sheetData><row r="1"><c r="A1"><v>1</v></c></row></sheetData><drawing r:id="rId1"/></worksheet>""",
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

        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static XElement SavedAnchor(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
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
