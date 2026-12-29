using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel over a shape on D2:E4, a chart on G2:H4, a check box on J2:K4 and a button on
/// M2:N4: rows hidden by a filter or a collapsed outline group shrink the shape, the chart and the
/// button as rows hidden with Hide do, and they grow back when shown; the chart and the button do the
/// same over hidden columns; the check box, which moves but doesn't size with cells, keeps its size.
/// FreeX holds a chart's position in pixels, so a chart stayed where it was when rows or columns
/// before it were hidden or resized, and the file was saved with it over other cells; nor did a chart
/// change size over hidden rows, or a shape over rows a filter or a group hid.
/// </summary>
public sealed class DrawingsStayOnTheirCellsTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Fact]
    public void HidingOrResizingRowsAboveAChart_MovesItWithItsCells()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (top, height) = (chart.Top, chart.Height);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 1, 1, hidden: true)).Success.Should().BeTrue();
        chart.Top.Should().BeApproximately(0, 0.01, "row 2, where the chart starts, is now the first row shown");
        chart.Height.Should().BeApproximately(height, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4), "the chart is still on rows 2 to 4");

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 1, 1, hidden: false)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetRowHeightCommand(sheet.Id, 1, 1, 40)).Success.Should().BeTrue();
        chart.Top.Should().BeApproximately(40, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4));

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        (chart.Top, chart.Height).Should().Be((top, height));
    }

    [Fact]
    public void HidingARowInsideAChart_ShrinksIt_AndShowingItGrowsItBack()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var height = chart.Height;
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: true)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4));

        // The last row under it, hidden and shown again: Excel's to marker keeps it in the chart.
        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 4, 4, hidden: true)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - 2 * row, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4));
        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 3, 4, hidden: false)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height, 0.01);

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - 2 * row, 0.01);
        chart.HiddenRowsAtBottomEdge.Should().Be(2u);
    }

    [Fact]
    public void HidingAColumnBeforeAChart_MovesIt_AndOneInsideItShrinksIt()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (left, width) = (chart.Left, chart.Width);

        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 1, 1, hidden: true)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 8, 8, hidden: true)).Success.Should().BeTrue();
        chart.Left.Should().BeApproximately(left - 64, 0.01);
        chart.Width.Should().BeApproximately(width - 64, 0.01);
        ChartColumns(Save(workbook)).Should().Be((6, 8), "the chart is still on G:H");

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        (chart.Left, chart.Width).Should().Be((left, width));
    }

    [Fact]
    public void RowsAFilterHides_ShrinkTheShapeAndTheChartOverThem_AndShowThemAgainWhenCleared()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var (shape, chart) = (sheet.DrawingShapes.Single(), sheet.Charts.Single());
        var (shapeHeight, chartHeight) = (shape.Height, chart.Height);
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        // A1 is the header; the filter keeps every value but 3, which is in row 3.
        var range = GridRange.Parse("A1:A8", sheet.Id);
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["1", "2", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeTrue();
        shape.Height.Should().BeApproximately(shapeHeight - row, 0.01);
        chart.Height.Should().BeApproximately(chartHeight - row, 0.01);

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
        (shape.Height, chart.Height).Should().Be((shapeHeight, chartHeight));
    }

    [Fact]
    public void RowsACollapsedGroupHides_ShrinkTheShape_AndExpandingGrowsItBack()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var height = shape.Height;
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new GroupRowsCommand(sheet.Id, 3, 4, 1)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new CollapseRowGroupCommand(sheet.Id, 1, 3)).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeTrue();
        sheet.IsRowEffectivelyHidden(4).Should().BeTrue();
        shape.Height.Should().BeApproximately(height - 2 * row, 0.01);

        bus.Execute(workbook.Id, new ExpandRowGroupCommand(sheet.Id, 1, 3)).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(height, 0.01, "the rows at the shape's bottom edge are still its own");
    }

    [Fact]
    public void ACheckBoxThatDoesNotSizeWithCells_KeepsItsSizeOverAHiddenRow()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var offsets = new DrawingAnchorRange(new DrawingAnchorPoint(9, 0, 1, 0), new DrawingAnchorPoint(11, 0, 4, 0));
        var checkBox = new FormControlModel
        {
            Kind = FormControlKind.CheckBox,
            Anchor = GridRange.Parse("J2:L5", sheet.Id),
            AnchorOffsets = offsets,
            SizesWithCells = false,
        };
        var button = new FormControlModel
        {
            Kind = FormControlKind.Button,
            Anchor = GridRange.Parse("M2:O5", sheet.Id),
            AnchorOffsets = offsets with { From = offsets.From with { Column = 12 }, To = offsets.To with { Column = 14 } },
        };
        sheet.FormControls.Add(checkBox);
        sheet.FormControls.Add(button);
        var buttonOffsets = button.AnchorOffsets;

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: true)).Success.Should().BeTrue();
        checkBox.AnchorOffsets!.To.Row.Should().Be(5u, "it still covers three rows shown");
        checkBox.Anchor.Should().Be(GridRange.Parse("J2:L6", sheet.Id));
        button.AnchorOffsets.Should().Be(buttonOffsets, "a button moves and sizes with its cells");

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        checkBox.AnchorOffsets.Should().Be(offsets);
        checkBox.Anchor.Should().Be(GridRange.Parse("J2:L5", sheet.Id));
    }

    [Fact]
    public void HidingAChartsFirstRowAndColumn_KeepsItOnThem_ThroughASaveAndReopen_AndShowingThemGivesItsSizeBack()
    {
        // Checked in Excel: the from marker stays on the hidden row and column (saved as col 6, row 1),
        // the chart is 48x29 pt while they are hidden, and 96x43.5 pt again when they are shown.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (left, top, width, height) = (chart.Left, chart.Top, chart.Width, chart.Height);
        var row = sheet.RowHeights.GetValueOrDefault(2u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, 2, hidden: true)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 7, 7, hidden: true)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);
        chart.Width.Should().BeApproximately(width - 64, 0.01);
        var saved = Save(workbook);
        ChartRows(saved).Should().Be((1, 4), "the chart still starts on the hidden row 2");
        ChartColumns(saved).Should().Be((6, 8), "and on the hidden column G");

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, 2, hidden: false)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 7, 7, hidden: false)).Success.Should().BeTrue();
        (chart.Left, chart.Top, chart.Width, chart.Height).Should().Be((left, top, width, height));
        ChartRows(Save(workbook)).Should().Be((1, 4));

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);

        // The file saved while hidden, opened again and the row and column shown.
        var reopened = Reopen(saved);
        var reopenedSheet = reopened.workbook.GetSheetAt(0);
        var reopenedChart = reopenedSheet.Charts.Single();
        reopened.bus.Execute(reopened.workbook.Id, new SetRowsHiddenCommand(reopenedSheet.Id, 2, 2, hidden: false)).Success.Should().BeTrue();
        reopened.bus.Execute(reopened.workbook.Id, new SetColumnsHiddenCommand(reopenedSheet.Id, 7, 7, hidden: false)).Success.Should().BeTrue();
        (reopenedChart.Left, reopenedChart.Top, reopenedChart.Width, reopenedChart.Height).Should().Be((left, top, width, height));
    }

    [Fact]
    public void AFilterOrACollapsedGroupOverTheFirstRow_ShrinksShapesPicturesAndCharts_AndTheyComeBackWhole()
    {
        // Checked in Excel: a filter hiding row 2 makes each object 96x29 pt and clearing it 96x43.5 pt
        // again; a collapsed group over rows 2:3 makes them 96x14.5 pt, and expanding it gives them back.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var (shape, chart) = (sheet.DrawingShapes.Single(), sheet.Charts.Single());
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 2, 10),
            Width = 128,
            Height = shape.Height,
            ImageBytes = [0x89, 0x50, 0x4E, 0x47],
            ContentType = "image/png",
        };
        sheet.Pictures.Add(picture);
        var button = new FormControlModel
        {
            Kind = FormControlKind.Button,
            Anchor = GridRange.Parse("M2:O5", sheet.Id),
            AnchorOffsets = new DrawingAnchorRange(new DrawingAnchorPoint(12, 0, 1, 0), new DrawingAnchorPoint(14, 0, 4, 0)),
        };
        sheet.FormControls.Add(button);
        var objects = () => (shape.Anchor, shape.Height, picture.Height, chart.Top, chart.Height, button.AnchorOffsets);
        var before = objects();
        var row = sheet.RowHeights.GetValueOrDefault(2u, sheet.DefaultRowHeight);

        var range = GridRange.Parse("A1:A8", sheet.Id);
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["3", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        shape.Height.Should().BeApproximately(before.Item2 - row, 0.01);
        picture.Height.Should().BeApproximately(before.Item3 - row, 0.01);
        chart.Height.Should().BeApproximately(before.Item5 - row, 0.01);
        button.AnchorOffsets.Should().Be(before.Item6, "a button is drawn over its anchor cells, which stay the same");
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["2", "3", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();
        objects().Should().Be(before);
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        objects().Should().Be(before);

        bus.Execute(workbook.Id, new GroupRowsCommand(sheet.Id, 2, 3, 1)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new CollapseRowGroupCommand(sheet.Id, 1, 2)).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        shape.Height.Should().BeApproximately(before.Item2 - 2 * row, 0.01);
        picture.Height.Should().BeApproximately(before.Item3 - 2 * row, 0.01);
        chart.Height.Should().BeApproximately(before.Item5 - 2 * row, 0.01);
        bus.Execute(workbook.Id, new ExpandRowGroupCommand(sheet.Id, 1, 2)).Success.Should().BeTrue();
        objects().Should().Be(before);
    }

    [Fact]
    public void AShapeSavedWithItsFirstRowHidden_ComesBackWholeWhenTheRowIsShown()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var height = sheet.DrawingShapes.Single().Height;
        var range = GridRange.Parse("A1:A8", sheet.Id);
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["3", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();

        var reopened = Reopen(Save(workbook));
        var reopenedSheet = reopened.workbook.GetSheetAt(0);
        reopenedSheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        reopened.bus.Execute(reopened.workbook.Id, new SetRowsHiddenCommand(reopenedSheet.Id, 2, 2, hidden: false)).Success.Should().BeTrue();
        reopenedSheet.DrawingShapes.Single().Height.Should().BeApproximately(height, 0.01);
    }

    private static (int From, int To) ChartRows(byte[] saved)
    {
        var anchor = ChartAnchor(saved);
        anchor.Element(Xdr + "to")!.Element(Xdr + "rowOff")!.Value.Should().Be("0");
        return (int.Parse(anchor.Element(Xdr + "from")!.Element(Xdr + "row")!.Value), int.Parse(anchor.Element(Xdr + "to")!.Element(Xdr + "row")!.Value));
    }

    private static (int From, int To) ChartColumns(byte[] saved)
    {
        var anchor = ChartAnchor(saved);
        return (int.Parse(anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value), int.Parse(anchor.Element(Xdr + "to")!.Element(Xdr + "col")!.Value));
    }

    private static XElement ChartAnchor(byte[] saved)
    {
        using var archive = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var stream = entry.Open();
            var anchor = XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor").FirstOrDefault(a => a.Element(Xdr + "graphicFrame") is not null);
            if (anchor is not null)
                return anchor;
        }

        throw new InvalidOperationException("No chart anchor saved");
    }

    private static (Workbook workbook, CommandBus bus) Reopen(byte[] saved)
    {
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(saved));
        return (workbook, new CommandBus(_ => new TestCommandContext(workbook)));
    }

    private static byte[] Save(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        return saved.ToArray();
    }

    // A1 "h" and A2:A8 holding their own row numbers, a shape on D2:E4 and a column chart on G2:H4.
    private static (Workbook, CommandBus) Load()
    {
        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = string.Concat(Enumerable.Range(1, 8).Select(r => r == 1
            ? """<row r="1"><c r="A1" t="inlineStr"><is><t>h</t></is></c></row>"""
            : $"""<row r="{r}"><c r="A{r}"><v>{r}</v></c></row>"""));
        static string Marker(string name, int col, int row) =>
            $"<xdr:{name}><xdr:col>{col}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:{name}>";
        var drawing = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"><xdr:twoCellAnchor>{Marker("from", 3, 1)}{Marker("to", 5, 4)}<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="Rectangle 1"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor><xdr:twoCellAnchor>{Marker("from", 6, 1)}{Marker("to", 8, 4)}<xdr:graphicFrame macro=""><xdr:nvGraphicFramePr><xdr:cNvPr id="3" name="Chart 1"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></xdr:xfrm><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/chart"><c:chart r:id="rId1"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""";
        const string Chart = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><c:chart><c:plotArea><c:layout/><c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:ser><c:idx val="0"/><c:order val="0"/><c:val><c:numRef><c:f>Sheet1!$A$2:$A$8</c:f></c:numRef></c:val></c:ser><c:axId val="1"/><c:axId val="2"/></c:barChart><c:catAx><c:axId val="1"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="b"/><c:crossAx val="2"/></c:catAx><c:valAx><c:axId val="2"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="l"/><c:crossAx val="1"/></c:valAx></c:plotArea></c:chart></c:chartSpace>""";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/><Override PartName="/xl/charts/chart1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/></Types>""",
            ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
            ["xl/worksheets/sheet1.xml"] = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="{Main}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheetData>{rows}</sheetData><drawing r:id="rId1"/></worksheet>""",
            ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
            ["xl/drawings/drawing1.xml"] = drawing,
            ["xl/drawings/_rels/drawing1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart" Target="../charts/chart1.xml"/></Relationships>""",
            ["xl/charts/chart1.xml"] = Chart,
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
