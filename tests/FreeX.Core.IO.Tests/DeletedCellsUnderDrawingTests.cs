using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel, for shapes, pictures and text boxes: deleting rows or columns that hold only
/// part of an object that moves with cells keeps it. Its near edge moves to where the deleted band
/// started, and a "move and size with cells" object loses the part that was inside the band while
/// a "move but don't size" one keeps its size. Deleting every row or column under it removes a
/// "move and size" object and keeps a "move but don't size" one at the band's start. FreeX removed
/// the object whenever its first row or column was deleted.
/// </summary>
public sealed class DeletedCellsUnderDrawingTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    private static readonly Dictionary<string, string> Parts = new()
    {
        ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/></Types>""",
        ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
        ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Shapes" sheetId="1" r:id="rId1"/></sheets></workbook>""",
        ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
        ["xl/worksheets/sheet1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheetData><row r="4" ht="30" customHeight="1"><c r="A4"><v>1</v></c></row></sheetData><drawing r:id="rId1"/></worksheet>""",
        ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
        ["xl/drawings/drawing1.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><xdr:twoCellAnchor><xdr:from><xdr:col>3</xdr:col><xdr:colOff>63500</xdr:colOff><xdr:row>2</xdr:row><xdr:rowOff>63500</xdr:rowOff></xdr:from><xdr:to><xdr:col>4</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="Sizes"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="762000" cy="762000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor><xdr:twoCellAnchor editAs="oneCell"><xdr:from><xdr:col>7</xdr:col><xdr:colOff>63500</xdr:colOff><xdr:row>2</xdr:row><xdr:rowOff>63500</xdr:rowOff></xdr:from><xdr:to><xdr:col>8</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="3" name="Moves"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="762000" cy="762000"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""",
    };

    private static Workbook Load(bool sameNames = false)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in Parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(sameNames ? xml.Replace("name=\"Sizes\"", "name=\"Twin\"").Replace("name=\"Moves\"", "name=\"Twin\"") : xml);
            }
        }

        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static DrawingShapeModel Shape(Sheet sheet, string name) => sheet.DrawingShapes.Single(shape => shape.Name == name);

    [Fact]
    public void DeletingTheFirstRowUnderIt_KeepsIt_AtTheBandStart_AndShrinksOnlyAMoveAndSizeObject()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var (sizes, moves) = (Shape(sheet, "Sizes"), Shape(sheet, "Moves"));
        sizes.DrawingAnchorKind.Should().Be(ChartDrawingAnchorKind.TwoCell);
        moves.DrawingAnchorKind.Should().Be(ChartDrawingAnchorKind.OneCell);
        var before = (sizes.Anchor, sizes.AnchorOffsetY, sizes.Height, moves.Anchor, moves.AnchorOffsetY, moves.Height);
        var context = new TestCommandContext(workbook);

        // Row 3 is a default row; the shapes start 63500 EMU into it.
        var delete = new DeleteRowsCommand(sheet.Id, 3, 1);
        delete.Apply(context).Success.Should().BeTrue();

        var cut = sheet.DefaultRowHeight - 63500 / 9525.0;
        sheet.DrawingShapes.Should().HaveCount(2);
        sizes.Anchor.Should().Be(new CellAddress(sheet.Id, 3, 4));
        sizes.AnchorOffsetY.Should().Be(0);
        sizes.Height.Should().BeApproximately(before.Item3 - cut, 0.01);
        moves.Anchor.Should().Be(new CellAddress(sheet.Id, 3, 8));
        moves.AnchorOffsetY.Should().Be(0);
        moves.Height.Should().Be(before.Item6);

        // Saved, the markers give each the same height: the "move only" one is measured again
        // from its new top rather than its old bottom moved up by a row.
        using (var saved = new MemoryStream())
        {
            new XlsxFileAdapter().Save(workbook, saved);
            saved.Position = 0;
            using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
            using var stream = archive.GetEntry("xl/drawings/drawing1.xml")!.Open();
            foreach (var anchor in XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor"))
            {
                double Edge(string edge) =>
                    WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, uint.Parse(anchor.Element(Xdr + edge)!.Element(Xdr + "row")!.Value)) +
                    long.Parse(anchor.Element(Xdr + edge)!.Element(Xdr + "rowOff")!.Value) / 9525.0;
                var name = anchor.Descendants(Xdr + "cNvPr").Single().Attribute("name")!.Value;
                (Edge("to") - Edge("from")).Should().BeApproximately(Shape(sheet, name).Height, 0.5, name);
            }
        }

        delete.Revert(context);
        sheet.DrawingShapes.Should().HaveCount(2);
        (sizes.Anchor, sizes.AnchorOffsetY, sizes.Height, moves.Anchor, moves.AnchorOffsetY, moves.Height).Should().Be(before);
    }

    [Fact]
    public void DeletingARowInsideIt_ShrinksAMoveAndSizeObject_ByThatRowsHeight()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var (sizes, moves) = (Shape(sheet, "Sizes"), Shape(sheet, "Moves"));
        var (sizesHeight, movesHeight) = (sizes.Height, moves.Height);
        // Row 4 is 30pt high, not the default.
        var rowHeight = sheet.RowHeights[4];
        rowHeight.Should().NotBe(sheet.DefaultRowHeight);

        new DeleteRowsCommand(sheet.Id, 4, 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sizes.Anchor.Row.Should().Be(3u);
        sizes.Height.Should().BeApproximately(sizesHeight - rowHeight, 0.01);
        moves.Height.Should().Be(movesHeight);
    }

    [Fact]
    public void DeletingEveryRowUnderIt_RemovesAMoveAndSizeObject_AndKeepsAMoveOnlyOne()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var moves = Shape(sheet, "Moves");
        var height = moves.Height;
        var context = new TestCommandContext(workbook);

        var delete = new DeleteRowsCommand(sheet.Id, 2, 8);
        delete.Apply(context).Success.Should().BeTrue();

        sheet.DrawingShapes.Should().ContainSingle().Which.Should().BeSameAs(moves);
        moves.Anchor.Should().Be(new CellAddress(sheet.Id, 2, 8));
        moves.AnchorOffsetY.Should().Be(0);
        moves.Height.Should().Be(height);

        delete.Revert(context);
        sheet.DrawingShapes.Select(shape => shape.Name).Should().BeEquivalentTo(["Sizes", "Moves"]);
    }

    [Fact]
    public void DeletingTheFirstColumnUnderIt_KeepsIt_AtTheBandStart()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var (sizes, moves) = (Shape(sheet, "Sizes"), Shape(sheet, "Moves"));
        var (sizesWidth, movesWidth) = (sizes.Width, moves.Width);
        var context = new TestCommandContext(workbook);

        new DeleteColumnsCommand(sheet.Id, 8, 1).Apply(context).Success.Should().BeTrue();
        new DeleteColumnsCommand(sheet.Id, 4, 1).Apply(context).Success.Should().BeTrue();

        sheet.DrawingShapes.Should().HaveCount(2);
        sizes.Anchor.Should().Be(new CellAddress(sheet.Id, 3, 4));
        sizes.AnchorOffsetX.Should().Be(0);
        sizes.Width.Should().BeApproximately(sizesWidth - (ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth) - 63500 / 9525.0), 0.01);
        moves.Anchor.Should().Be(new CellAddress(sheet.Id, 3, 7), "column H became G when D went");
        moves.AnchorOffsetX.Should().Be(0);
        moves.Width.Should().Be(movesWidth);
    }

    private static Workbook SaveAndReopen(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        return new XlsxFileAdapter().Load(saved);
    }

    [Fact]
    public void AnObjectTheDeleteRemoves_StaysRemovedAfterSaving()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        new DeleteRowsCommand(sheet.Id, 2, 8).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        // Before, the removed shape's anchor was carried back from the source drawing on save.
        var reopened = SaveAndReopen(workbook).GetSheetAt(0);
        reopened.DrawingShapes.Select(shape => shape.Name).Should().Equal("Moves");
        reopened.DrawingShapes[0].Anchor.Row.Should().Be(2u);
    }

    [Fact]
    public void UndoingTheDelete_BringsTheObjectBack_InTheSavedFileToo()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = new DeleteRowsCommand(sheet.Id, 2, 8);
        delete.Apply(context).Success.Should().BeTrue();
        sheet.DeletedSourceDrawingObjectNames.Should().Equal("Sizes");

        delete.Revert(context);
        sheet.DeletedSourceDrawingObjectNames.Should().BeEmpty();
        var restored = SaveAndReopen(workbook).GetSheetAt(0);
        restored.DrawingShapes.Select(shape => shape.Name).Should().BeEquivalentTo(["Sizes", "Moves"]);
        restored.DrawingShapes.Single(shape => shape.Name == "Sizes").Anchor.Row.Should().Be(3u);
    }

    [Fact]
    public void UndoingTheDeleteAfterASave_BringsBothObjectsBack_WhereTheyWere()
    {
        var workbook = Load();
        var sheet = workbook.GetSheetAt(0);
        var context = new TestCommandContext(workbook);
        var delete = new DeleteRowsCommand(sheet.Id, 2, 8);
        delete.Apply(context).Success.Should().BeTrue();
        SaveAndReopen(workbook);

        // Before, the save that dropped "Sizes" became what it was kept from, so it was lost here.
        delete.Revert(context);
        var restored = SaveAndReopen(workbook).GetSheetAt(0);
        restored.DrawingShapes.Select(shape => shape.Name).Should().BeEquivalentTo(["Sizes", "Moves"]);
        foreach (var shape in restored.DrawingShapes)
            (shape.Anchor.Row, shape.AnchorOffsetY).Should().Be((3u, sheet.DrawingShapes.Single(s => s.Name == shape.Name).AnchorOffsetY));
    }

    [Fact]
    public void WhenTheRemovedObjectSharesItsNameWithOneThatStays_TheOneThatStaysIsKept()
    {
        var workbook = Load(sameNames: true);
        var sheet = workbook.GetSheetAt(0);
        new DeleteRowsCommand(sheet.Id, 2, 8).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.DrawingShapes.Should().ContainSingle();

        var reopened = SaveAndReopen(workbook).GetSheetAt(0);
        reopened.DrawingShapes.Should().Contain(shape => shape.Anchor.Col == 8 && shape.Anchor.Row == 2,
            "the \"move only\" shape is kept, moved to the band's start");
    }
}
