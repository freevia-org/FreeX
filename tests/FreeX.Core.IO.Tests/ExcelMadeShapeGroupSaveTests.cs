using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A rectangle and an oval grouped in Excel, side by side over D6:F8. Excel writes the group's
/// off equal to its chOff (it hasn't been stretched), and each shape's off in the sheet's
/// coordinates. FreeX read every shape in such a group at the group's corner and wrote that back
/// on any save, so the oval landed on top of the rectangle. Checked in Excel too: inserting a
/// column at B moves the whole group one column right (anchor from D to E); FreeX left it on D.
/// </summary>
public sealed class ExcelMadeShapeGroupSaveTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static readonly Dictionary<string, string> Parts = new()
    {
        ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/></Types>""",
        ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
        ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Shapes" sheetId="1" r:id="rId1"/></sheets></workbook>""",
        ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
        ["xl/worksheets/sheet1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>x</t></is></c></row></sheetData><drawing r:id="rId1"/></worksheet>""",
        ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
        ["xl/drawings/drawing1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><xdr:twoCellAnchor><xdr:from><xdr:col>3</xdr:col><xdr:colOff>76200</xdr:colOff><xdr:row>5</xdr:row><xdr:rowOff>95250</xdr:rowOff></xdr:from><xdr:to><xdr:col>5</xdr:col><xdr:colOff>127000</xdr:colOff><xdr:row>7</xdr:row><xdr:rowOff>107950</xdr:rowOff></xdr:to><xdr:grpSp><xdr:nvGrpSpPr><xdr:cNvPr id="4" name="Grouped"/><xdr:cNvGrpSpPr/></xdr:nvGrpSpPr><xdr:grpSpPr><a:xfrm><a:off x="1905000" y="1016000"/><a:ext cx="1270000" cy="381000"/><a:chOff x="1905000" y="1016000"/><a:chExt cx="1270000" cy="381000"/></a:xfrm></xdr:grpSpPr><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="Rectangle 2"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="1905000" y="1016000"/><a:ext cx="635000" cy="381000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="3" name="Oval 3"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="2667000" y="1016000"/><a:ext cx="508000" cy="381000"/></a:xfrm><a:prstGeom prst="ellipse"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:cxnSp macro=""><xdr:nvCxnSpPr><xdr:cNvPr id="5" name="Connector 5"/><xdr:cNvCxnSpPr/></xdr:nvCxnSpPr><xdr:spPr><a:xfrm><a:off x="2540000" y="1206500"/><a:ext cx="127000" cy="0"/></a:xfrm><a:prstGeom prst="line"><a:avLst/></a:prstGeom></xdr:spPr></xdr:cxnSp></xdr:grpSp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""",
    };

    private static Workbook Load(bool withPicture = false)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in Parts)
            {
                var text = xml;
                if (withPicture && path == "xl/drawings/drawing1.xml")
                {
                    // The oval becomes a picture at the same place.
                    text = System.Text.RegularExpressions.Regex.Replace(text,
                        "<xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"3\".*?</xdr:sp>",
                        """<xdr:pic><xdr:nvPicPr><xdr:cNvPr id="3" name="Picture 3"/><xdr:cNvPicPr/></xdr:nvPicPr><xdr:blipFill><a:blip xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" r:embed="rId2"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm><a:off x="2667000" y="1016000"/><a:ext cx="508000" cy="381000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic>""");
                }
                if (withPicture && path == "[Content_Types].xml")
                    text = text.Replace("<Default Extension=\"xml\"", "<Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"xml\"");
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(text);
            }

            if (withPicture)
            {
                using (var writer = new StreamWriter(archive.CreateEntry("xl/drawings/_rels/drawing1.xml.rels").Open()))
                    writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="../media/image1.png"/></Relationships>""");
                using var image = archive.CreateEntry("xl/media/image1.png").Open();
                image.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="));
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

    [Fact]
    public void GroupedShapes_LoadSideBySide_AndKeepTheirPlacesOnSave()
    {
        var workbook = Load();
        var shapes = workbook.GetSheetAt(0).DrawingShapes;
        var rectangle = shapes.Single(s => s.Name == "Rectangle 2");
        var oval = shapes.Single(s => s.Name == "Oval 3");
        (oval.AnchorOffsetX - rectangle.AnchorOffsetX).Should().BeApproximately(80, 0.01,
            "the oval starts 762000 EMU (80 px) right of the rectangle");

        workbook.GetSheetAt(0).SetCell(new CellAddress(workbook.GetSheetAt(0).Id, 2, 1), Cell.FromValue(new TextValue("edited")));
        ChildOffsets(SaveGroupAnchor(workbook)).Should().Equal("1905000,1016000", "2667000,1016000", "2540000,1206500");
    }

    [Fact]
    public void GroupedPicture_KeepsItsPlaceOnSave_AndMovesWithTheGroup()
    {
        var workbook = Load(withPicture: true);
        var sheet = workbook.GetSheetAt(0);
        var picture = sheet.Pictures.Should().ContainSingle().Subject;
        var rectangle = sheet.DrawingShapes.Single(s => s.Name == "Rectangle 2");
        (picture.AnchorOffsetX - rectangle.AnchorOffsetX).Should().BeApproximately(80, 0.01);

        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        var anchor = SaveGroupAnchor(workbook);
        anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value.Should().Be("4");
        var off = anchor.Descendants(Xdr + "pic").Single().Element(Xdr + "spPr")!.Element(A + "xfrm")!.Element(A + "off")!;
        (off.Attribute("x")!.Value + "," + off.Attribute("y")!.Value).Should().Be("2667000,1016000");
    }

    [Fact]
    public void ColumnInsertedBeforeTheGroup_MovesTheWholeGroup()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var anchor = SaveGroupAnchor(workbook);
        anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value.Should().Be("4");
        anchor.Element(Xdr + "to")!.Element(Xdr + "col")!.Value.Should().Be("6");
        anchor.Element(Xdr + "from")!.Element(Xdr + "colOff")!.Value.Should().Be("76200");
        ChildOffsets(anchor).Should().Equal("1905000,1016000", "2667000,1016000", "2540000,1206500");
    }

    [Theory]
    [InlineData("Rectangle 2", 0)]
    [InlineData("Oval 3", 1)]
    public void MovingOneGroupedShapeToAnotherCell_MovesOnlyThatShape(string name, int index)
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single(s => s.Name == name);
        new RepositionShapeCommand(sheet.Id, shape.Id, new CellAddress(sheet.Id, 10, 2))
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var anchor = SaveGroupAnchor(workbook);
        anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value.Should().Be("3", "the group stays on D");
        anchor.Element(Xdr + "from")!.Element(Xdr + "row")!.Value.Should().Be("5");
        var offsets = ChildOffsets(anchor);
        string[] original = ["1905000,1016000", "2667000,1016000", "2540000,1206500"];
        offsets.Where((_, i) => i != index).Should().Equal(original.Where((_, i) => i != index), "the other shapes stay put");

        // The moved shape's top-left is B10's corner: relative to the group's corner (D6 plus its
        // offsets), that is the columns B:C to the left and rows 6:9 down.
        var left = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, 1) - WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, 3) - 8;
        var top = WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, 9) - WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, 5) - 10;
        var moved = offsets[index].Split(',').Select(double.Parse).ToArray();
        (moved[0] - 1905000).Should().BeApproximately(left * 9525, 9525);
        (moved[1] - 1016000).Should().BeApproximately(top * 9525, 9525);
    }
}
