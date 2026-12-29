using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: a shape, picture or chart set to "don't move or size with cells"
/// (editAs="absolute") keeps its place on the sheet when rows or columns are inserted before it,
/// and its anchor cells are re-derived when the rows or columns that shifted under it have other
/// sizes. FreeX kept the anchor cells, so such a shape jumped by the size difference (charts,
/// placed by pixels, already stayed).
/// </summary>
public sealed class FreeFloatingDrawingTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    private static readonly Dictionary<string, string> Parts = new()
    {
        ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/></Types>""",
        ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
        ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Shapes" sheetId="1" r:id="rId1"/></sheets></workbook>""",
        ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
        ["xl/worksheets/sheet1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><cols><col min="3" max="3" width="15" customWidth="1"/></cols><sheetData><row r="2" ht="25" customHeight="1"><c r="A2"><v>1</v></c></row></sheetData><drawing r:id="rId1"/></worksheet>""",
        ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
        ["xl/drawings/drawing1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><xdr:twoCellAnchor editAs="absolute"><xdr:from><xdr:col>3</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>2</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>4</xdr:col><xdr:colOff>406400</xdr:colOff><xdr:row>4</xdr:row><xdr:rowOff>44450</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="MyShape"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="2000000" y="600000"/><a:ext cx="1016000" cy="508000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""",
    };

    private static Workbook Load()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in Parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(xml);
            }
        }

        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static (double X, double Y) Position(Sheet sheet, DrawingShapeModel shape) => (
        WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, shape.Anchor.Col - 1) + shape.AnchorOffsetX,
        WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, shape.Anchor.Row - 1) + shape.AnchorOffsetY);

    [Fact]
    public void InsertsBeforeIt_OverRowsAndColumnsOfOtherSizes_KeepItsPixels_AndUndoRestoresIt()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Should().ContainSingle().Subject;
        shape.DrawingAnchorKind.Should().Be(ChartDrawingAnchorKind.Absolute);
        var (anchor, offsetX, offsetY) = (shape.Anchor, shape.AnchorOffsetX, shape.AnchorOffsetY);
        var before = Position(sheet, shape);
        var context = new TestCommandContext(workbook);

        // Column C (wide) and row 2 (tall) sit just before the shape: after the inserts, the
        // shape's old cells D3 are preceded by default-size cells instead.
        var insertColumn = new InsertColumnsCommand(sheet.Id, beforeCol: 1, count: 1);
        var insertRow = new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1);
        insertColumn.Apply(context).Success.Should().BeTrue();
        insertRow.Apply(context).Success.Should().BeTrue();

        var after = Position(sheet, shape);
        after.X.Should().BeApproximately(before.X, 0.01);
        after.Y.Should().BeApproximately(before.Y, 0.01);
        shape.Anchor.Col.Should().Be(4u, "the pixels now fall in column D, past the wide column now at D's left");

        // The saved anchor is measured again too, so it keeps its size on the sheet.
        using (var saved = new MemoryStream())
        {
            new XlsxFileAdapter().Save(workbook, saved);
            saved.Position = 0;
            using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
            using var stream = archive.GetEntry("xl/drawings/drawing1.xml")!.Open();
            var saveAnchor = XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor").Single();
            int Marker(string edge, string part) => int.Parse(saveAnchor.Element(Xdr + edge)!.Element(Xdr + part)!.Value);
            long Offset(string edge, string part) => long.Parse(saveAnchor.Element(Xdr + edge)!.Element(Xdr + part)!.Value);
            var left = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, (uint)Marker("from", "col")) + Offset("from", "colOff") / 9525.0;
            var right = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, (uint)Marker("to", "col")) + Offset("to", "colOff") / 9525.0;
            var top = WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, (uint)Marker("from", "row")) + Offset("from", "rowOff") / 9525.0;
            var bottom = WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, (uint)Marker("to", "row")) + Offset("to", "rowOff") / 9525.0;
            left.Should().BeApproximately(before.X, 0.5);
            top.Should().BeApproximately(before.Y, 0.5);
            (right - left).Should().BeApproximately(shape.Width, 0.5);
            (bottom - top).Should().BeApproximately(shape.Height, 0.5);
        }

        insertRow.Revert(context);
        insertColumn.Revert(context);
        (shape.Anchor, shape.AnchorOffsetX, shape.AnchorOffsetY).Should().Be((anchor, offsetX, offsetY));
    }

    [Fact]
    public void ARowInsert_LeavesItsColumnMarkersAsAuthored()
    {
        // Only the axis that moved is measured again: measuring the columns too, with FreeX's
        // column-width measure, made the shape a few pixels narrower on a row insert.
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/drawings/drawing1.xml")!.Open();
        var anchor = XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor").Single();
        string Marker(string edge, string part) => anchor.Element(Xdr + edge)!.Element(Xdr + part)!.Value;
        (Marker("from", "col"), Marker("from", "colOff"), Marker("to", "col"), Marker("to", "colOff"))
            .Should().Be(("3", "0", "4", "406400"));
        Marker("from", "rowOff").Should().NotBe("0", "the rows did move: the tall row 2 now sits a row lower, so the shape starts inside row 3");
    }
}
