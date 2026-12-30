using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel places a two-cell shape by its from and to markers, not by its xfrm extent, which other
/// tools often leave stale or zero and which Excel itself writes in points over rows it draws in
/// whole pixels. Checked in Excel (rows 14.5 pt): a shape on rows 2:4 whose to marker is a pixel into
/// row 5 is kept, 1 px high, when rows 2:4 are deleted; one whose to marker ends at row 5 is deleted
/// with them, extent 58 px or not, and so is a group of shapes with a group inside it.
/// </summary>
public sealed class ShapesPlacedByTheirMarkersTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Fact]
    public void DeletingTheRowsUnderShapes_GoesByTheirMarkers_ForShapesAndNestedGroups_AndUndoRedoAndSaveAgree()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var before = Names(sheet);
        // FreeX keeps a group's shapes, the nested group's too, as shapes of their own.
        before.Should().Contain(["OnePxInto5", "Exact", "Rectangle 3", "Rectangle 4", "Rectangle 5", "Stale", "Zero"]);

        bus.Execute(workbook.Id, new DeleteRowsCommand(sheet.Id, 2, 3)).Success.Should().BeTrue();
        Names(sheet).Should().BeEquivalentTo(["OnePxInto5", "Stale", "Zero"], "Excel deletes Exact and the Outer group, with the group inside it, with their rows");
        // Excel keeps it 0.75 pt (1 px) high; FreeX measures what is left of its extent past the
        // deleted rows, which comes to a pixel or two depending on how the rows round.
        sheet.DrawingShapes.Single(s => s.Name == "OnePxInto5").Height.Should().BeInRange(0.5, 2.5);

        using (var saved = Save(workbook))
        {
            Names(new XlsxFileAdapter().Load(saved).GetSheetAt(0)).Should().BeEquivalentTo(["OnePxInto5", "Stale", "Zero"]);
        }

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        Names(sheet).Should().BeEquivalentTo(before);
        using (var saved = Save(workbook))
        {
            Names(new XlsxFileAdapter().Load(saved).GetSheetAt(0)).Should().BeEquivalentTo(before);
        }

        bus.Redo(workbook.Id).Success.Should().BeTrue();
        Names(sheet).Should().BeEquivalentTo(["OnePxInto5", "Stale", "Zero"]);
    }

    [Fact]
    public void AnEditElsewhere_LeavesShapesWithAStaleOrZeroExtentOnTheirMarkers()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);

        bus.Execute(workbook.Id, new EditCellsCommand(sheet.Id, new CellAddress(sheet.Id, 1, 10), new NumberValue(1))).Success.Should().BeTrue();
        using var saved = Save(workbook);
        var markers = Markers(saved);
        markers["Stale"].Should().Be((1, 7, 2, 10));
        markers["Zero"].Should().Be((3, 7, 4, 10));
        markers["OnePxInto5"].Should().Be((1, 1, 1, 4));
    }

    [Fact]
    public void ARowUnderAShapeWithAStaleExtentMadeTaller_GrowsItOnItsMarkers()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);

        // Rows 8:10 under Stale (extent 100 px) and Zero: Excel keeps both to markers at row 11's start.
        bus.Execute(workbook.Id, new SetRowHeightCommand(sheet.Id, 9, 9, 30)).Success.Should().BeTrue();
        using var saved = Save(workbook);
        var markers = Markers(saved);
        markers["Stale"].Should().Be((1, 7, 2, 10));
        markers["Zero"].Should().Be((3, 7, 4, 10));
    }

    [Fact]
    public void AShapeWithAStaleExtent_GrownByARowInsertedInIt_IsDeletedWithAllItsRows()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);

        bus.Execute(workbook.Id, new InsertRowsCommand(sheet.Id, beforeRow: 9, count: 1)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new DeleteRowsCommand(sheet.Id, 8, 4)).Success.Should().BeTrue();
        Names(sheet).Should().NotContain(["Stale", "Zero"]);
    }

    [Fact]
    public void RotatedFlippedAndGroupedShapes_TakeTheSizeExcelDrawsThemAt()
    {
        // Saved by Excel: 150 x 60 pt rectangles (200 x 80 px). Up to 45 degrees (and flipped) the
        // markers span the shape, here rows of 19 px in FreeX against Excel's 19.33, so 78.67 px
        // down. At 60 degrees they span the quarter-turned box, so its width is measured down the
        // rows (196.33 px for Excel's 200) and its height across; in a group, the group's box.
        var drawing =
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">"""
            + Rotated(2, "R30", (0, 254000, 9, 120650), (3, 330200, 13, 146050), """ rot="1800000" """)
            + Rotated(3, "R60", (1, 215900, 14, 152400), (2, 368300, 25, 31750), """ rot="3600000" """)
            + Rotated(4, "FlipH", (6, 152400, 1, 69850), (9, 228600, 5, 95250), """ flipH="1" """)
            + """<xdr:twoCellAnchor><xdr:from><xdr:col>6</xdr:col><xdr:colOff>152400</xdr:colOff><xdr:row>20</xdr:row><xdr:rowOff>127000</xdr:rowOff></xdr:from><xdr:to><xdr:col>10</xdr:col><xdr:colOff>254000</xdr:colOff><xdr:row>28</xdr:row><xdr:rowOff>50800</xdr:rowOff></xdr:to><xdr:grpSp><xdr:nvGrpSpPr><xdr:cNvPr id="7" name="Grp"/><xdr:cNvGrpSpPr/></xdr:nvGrpSpPr><xdr:grpSpPr><a:xfrm><a:off x="3810000" y="3810000"/><a:ext cx="2540000" cy="1397000"/><a:chOff x="3810000" y="3810000"/><a:chExt cx="2540000" cy="1397000"/></a:xfrm></xdr:grpSpPr>"""
            + """<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="5" name="GA"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="3810000" y="3810000"/><a:ext cx="1270000" cy="508000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp>"""
            + """<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="6" name="GB"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="5334000" y="4572000"/><a:ext cx="1016000" cy="635000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp>"""
            + """</xdr:grpSp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""";
        var (workbook, _) = Load(drawing);
        var shapes = workbook.GetSheetAt(0).DrawingShapes.ToDictionary(shape => shape.Name!, shape => (shape.Width, shape.Height));

        shapes["R30"].Width.Should().BeApproximately(200, 0.01);
        shapes["R30"].Height.Should().BeApproximately(78.67, 0.01);
        shapes["FlipH"].Width.Should().BeApproximately(200, 0.01);
        shapes["FlipH"].Height.Should().BeApproximately(78.67, 0.01);
        shapes["R60"].Width.Should().BeApproximately(196.33, 0.01);
        shapes["R60"].Height.Should().BeApproximately(80, 0.01);
        shapes["GA"].Width.Should().BeApproximately(133.33, 0.01);
        shapes["GA"].Height.Should().BeApproximately(53.33, 0.01);
        shapes["GB"].Width.Should().BeApproximately(106.67, 0.01);
        shapes["GB"].Height.Should().BeApproximately(66.67, 0.01);

        static string Rotated(int id, string name, (int, long, int, long) from, (int, long, int, long) to, string transform) =>
            $"""<xdr:twoCellAnchor>{Marker("from", from)}{Marker("to", to)}<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="{id}" name="{name}"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm{transform.TrimEnd()}><a:off x="254000" y="254000"/><a:ext cx="1905000" cy="762000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor>""";
    }

    private static List<string> Names(Sheet sheet) =>
        sheet.DrawingShapes.Select(shape => shape.Name ?? "").Where(name => name is "OnePxInto5" or "Exact" or "Rectangle 3" or "Rectangle 4" or "Rectangle 5" or "Stale" or "Zero").ToList();

    private static MemoryStream Save(Workbook workbook)
    {
        var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        return saved;
    }

    private static Dictionary<string, (int FromCol, int FromRow, int ToCol, int ToRow)> Markers(Stream saved)
    {
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = archive.Entries.Single(entry => entry.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).Open();
        var drawing = XDocument.Load(stream);
        saved.Position = 0;
        return drawing.Root!.Elements(Xdr + "twoCellAnchor").ToDictionary(
            anchor => anchor.Descendants(Xdr + "cNvPr").First().Attribute("name")!.Value,
            anchor => (
                Index(anchor, "from", "col"), Index(anchor, "from", "row"),
                Index(anchor, "to", "col"), Index(anchor, "to", "row")));

        static int Index(XElement anchor, string marker, string axis) =>
            int.Parse(anchor.Element(Xdr + marker)!.Element(Xdr + axis)!.Value);
    }

    private static string Shape(int id, string name, (int Col, long ColOff, int Row, long RowOff) from, (int Col, long ColOff, int Row, long RowOff) to, long cx, long cy) =>
        $"""<xdr:twoCellAnchor>{Marker("from", from)}{Marker("to", to)}{Sp(id, name, cx, cy)}<xdr:clientData/></xdr:twoCellAnchor>""";

    private static string Sp(int id, string name, long cx, long cy) =>
        $"""<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="{id}" name="{name}"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="{cx}" cy="{cy}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp>""";

    private static string Marker(string name, (int Col, long ColOff, int Row, long RowOff) at) =>
        $"<xdr:{name}><xdr:col>{at.Col}</xdr:col><xdr:colOff>{at.ColOff}</xdr:colOff><xdr:row>{at.Row}</xdr:row><xdr:rowOff>{at.RowOff}</xdr:rowOff></xdr:{name}>";

    private static (Workbook, CommandBus) Load(string? drawingOverride = null)
    {
        // Excel's own markers and extents (rows 14.5 pt; rows 2:4 are 43.5 pt, 552450 EMU), plus
        // two shapes on rows 8:10 whose extents another tool left at 100 px and at zero.
        const string Group =
            """<xdr:twoCellAnchor><xdr:from><xdr:col>5</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>7</xdr:col><xdr:colOff>254000</xdr:colOff><xdr:row>4</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:grpSp><xdr:nvGrpSpPr><xdr:cNvPr id="8" name="Outer"/><xdr:cNvGrpSpPr/></xdr:nvGrpSpPr><xdr:grpSpPr><a:xfrm><a:off x="3048000" y="184150"/><a:ext cx="1473200" cy="552450"/><a:chOff x="3048000" y="184150"/><a:chExt cx="1473200" cy="552450"/></a:xfrm></xdr:grpSpPr>"""
            + """<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="4" name="Rectangle 3"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="3048000" y="184150"/><a:ext cx="254000" cy="552450"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp>"""
            + """<xdr:grpSp><xdr:nvGrpSpPr><xdr:cNvPr id="7" name="Inner"/><xdr:cNvGrpSpPr/></xdr:nvGrpSpPr><xdr:grpSpPr><a:xfrm><a:off x="3657600" y="184150"/><a:ext cx="863600" cy="276225"/><a:chOff x="3657600" y="184150"/><a:chExt cx="863600" cy="276225"/></a:xfrm></xdr:grpSpPr>"""
            + """<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="5" name="Rectangle 4"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="3657600" y="184150"/><a:ext cx="254000" cy="276225"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp>"""
            + """<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="6" name="Rectangle 5"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="4267200" y="184150"/><a:ext cx="254000" cy="276225"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp>"""
            + """</xdr:grpSp></xdr:grpSp><xdr:clientData/></xdr:twoCellAnchor>""";
        var drawing =
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">"""
            + Shape(2, "OnePxInto5", (1, 0, 1, 0), (1, 508000, 4, 9525), 508000, 561975)
            + Shape(3, "Exact", (3, 0, 1, 0), (3, 508000, 4, 0), 508000, 552450)
            + Group
            + Shape(9, "Stale", (1, 0, 7, 0), (2, 0, 10, 0), 952500, 952500)
            + Shape(10, "Zero", (3, 0, 7, 0), (4, 0, 10, 0), 0, 0)
            + "</xdr:wsDr>";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/></Types>""",
            ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
            ["xl/worksheets/sheet1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheetFormatPr defaultRowHeight="14.5"/><sheetData/><drawing r:id="rId1"/></worksheet>""",
            ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
            ["xl/drawings/drawing1.xml"] = drawingOverride ?? drawing,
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
        var workbook = new XlsxFileAdapter().Load(stream);
        return (workbook, new CommandBus(_ => new TestCommandContext(workbook)));
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
