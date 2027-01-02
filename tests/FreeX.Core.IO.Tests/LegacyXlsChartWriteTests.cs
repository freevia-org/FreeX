using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using NPOI.SS.Formula.PTG;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A workbook that did not come from an .xls (a new one, or one opened from .xlsx) has its charts
/// written to the .xls as Excel writes them: a drawing shape of the chart type, an OBJ of the chart
/// kind, and the chart's own record stream after it, with each series' references as formulas.
/// Charts of a kind the writer does not cover (3-D, stock, surface, combinations) are still named in
/// the save warning.
/// </summary>
public sealed class LegacyXlsChartWriteTests
{
    private const ushort BofSid = 0x0809;
    private const ushort EofSid = 0x000A;
    private const ushort ObjSid = 0x005D;
    private const ushort BoundSheetSid = 0x0085;
    private const ushort SeriesSid = 0x1003;
    private const ushort BraiSid = 0x1051;
    private const ushort ChartTypeBarSid = 0x1017;
    private const ushort LegendSid = 0x1015;
    private const ushort TextObjectSid = 0x01B6;

    [Fact]
    public void SavingAModelChart_WritesItAsAnEmbeddedChartWithItsSeriesReferences()
    {
        var workbook = WorkbookWithData(out var sheet);
        sheet.Charts.Add(Chart(sheet, "Sales", ChartType.Column));

        var (bytes, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        var records = Records(bytes);
        var charts = ChartStreams(records);
        charts.Should().ContainSingle();
        charts[0].Select(record => record.Sid).Should().Contain([SeriesSid, ChartTypeBarSid, LegendSid]);
        ChartObjects(records).Should().ContainSingle();
        records.Select(record => record.Sid).Should().NotContain(TextObjectSid,
            "the placeholder's text box goes with it, so nothing follows the chart that Excel would not read");

        var formulas = SeriesFormulas(charts[0]);
        formulas.Should().Contain("$A$2:$A$4").And.Contain("$B$2:$B$4");

        using var reopened = new HSSFWorkbook(new MemoryStream(bytes));
        reopened.GetSheetAt(0).GetRow(1).GetCell(1).NumericCellValue.Should().Be(10);
    }

    [Fact]
    public void SavingSeveralCharts_WritesEachAndKeepsTheSheetOffsetsRight()
    {
        var workbook = WorkbookWithData(out var sheet);
        sheet.Charts.Add(Chart(sheet, "Columns", ChartType.Column));
        sheet.Charts.Add(Chart(sheet, "Bars", ChartType.Bar, top: 400));
        sheet.Charts.Add(Chart(sheet, "Pie", ChartType.Pie, top: 800));
        var second = workbook.AddSheet("After");
        second.SetCell(new CellAddress(second.Id, 1, 1), new Cell { Value = new NumberValue(7) });

        var (bytes, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        var records = Records(bytes);
        ChartStreams(records).Should().HaveCount(3);
        ChartObjects(records).Should().HaveCount(3);
        foreach (var offset in records.Where(record => record.Sid == BoundSheetSid)
                     .Select(record => BitConverter.ToInt32(record.Data, 0)))
        {
            records.Should().Contain(record => record.Position == offset && record.Sid == BofSid,
                "each sheet's offset points at its BOF after the chart records were put in");
        }

        using var reopened = new HSSFWorkbook(new MemoryStream(bytes));
        reopened.GetSheet("After").GetRow(0).GetCell(0).NumericCellValue.Should().Be(7);
    }

    [Fact]
    public void SavingChartsAmongOtherDrawingObjects_MakesOnlyTheChartsPlacesCharts()
    {
        var workbook = WorkbookWithData(out var sheet);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Kind = DrawingShapeKind.Ellipse, Anchor = new CellAddress(sheet.Id, 2, 6), Width = 120, Height = 60, ShapeText = "Hello",
        });
        sheet.TextBoxes.Add(new TextBoxModel { Anchor = new CellAddress(sheet.Id, 8, 6), Text = "A text box", Width = 150, Height = 40 });
        sheet.Charts.Add(Chart(sheet, "Columns", ChartType.Column));
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.Image, ImageBytes = Png, ContentType = "image/png",
            Anchor = new CellAddress(sheet.Id, 14, 6), Width = 100, Height = 60,
        });
        sheet.Comments[new CellAddress(sheet.Id, 2, 2)] = "A note";
        sheet.Charts.Add(Chart(sheet, "Pie", ChartType.Pie, top: 400));

        var (bytes, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        ChartStreams(Records(bytes)).Should().HaveCount(2);
        ChartObjects(Records(bytes)).Should().HaveCount(2);
        var back = new LegacyXlsFileAdapter().Load(new MemoryStream(bytes)).Sheets[0];
        back.DrawingShapes.Should().ContainSingle().Which.ShapeText.Should().Be("Hello");
        back.DrawingShapes[0].Kind.Should().Be(DrawingShapeKind.Ellipse);
        back.TextBoxes.Should().ContainSingle().Which.Text.Should().Be("A text box");
        back.Pictures.Should().ContainSingle().Which.ImageBytes.Should().Equal(Png);
        back.Comments.Should().ContainSingle().Which.Value.Should().Be("A note");
        back.Charts.Should().HaveCount(2);
    }

    private static readonly byte[] Png = Convert.FromHexString(
        "89504E470D0A1A0A0000000D49484452000000010000000108060000001F15C4890000000D4944415478DA63FCFFFF3F0300050001FE0D0A2DB40000000049454E44AE426082");

    [Fact]
    public void SavingAChartOfAKindNotWritten_StillNamesItInTheWarning()
    {
        var workbook = WorkbookWithData(out var sheet);
        sheet.Charts.Add(Chart(sheet, "Columns", ChartType.Column));
        // A column chart with both line and XY series, three groups, has no BIFF form this writer
        // makes.
        var combo = Chart(sheet, "Combo", ChartType.Column, top: 400);
        combo.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4));
        combo.UseComboLineForSecondarySeries = true;
        combo.ComboLineSeriesIndexes = [1];
        combo.ComboScatterSeriesIndexes = [2];
        sheet.Charts.Add(combo);

        var (bytes, warnings) = Save(workbook);

        warnings.Should().ContainSingle().Which.Should()
            .StartWith("[xls-save]: Saving to the Excel 97-2003 format does not write this workbook's 1 chart yet");
        ChartStreams(Records(bytes)).Should().ContainSingle();
    }

    [Fact]
    public void ANoteOnAnEmptyCell_NextToAChart_IsReadAfterAnEditedSave()
    {
        // The save keeps a sheet's drawing as it was when the sheet has a chart, and writes no
        // record for an empty cell: the note is then only in its NOTE record, which is read too.
        var workbook = WorkbookWithData(out var sheet);
        sheet.Comments[new CellAddress(sheet.Id, 2, 3)] = "A note";
        sheet.Charts.Add(Chart(sheet, "Sales", ChartType.Column));
        var (bytes, _) = Save(workbook);

        var adapter = new LegacyXlsFileAdapter();
        var opened = adapter.Load(new MemoryStream(bytes));
        var data = opened.Sheets[0];
        data.SetCell(new CellAddress(data.Id, 30, 1), new NumberValue(1));
        using var resaved = new MemoryStream();
        adapter.SaveWithWarnings(opened, resaved).Warnings.Should().BeEmpty();

        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(resaved.ToArray())).Sheets[0];
        reloaded.Comments.Should().ContainSingle().Which.Should().Be(
            new KeyValuePair<CellAddress, string>(new CellAddress(reloaded.Id, 2, 3), "A note"));
    }

    private static Workbook WorkbookWithData(out Sheet sheet)
    {
        var workbook = new Workbook("Charts");
        sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new TextValue("Month") });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new Cell { Value = new TextValue("Sales") });
        string[] months = ["Jan", "Feb", "Mar"];
        for (var row = 0; row < months.Length; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, 1), new Cell { Value = new TextValue(months[row]) });
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, 2), new Cell { Value = new NumberValue(10 * (row + 1)) });
        }

        return workbook;
    }

    private static ChartModel Chart(Sheet sheet, string name, ChartType type, double top = 50) => new()
    {
        Name = name,
        Type = type,
        Title = name,
        DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
        Left = 200,
        Top = top,
        Width = 400,
        Height = 300,
    };

    private static (byte[] Bytes, IReadOnlyList<string> Warnings) Save(Workbook workbook)
    {
        using var output = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, output);
        return (output.ToArray(), result.Warnings);
    }

    private sealed record RawRecord(int Position, ushort Sid, byte[] Data);

    private static List<RawRecord> Records(byte[] file)
    {
        var fileSystem = new POIFSFileSystem(new MemoryStream(file));
        using var input = fileSystem.CreateDocumentInputStream("Workbook");
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        var stream = buffer.ToArray();
        var records = new List<RawRecord>();
        for (var position = 0; position + 4 <= stream.Length;)
        {
            var sid = BitConverter.ToUInt16(stream, position);
            int length = BitConverter.ToUInt16(stream, position + 2);
            records.Add(new RawRecord(position, sid, stream[(position + 4)..(position + 4 + length)]));
            position += 4 + length;
        }

        return records;
    }

    // Each chart's records, from its BOF (substream type 0x20) to its EOF.
    private static List<List<RawRecord>> ChartStreams(List<RawRecord> records)
    {
        var charts = new List<List<RawRecord>>();
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index].Sid != BofSid || BitConverter.ToUInt16(records[index].Data, 2) != 0x20)
                continue;
            var chart = new List<RawRecord>();
            var depth = 0;
            for (; index < records.Count; index++)
            {
                chart.Add(records[index]);
                if (records[index].Sid == BofSid)
                    depth++;
                else if (records[index].Sid == EofSid && --depth == 0)
                    break;
            }

            charts.Add(chart);
        }

        return charts;
    }

    // OBJ records whose first subrecord (ftCmo) names the chart kind (5).
    private static List<RawRecord> ChartObjects(List<RawRecord> records) =>
        records.Where(record => record.Sid == ObjSid && record.Data.Length >= 6 &&
                                BitConverter.ToUInt16(record.Data, 0) == 0x0015 &&
                                BitConverter.ToUInt16(record.Data, 4) == 5).ToList();

    // The areas the series' references name.
    private static List<string> SeriesFormulas(List<RawRecord> chart)
    {
        var formulas = new List<string>();
        foreach (var brai in chart.Where(record => record.Sid == BraiSid && record.Data[1] == 2))
        {
            int length = BitConverter.ToUInt16(brai.Data, 6);
            if (length == 0)
                continue;
            var tokens = Ptg.ReadTokens(length, new NPOI.Util.LittleEndianByteArrayInputStream(brai.Data, 8));
            formulas.AddRange(tokens.OfType<Area3DPtg>().Select(area =>
                new NPOI.SS.Util.AreaReference(new NPOI.SS.Util.CellReference(area.FirstRow, area.FirstColumn, true, true),
                    new NPOI.SS.Util.CellReference(area.LastRow, area.LastColumn, true, true), NPOI.SS.SpreadsheetVersion.EXCEL97)
                    .FormatAsString()));
        }

        return formulas;
    }
}
