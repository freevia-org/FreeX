using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Charts read from an .xls (Fixtures/XlsCharts.xls, made in Excel): embedded charts and chart
/// sheets come into the model as the same charts read from an .xlsx would, and an .xls save keeps
/// the file's own charts.
/// </summary>
public sealed class XlsChartReaderTests
{
    private static readonly string FixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "XlsCharts.xls");

    private static XlsxLoadResult Load(byte[] bytes) => new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes));

    private static XlsxLoadResult LoadFixture() => Load(File.ReadAllBytes(FixturePath));

    [Fact]
    public void ChartsOnASheet_AreReadWithTheirKindRangeTitlesAxesAndLegend()
    {
        var result = LoadFixture();
        var data = result.Workbook.Sheets.Single(sheet => sheet.Name == "Data");
        var sheet = result.Workbook.Sheets.Single(sheet => sheet.Name == "Charts");

        sheet.Charts.Select(chart => chart.Name).Should().Equal("Sales", "Share", "Both");
        var sales = sheet.Charts[0];
        sales.Type.Should().Be(ChartType.Column);
        sales.DataRange.Should().Be(new GridRange(new CellAddress(data.Id, 1, 1), new CellAddress(data.Id, 5, 2)));
        sales.Title.Should().Be("Sales");
        sales.XAxisTitle.Should().Be("Month");
        sales.YAxisTitle.Should().Be("Units");
        sales.YAxisMinimum.Should().Be(0);
        sales.YAxisMaximum.Should().Be(50);
        sales.ShowLegend.Should().BeTrue();
        sales.LegendPosition.Should().Be(ChartLegendPosition.Bottom);
        // Placed at 10 pt, 10 pt and 240 by 160 pt in Excel: 13.3, 13.3, 320 by 213 px.
        sales.Left.Should().BeApproximately(13.3, 1);
        sales.Top.Should().BeApproximately(13.3, 1);
        sales.Width.Should().BeApproximately(320, 1);
        sales.Height.Should().BeApproximately(213, 4);

        var share = sheet.Charts[1];
        share.Type.Should().Be(ChartType.Pie);
        share.ShowLegend.Should().BeFalse();
        share.ShowDataLabels.Should().BeTrue();
        share.ShowDataLabelPercentage.Should().BeTrue();

        var both = sheet.Charts[2];
        both.Type.Should().Be(ChartType.Column);
        both.DataRange.Should().Be(new GridRange(new CellAddress(data.Id, 1, 1), new CellAddress(data.Id, 5, 3)));
        both.ComboLineSeriesIndexes.Should().Equal(1);
        both.SecondaryAxisSeriesIndexes.Should().Equal(1);

        sheet.DrawingShapes.Should().ContainSingle(shape => shape.Name == "Box");
        result.Warnings.Should().NotContain(warning => warning.Contains("chart", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AChartSheet_IsReadAsAChartSheet_AndTheWorkbookKeepsItsFormulasAndFormats()
    {
        // A chart sheet made NPOI's sheet reader fail, and the whole workbook opened as values only.
        var result = LoadFixture();

        result.Warnings.Should().NotContain(warning => warning.Contains("values only", StringComparison.OrdinalIgnoreCase));
        result.Workbook.Sheets.Select(sheet => sheet.Name).Should().Equal("Data", "Charts", "Bars");
        var bars = result.Workbook.Sheets[2];
        bars.IsChartsheet.Should().BeTrue();
        var chart = bars.Charts.Should().ContainSingle().Subject;
        chart.Type.Should().Be(ChartType.Bar);
        chart.Title.Should().Be("Bars");
        var data = result.Workbook.Sheets[0];
        chart.DataRange.Should().Be(new GridRange(new CellAddress(data.Id, 1, 1), new CellAddress(data.Id, 5, 2)));
        (data.GetCell(new CellAddress(data.Id, 3, 2))?.Value as NumberValue)?.Value.Should().Be(20);
    }

    [Fact]
    public void ASave_KeepsTheFilesCharts_AndOpensWithTheSameCharts()
    {
        var bytes = File.ReadAllBytes(FixturePath);
        var loaded = Load(bytes);
        var data = loaded.Workbook.Sheets[0];
        data.SetCell(new CellAddress(data.Id, 10, 1), new NumberValue(42));

        using var saved = new MemoryStream();
        var save = new LegacyXlsFileAdapter().SaveWithWarnings(loaded.Workbook, saved);

        save.Warnings.Should().BeEmpty();
        ChartRecordTypes(saved.ToArray()).Should().Equal(ChartRecordTypes(bytes));
        var reloaded = Load(saved.ToArray());
        reloaded.Workbook.Sheets[1].Charts.Select(chart => (chart.Name, chart.Type, chart.Title))
            .Should().Equal(loaded.Workbook.Sheets[1].Charts.Select(chart => (chart.Name, chart.Type, chart.Title)));
        reloaded.Workbook.Sheets[2].IsChartsheet.Should().BeTrue();
        reloaded.Workbook.Sheets[2].Charts.Single().Title.Should().Be("Bars");
    }

    [Fact]
    public void AChangedChart_IsNamed_AndTheFileKeepsItsOwnChart()
    {
        var loaded = LoadFixture();
        loaded.Workbook.Sheets[1].Charts[0].Title = "Changed";

        using var saved = new MemoryStream();
        var save = new LegacyXlsFileAdapter().SaveWithWarnings(loaded.Workbook, saved);

        save.Warnings.Should().Contain(warning => warning.Contains("charts were changed", StringComparison.Ordinal));
        Load(saved.ToArray()).Workbook.Sheets[1].Charts[0].Title.Should().Be("Sales");
    }

    [Fact]
    public void AChartThatCannotBeRead_IsNamed_AndTheSheetsOtherChartsAndShapesLoad()
    {
        // The first chart's BAR record (0x1017, 6 bytes) becomes a record of no known chart kind.
        var bytes = File.ReadAllBytes(FixturePath);
        var bar = IndexOf(bytes, [0x17, 0x10, 0x06, 0x00]);
        bar.Should().BeGreaterThan(0);
        bytes[bar] = 0x99;

        var result = Load(bytes);

        var sheet = result.Workbook.Sheets.Single(sheet => sheet.Name == "Charts");
        sheet.Charts.Select(chart => chart.Name).Should().Equal("Share", "Both");
        sheet.DrawingShapes.Should().ContainSingle(shape => shape.Name == "Box");
        result.Warnings.Should().ContainSingle(warning => warning.Contains("chart 'Sales'", StringComparison.Ordinal))
            .Which.Should().Contain("kept when the workbook is saved as .xls");
        result.Warnings.Should().NotContain(warning => warning.Contains("This workbook has 1 chart", StringComparison.Ordinal));
    }

    [Fact]
    public void ChartsFromAnXls_AreSavedToAnXlsx()
    {
        var loaded = LoadFixture();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(loaded.Workbook, saved);
        var reloaded = new XlsxFileAdapter().LoadWithWarnings(new MemoryStream(saved.ToArray())).Workbook;

        reloaded.Sheets.Single(sheet => sheet.Name == "Charts").Charts
            .Select(chart => (chart.Type, chart.Title, chart.XAxisTitle))
            .Should().Equal((ChartType.Column, "Sales", "Month"), (ChartType.Pie, null, null), (ChartType.Column, null, null));
        // The .xlsx writer writes a chart sheet it did not open from an .xlsx as a sheet holding
        // its chart, as for one made in FreeX.
        reloaded.Sheets.Single(sheet => sheet.Name == "Bars").Charts.Single().Title.Should().Be("Bars");
    }

    // The BOF types of the chart substreams and the chart OBJ ids, sheet by sheet.
    private static List<string> ChartRecordTypes(byte[] bytes)
    {
        using var hssf = new HSSFWorkbook(new MemoryStream(bytes));
        var types = new List<string>();
        for (var index = 0; index < hssf.NumberOfSheets; index++)
        {
            foreach (var record in ((HSSFSheet)hssf.GetSheetAt(index)).Sheet.Records)
            {
                if (record is BOFRecord bof)
                    types.Add($"{index}:BOF {bof.Type}");
                else if (record is ObjRecord obj &&
                         obj.SubRecords.OfType<CommonObjectDataSubRecord>().FirstOrDefault() is { ObjectType: CommonObjectType.Chart } common)
                {
                    types.Add($"{index}:chart {common.ObjectId}");
                }
            }
        }
        return types;
    }

    private static int IndexOf(byte[] bytes, byte[] pattern)
    {
        for (var index = 0; index + pattern.Length <= bytes.Length; index++)
        {
            if (bytes.AsSpan(index, pattern.Length).SequenceEqual(pattern))
                return index;
        }
        return -1;
    }
}
