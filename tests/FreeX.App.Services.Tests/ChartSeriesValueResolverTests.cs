using System.Xml.Linq;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ChartSeriesValueResolverTests
{
    [Fact]
    public void LiveDateCategoriesKeepNumericTimeFromAnotherSheet()
    {
        var workbook = new Workbook("Test");
        var data = workbook.AddSheet("Data");
        var dates = workbook.AddSheet("Dates");
        dates.SetCell(CellAddress.Parse("A1", dates.Id), new NumberValue(46000.375));
        dates.SetCell(CellAddress.Parse("A2", dates.Id), new NumberValue(46000.42));
        var chart = new ChartModel
        {
            Type = ChartType.Line, XAxisIsDateAxis = true,
            DataRange = GridRange.Parse("A1:B3", data.Id),
            VerbatimSeriesFormulas = [new(0, "Data!$B$2:$B$3", "Dates!$A$1:$A$2", null)]
        };
        var values = ChartSeriesValueResolver.Create(workbook, chart)!;
        Assert.Equal(new double?[] { 46000.375, 46000.42 }, values[0].CategoryDatePositions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentRangesRemainLiveAcrossXlsxRoundTrip(bool otherSheet)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var valuesSheet = otherSheet ? workbook.AddSheet("Other Sheet") : sheet;
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Category {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 2));
        }
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Second"));
        valuesSheet.SetCell(new CellAddress(valuesSheet.Id, 6, 6), new NumberValue(42));
        valuesSheet.SetCell(new CellAddress(valuesSheet.Id, 7, 6), new NumberValue(84));
        var sheetName = valuesSheet.Name.Replace("'", "''");
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            SeriesColumnMappings = [new(0, 2), new(1, 3)],
            VerbatimSeriesFormulas = [new(1, $"'{sheetName}'!$F$6:$F$7", null, null)]
        };
        sheet.Charts.Add(chart);
        AssertValues(workbook, chart, sheet);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream);
        var loadedSheet = loaded.GetSheet("Data")!;
        var loadedChart = loadedSheet.Charts.Single();
        AssertValues(loaded, loadedChart, loadedSheet);
        var updatedSheet = loaded.GetSheet(sheetName)!;
        updatedSheet.SetCell(new CellAddress(updatedSheet.Id, 6, 6), new NumberValue(99));
        var updated = ChartSeriesValueResolver.Create(loaded, loadedChart)!;
        Assert.Equal(99, updated[1].Values![0]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IndependentCategoriesRemainLiveAcrossXlsxRoundTrip(bool otherSheet, bool originalCategories)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var labels = otherSheet ? workbook.AddSheet("Labels") : sheet;
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Old {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 2));
            labels.SetCell(new CellAddress(labels.Id, row + 4, 8), new TextValue($"New {row}"));
        }
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, originalCategories ? 1u : 2u), new CellAddress(sheet.Id, 4, 3)),
            FirstRowIsHeader = true,
            FirstColIsCategories = originalCategories,
            SeriesColumnMappings = [new(0, 2), new(1, 3)],
            VerbatimSeriesFormulas = [new(0, null, $"'{labels.Name}'!$H$6:$H$8", null),
                new(1, null, $"'{labels.Name}'!$H$6:$H$8", null)]
        };
        sheet.Charts.Add(chart);
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream);
        var loadedChart = loaded.GetSheet("Data")!.Charts.Single();
        var values = ChartSeriesValueResolver.Create(loaded, loadedChart);
        Assert.NotNull(values);
        Assert.Equal(new[] { "New 2", "New 3", "New 4" }, values[0].Categories);
        var loadedSheet = loaded.GetSheet("Data")!;
        var reader = ViewportService.CreateChartDataCellReader(loaded, loadedChart, includeHiddenCells: true);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            (raw, text) = reader(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out value);
        }
        var request = ChartLayoutRequestBuilder.TryBuild(loadedChart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), loadedSheet,
            ChartSeriesNameResolver.Create(loaded, loadedChart), values)!;
        Assert.Equal(2, request.Series.Count);
        Assert.Equal(new double?[] { 2, 3, 4 }, request.Series.Single(item => item.SeriesIndex == 0).Values);
        Assert.Equal(new[] { "New 2", "New 3", "New 4" }, request.Categories);
        var labelSheet = loaded.GetSheet(labels.Name)!;
        labelSheet.SetCell(new CellAddress(labelSheet.Id, 6, 8), new TextValue("Changed"));
        Assert.Equal("Changed", ChartSeriesValueResolver.Create(loaded, loadedChart)![0].Categories![0]);
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("add")]
    [InlineData("replace")]
    public void TransposedMembershipChangesRenderLiveAfterRoundTrip(string operation)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        for (uint col = 2; col <= 4; col++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new TextValue($"Category {col}"));
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        }
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row + 1, 1), new TextValue($"Series {row}"));
        other.SetCell(new CellAddress(other.Id, 2, 1), new NumberValue(90));
        other.SetCell(new CellAddress(other.Id, 3, 1), new NumberValue(91));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:D4", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            SeriesInRows = true
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var add = operation != "remove";
        IWorkbookCommand command = add
            ? new AddChartSeriesReferenceCommand(sheet.Id, chart.Id, "'Data'!$A$2", "'Other'!$A$2:$A$3")
            : new RemoveChartSeriesCommand(sheet.Id, chart.Id, 1);
        Assert.True(command.Apply(context).Success);

        var removals = new List<RemoveChartSeriesCommand>();
        if (operation == "replace")
        {
            for (var i = 0; i < 3; i++)
            {
                var removal = new RemoveChartSeriesCommand(sheet.Id, chart.Id, 0);
                Assert.True(removal.Apply(context).Success);
                removals.Add(removal);
            }
        }

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedSheet = loaded.GetSheet("Data")!;
        var loadedChart = loadedSheet.Charts.Single();
        loaded.GetSheet("Other")!.SetCell(new CellAddress(loaded.GetSheet("Other")!.Id, 2, 1), new NumberValue(99));
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 2, 2), new NumberValue(77));
        var reader = ViewportService.CreateChartDataCellReader(loaded, loadedChart, includeHiddenCells: true);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            (raw, text) = reader(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out value);
        }
        var request = ChartLayoutRequestBuilder.TryBuild(loadedChart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), loadedSheet,
            ChartSeriesNameResolver.Create(loaded, loadedChart), ChartSeriesValueResolver.Create(loaded, loadedChart))!;
        if (operation == "replace")
        {
            Assert.Equal(new double?[] { 99, 91 }, Assert.Single(request.Series).Values);
            foreach (var removal in removals.AsEnumerable().Reverse())
                removal.Revert(context);
            command.Revert(context);
            Assert.True(chart.SeriesInRows);
            Assert.Equal(GridRange.Parse("A1:D4", sheet.Id), chart.DataRange);
            return;
        }
        Assert.Equal(add ? 4 : 2, request.Series.Count);
        Assert.Equal(new double?[] { 77, 23, 24 }, request.Series.Single(item => item.SeriesIndex == 0).Values);
        Assert.Equal(new[] { "Category 2", "Category 3", "Category 4" }, request.Categories);
        if (add)
            Assert.Equal(new double?[] { 99, 91 }, request.Series.Single(item => item.SeriesIndex == 3).Values);
        command.Revert(context);
        Assert.True(chart.SeriesInRows);
        Assert.Equal(GridRange.Parse("A1:D4", sheet.Id), chart.DataRange);
    }

    [Theory]
    [InlineData(ChartType.Scatter, false)]
    [InlineData(ChartType.Scatter, true)]
    [InlineData(ChartType.Bubble, false)]
    [InlineData(ChartType.Bubble, true)]
    public void IndependentXyReferencesRenderLiveAfterRoundTrip(ChartType type, bool rows)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        for (uint row = 1; row <= 5; row++)
        for (uint col = 1; col <= 5; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        for (uint row = 2; row <= 4; row++)
        for (uint col = 1; col <= 3; col++)
            other.SetCell(new CellAddress(other.Id, row, col), new NumberValue(row * 100 + col));
        var chart = new ChartModel
        {
            Type = type, DataRange = GridRange.Parse(rows ? "A1:D5" : "A1:E4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, SeriesInRows = rows
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var context = new CommandContext(workbook);
        var command = new SetChartXySeriesReferencesCommand(sheet.Id, chart.Id, 0,
            "'Other'!$A$2", "'Other'!$A$2:$A$4", "'Other'!$B$2:$B$4",
            type == ChartType.Bubble ? "'Other'!$C$2:$C$4" : null);
        Assert.True(command.Apply(context).Success);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedSheet = loaded.GetSheet("Data")!;
        var loadedChart = loadedSheet.Charts.Single();
        var otherSheet = loaded.GetSheet("Other")!;
        otherSheet.SetCell(new CellAddress(otherSheet.Id, 2, 1), new NumberValue(999));
        otherSheet.SetCell(new CellAddress(otherSheet.Id, 2, 2), new NumberValue(888));
        otherSheet.SetCell(new CellAddress(otherSheet.Id, 2, 3), new NumberValue(777));
        var reader = ViewportService.CreateChartDataCellReader(loaded, loadedChart, includeHiddenCells: true);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            (raw, text) = reader(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out value);
        }
        var request = ChartLayoutRequestBuilder.TryBuild(loadedChart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), loadedSheet,
            ChartSeriesNameResolver.Create(loaded, loadedChart), ChartSeriesValueResolver.Create(loaded, loadedChart))!;
        var first = request.Series.Single(item => item.SeriesIndex == 0);
        Assert.Equal(999, first.XValues![0]);
        Assert.Equal(888, first.Values[0]);
        if (type == ChartType.Bubble) Assert.Equal(777, first.SizeValues![0]);
        Assert.True(request.Series.Count >= 2);
        command.Revert(context);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void XyMembershipChangesSurviveSaveAndUndo(ChartType type)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        for (uint row = 1; row <= 4; row++)
        for (uint col = 1; col <= 5; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        for (uint row = 2; row <= 4; row++)
        for (uint col = 1; col <= 3; col++)
            other.SetCell(new CellAddress(other.Id, row, col), new NumberValue(row * 100 + col));
        var chart = new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:E4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var context = new CommandContext(workbook);
        var add = new AddChartXySeriesReferencesCommand(sheet.Id, chart.Id, "'Other'!$A$2",
            "'Other'!$A$2:$A$4", "'Other'!$B$2:$B$4", type == ChartType.Bubble ? "'Other'!$C$2:$C$4" : null);
        Assert.True(add.Apply(context).Success);
        var remove = new RemoveChartSeriesCommand(sheet.Id, chart.Id, 0);
        Assert.True(remove.Apply(context).Success);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var restored = loaded.GetSheet("Data")!.Charts.Single();
        Assert.Equal(ChartTypeSupport.GetDataSeriesCount(chart), ChartTypeSupport.GetDataSeriesCount(restored));
        var formulas = restored.VerbatimSeriesFormulas!;
        Assert.Contains(formulas, item => item.ValFormula == "'Other'!$B$2:$B$4" &&
            item.CatFormula == "'Other'!$A$2:$A$4" &&
            (type != ChartType.Bubble || item.BubbleSizeFormula == "'Other'!$C$2:$C$4"));
        remove.Revert(context);
        add.Revert(context);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void IndependentXyReferencesWithoutCachesRemainExportable(ChartType type)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        for (uint row = 2; row <= 4; row++)
        for (uint col = 1; col <= 3; col++)
            other.SetCell(new CellAddress(other.Id, row, col), new NumberValue(row * 10 + col));
        var chart = new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:D4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true
        };
        sheet.Charts.Add(chart);
        var command = new SetChartXySeriesReferencesCommand(sheet.Id, chart.Id, 0,
            "'Other'!$A$2", "'Other'!$A$2:$A$4", "'Other'!$B$2:$B$4",
            type == ChartType.Bubble ? "'Other'!$C$2:$C$4" : null);
        Assert.True(command.Apply(new CommandContext(workbook)).Success);
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Update, true))
        {
            var entry = zip.Entries.Single(item => item.FullName.StartsWith("xl/charts/chart") && item.FullName.EndsWith(".xml"));
            System.Xml.Linq.XDocument xml;
            using (var input = entry.Open()) xml = System.Xml.Linq.XDocument.Load(input);
            xml.Descendants().Where(element => element.Name.LocalName is "numCache" or "strCache").Remove();
            using var output = entry.Open();
            output.SetLength(0);
            xml.Save(output);
        }
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        Assert.Single(loaded.GetSheet("Data")!.Charts);
        using var resaved = new MemoryStream();
        adapter.Save(loaded, resaved);
        resaved.Position = 0;
        Assert.Single(adapter.Load(resaved).GetSheet("Data")!.Charts);
    }

    [Theory]
    [InlineData(StockChartSubtype.HighLowClose)]
    [InlineData(StockChartSubtype.OpenHighLowClose)]
    [InlineData(StockChartSubtype.VolumeHighLowClose)]
    [InlineData(StockChartSubtype.VolumeOpenHighLowClose)]
    public void StockDimensionReferencesRemainLiveAcrossXlsxRoundTrip(StockChartSubtype subtype)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        var dimensions = ChartStockReferencePlanner.Dimensions(subtype);
        for (uint row = 1; row <= 4; row++)
        for (uint col = 1; col <= 6; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        for (uint row = 2; row <= 4; row++)
        {
            other.SetCell(new CellAddress(other.Id, row, 1), new NumberValue(row * 100));
            other.SetCell(new CellAddress(other.Id, row, 2), new TextValue($"Day {row}"));
        }
        other.SetCell(new CellAddress(other.Id, 1, 1), new TextValue("New high"));
        var chart = new ChartModel
        {
            Type = ChartType.Stock, StockSubtype = subtype,
            DataRange = GridRange.Parse($"A1:{CellAddress.NumberToColumnName((uint)dimensions.Count + 1)}4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var references = ChartStockReferencePlanner.GetReferences(workbook, chart)
            .Select(item => item with { CategoryFormula = "'Other'!$B$2:$B$4" }).ToList();
        var highIndex = references.FindIndex(item => item.Dimension == StockChartDimension.High);
        references[highIndex] = references[highIndex] with
        {
            ValuesFormula = "'Other'!$A$2:$A$4", NameFormula = "'Other'!$A$1"
        };
        var command = new SetChartStockDataReferencesCommand(sheet.Id, chart.Id, references);
        Assert.True(command.Apply(new CommandContext(workbook)).Success);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedSheet = loaded.GetSheet("Data")!;
        var loadedChart = loadedSheet.Charts.Single();
        Assert.Equal(dimensions, loadedChart.StockDataReferences.Select(item => item.Dimension));
        var otherSheet = loaded.GetSheet("Other")!;
        otherSheet.SetCell(new CellAddress(otherSheet.Id, 2, 1), new NumberValue(999));
        otherSheet.SetCell(new CellAddress(otherSheet.Id, 1, 1), new TextValue("Changed high"));
        var reader = ViewportService.CreateChartDataCellReader(loaded, loadedChart, includeHiddenCells: true);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            (raw, text) = reader(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out value);
        }
        var request = ChartLayoutRequestBuilder.TryBuild(loadedChart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), loadedSheet,
            ChartSeriesNameResolver.Create(loaded, loadedChart), ChartSeriesValueResolver.Create(loaded, loadedChart))!;
        var stock = Assert.Single(request.Series);
        Assert.Equal(999, stock.HighValues![0]);
        Assert.Contains("Changed high", stock.StockLegendNames!);
        Assert.Equal(new[] { "Day 2", "Day 3", "Day 4" }, request.Categories);
        Assert.Equal(dimensions.Contains(StockChartDimension.Volume), stock.VolumeValues is not null);
        Assert.Equal(dimensions.Contains(StockChartDimension.Open), stock.OpenValues is not null);
        otherSheet.HiddenRows.Add(3);
        var filtered = ChartLayoutRequestBuilder.TryBuild(loadedChart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), loadedSheet,
            ChartSeriesNameResolver.Create(loaded, loadedChart), ChartSeriesValueResolver.Create(loaded, loadedChart))!;
        Assert.Equal(new[] { 0, 2 }, filtered.SourcePointIndexes);
        Assert.Equal(new[] { "Day 2", "Day 4" }, filtered.Categories);
        Assert.Equal(2, Assert.Single(filtered.Series).HighValues!.Count);
        loadedChart.ShowDataInHiddenRowsAndColumns = true;
        var unfiltered = ChartLayoutRequestBuilder.TryBuild(loadedChart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), loadedSheet,
            ChartSeriesNameResolver.Create(loaded, loadedChart), ChartSeriesValueResolver.Create(loaded, loadedChart))!;
        Assert.Null(unfiltered.SourcePointIndexes);
        Assert.Equal(3, Assert.Single(unfiltered.Series).HighValues!.Count);
        using var native = new MemoryStream();
        var nativeAdapter = new NativeJsonAdapter();
        nativeAdapter.Save(workbook, native);
        native.Position = 0;
        var nativeChart = nativeAdapter.Load(native).GetSheet("Data")!.Charts.Single();
        Assert.Equal(chart.StockDataReferences, nativeChart.StockDataReferences);
        var reedited = loadedChart.StockDataReferences.Select(item => item.Dimension == StockChartDimension.Low
            ? item with { ValuesFormula = "'Other'!$A$2:$A$4" } : item).ToArray();
        Assert.True(new SetChartStockDataReferencesCommand(loadedSheet.Id, loadedChart.Id, reedited)
            .Apply(new CommandContext(loaded)).Success);
        using var resaved = new MemoryStream();
        adapter.Save(loaded, resaved);
        resaved.Position = 0;
        var twiceLoaded = adapter.Load(resaved).GetSheet("Data")!.Charts.Single();
        Assert.Equal("'Other'!$A$2:$A$4", twiceLoaded.StockDataReferences.Single(item => item.Dimension == StockChartDimension.Low).ValuesFormula);
        command.Revert(new CommandContext(workbook));
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StockTypeSwitchPreservesIndependentSourcesAndUndo(bool volume)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        for (uint row = 2; row <= 4; row++)
        {
            other.SetCell(new CellAddress(other.Id, row, 1), new NumberValue(row * 10));
            other.SetCell(new CellAddress(other.Id, row, 2), new TextValue($"Day {row}"));
        }
        var references = new List<ChartStockDataReference>();
        if (volume) references.Add(new(StockChartDimension.Volume, 0, "Other!$A$2:$A$4", CategoryFormula: "Other!$B$2:$B$4"));
        references.AddRange([
            new(StockChartDimension.High, 4, "Other!$A$2:$A$4", CategoryFormula: "Other!$B$2:$B$4"),
            new(StockChartDimension.Low, 8, "Other!$A$2:$A$4", CategoryFormula: "Other!$B$2:$B$4"),
            new(StockChartDimension.Close, 12, "Other!$A$2:$A$4", CategoryFormula: "Other!$B$2:$B$4")
        ]);
        var chart = new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = volume ? StockChartSubtype.VolumeHighLowClose : StockChartSubtype.HighLowClose,
            DataRange = GridRange.Parse("A1:D4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            StockDataReferences = references, StockPriceSeriesIndexes = [4, 8, 12],
            SeriesFormats = [new(4, StrokeThickness: 3)]
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var context = new CommandContext(workbook);
        var change = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Line);
        Assert.True(change.Apply(context).Success);
        Assert.Equal(references.Count, ChartTypeSupport.GetDataSeriesCount(chart));
        Assert.Equal(volume ? 1 : 0, Assert.Single(chart.SeriesFormats).SeriesIndex);
        other.SetCell(new CellAddress(other.Id, 2, 1), new NumberValue(999));
        var values = ChartSeriesValueResolver.Create(workbook, chart)!;
        Assert.All(values.Values, value => Assert.Equal(999, value.Values![0]));
        var reader = ViewportService.CreateChartDataCellReader(workbook, chart, includeHiddenCells: true);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            (raw, text) = reader(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out value);
        }
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), sheet,
            ChartSeriesNameResolver.Create(workbook, chart), values)!;
        Assert.Equal(references.Count, request.Series.Count);
        Assert.All(request.Series, series => Assert.Equal(999, series.Values[0]));
        Assert.Equal(new[] { "Day 2", "Day 3", "Day 4" }, request.Categories);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedChart = loaded.GetSheet("Data")!.Charts.Single();
        Assert.Equal(references.Count, ChartTypeSupport.GetDataSeriesCount(loadedChart));
        Assert.Equal(999, ChartSeriesValueResolver.Create(loaded, loadedChart)![0].Values![0]);

        var edit = new SetChartSeriesValuesCommand(sheet.Id, chart.Id, volume ? 1 : 0, "Data!$B$2:$B$4");
        Assert.True(edit.Apply(context).Success);
        var back = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock);
        Assert.True(back.Apply(context).Success);
        Assert.Equal("Data!$B$2:$B$4", chart.StockDataReferences.Single(x => x.Dimension == StockChartDimension.High).ValuesFormula);
        back.Revert(context);
        edit.Revert(context);
        change.Revert(context);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void StockAndXySwitchPreservesLiveIndependentSources(ChartType target)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other");
        for (uint row = 2; row <= 4; row++)
        {
            other.SetCell(new CellAddress(other.Id, row, 1), new NumberValue(row));
            other.SetCell(new CellAddress(other.Id, row, 2), new NumberValue(row * 10));
        }
        var chart = new ChartModel
        {
            Type = ChartType.Stock, StockSubtype = StockChartSubtype.HighLowClose,
            DataRange = GridRange.Parse("A1:D4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            StockDataReferences = [
                new(StockChartDimension.High, 0, "Other!$B$2:$B$4", CategoryFormula: "Other!$A$2:$A$4"),
                new(StockChartDimension.Low, 1, "Other!$B$2:$B$4", CategoryFormula: "Other!$A$2:$A$4"),
                new(StockChartDimension.Close, 2, "Other!$B$2:$B$4", CategoryFormula: "Other!$A$2:$A$4")]
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var context = new CommandContext(workbook);
        var change = new ChangeChartTypeCommand(sheet.Id, chart.Id, target);
        Assert.True(change.Apply(context).Success);
        other.SetCell(new CellAddress(other.Id, 2, 2), new NumberValue(999));
        var values = ChartSeriesValueResolver.Create(workbook, chart)!;
        Assert.All(values.Values, value =>
        {
            Assert.Equal(999, value.Values![0]);
            Assert.Equal(2, value.XValues![0]);
            if (target == ChartType.Bubble) Assert.Equal(999, value.SizeValues![0]);
        });
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedChart = loaded.GetSheet("Data")!.Charts.Single();
        Assert.Equal(target, loadedChart.Type);
        Assert.All(ChartSeriesValueResolver.Create(loaded, loadedChart)!.Values, value =>
        {
            Assert.Equal(999, value.Values![0]);
            Assert.Equal(2, value.XValues![0]);
            if (target == ChartType.Bubble) Assert.Equal(999, value.SizeValues![0]);
        });
        var back = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock);
        Assert.True(back.Apply(context).Success);
        Assert.Equal(3, chart.StockDataReferences.Count);
        Assert.All(ChartSeriesValueResolver.Create(workbook, chart)!.Values, value => Assert.Equal(999, value.Values![0]));
        back.Revert(context);
        change.Revert(context);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void WorksheetXyChartConvertsToStockWithoutUsingXOrSizeAsPrice(ChartType type)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        for (uint row = 1; row <= 4; row++)
        for (uint col = 1; col <= 7; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        var chart = new ChartModel
        {
            Type = type, DataRange = GridRange.Parse(type == ChartType.Bubble ? "A1:G4" : "A1:D4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = false
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var context = new CommandContext(workbook);
        var command = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock);
        Assert.True(command.Apply(context).Success);
        Assert.Equal(3, chart.StockDataReferences.Count);
        Assert.Equal("'Data'!$B$2:$B$4", chart.StockDataReferences[0].ValuesFormula);
        Assert.Equal("'Data'!$A$2:$A$4", chart.StockDataReferences[0].CategoryFormula);
        Assert.Equal(type == ChartType.Bubble ? "'Data'!$D$2:$D$4" : "'Data'!$C$2:$C$4",
            chart.StockDataReferences[1].ValuesFormula);
        command.Revert(context);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void CategoryChartConvertsToStockWithLiveDimensions(int count, bool rows)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        for (uint row = 1; row <= 6; row++)
        for (uint col = 1; col <= 6; col++)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        var end = (uint)count + 1;
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, rows ? end : 4, rows ? 4 : end)),
            FirstRowIsHeader = true, FirstColIsCategories = true, SeriesInRows = rows
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        var context = new CommandContext(workbook);
        var command = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock);
        Assert.True(command.Apply(context).Success);
        Assert.Equal(count, chart.StockDataReferences.Count);
        Assert.Equal(count switch
        {
            5 => StockChartSubtype.VolumeOpenHighLowClose,
            4 => StockChartSubtype.OpenHighLowClose,
            _ => StockChartSubtype.HighLowClose
        }, chart.StockSubtype);
        var values = ChartSeriesValueResolver.Create(workbook, chart)!;
        Assert.All(values.Values, item => Assert.Equal(3, item.Values!.Count));
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var reloaded = loaded.GetSheet("Data")!.Charts.Single();
        Assert.Equal(chart.StockDataReferences.Select(item => item.Dimension),
            reloaded.StockDataReferences.Select(item => item.Dimension));
        Assert.All(ChartSeriesValueResolver.Create(loaded, reloaded)!.Values, item => Assert.Equal(3, item.Values!.Count));
        command.Revert(context);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Theory]
    [InlineData(StockChartSubtype.HighLowClose, 3)]
    [InlineData(StockChartSubtype.OpenHighLowClose, 4)]
    [InlineData(StockChartSubtype.VolumeHighLowClose, 4)]
    [InlineData(StockChartSubtype.VolumeOpenHighLowClose, 5)]
    public void ExplicitStockSubtypeCanBeInsertedAndSwitched(StockChartSubtype subtype, int count)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, (uint)count + 1));
        var context = new CommandContext(workbook);
        var add = new AddChartCommand(sheet.Id, range, ChartType.Stock).WithStockSubtype(subtype);
        Assert.True(add.Apply(context).Success);
        var chart = sheet.Charts.Single();
        Assert.Equal(subtype, chart.StockSubtype);
        Assert.Equal(count, ChartStockReferencePlanner.GetReferences(workbook, chart).Count);
        if (count == 4)
        {
            var original = System.Text.Json.JsonSerializer.Serialize(chart);
            var alternate = subtype == StockChartSubtype.OpenHighLowClose
                ? StockChartSubtype.VolumeHighLowClose : StockChartSubtype.OpenHighLowClose;
            var change = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock, stockSubtype: alternate);
            Assert.True(change.Apply(context).Success);
            Assert.Equal(alternate, chart.StockSubtype);
            Assert.Equal(ChartStockReferencePlanner.Dimensions(alternate), chart.StockDataReferences.Select(x => x.Dimension));
            change.Revert(context);
            Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
        }
    }

    [Fact]
    public void StockDimensionIdentityIsDiscardedWhenCategoryMembershipChanges()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel
        {
            Type = ChartType.Stock, StockSubtype = StockChartSubtype.VolumeHighLowClose,
            DataRange = GridRange.Parse("A1:E4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true
        };
        sheet.Charts.Add(chart);
        var context = new CommandContext(workbook);
        var toLine = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Line);
        Assert.True(toLine.Apply(context).Success);
        var originalDimensions = chart.StockDataReferences.ToArray();
        var remove = new RemoveChartSeriesCommand(sheet.Id, chart.Id, 0);
        Assert.True(remove.Apply(context).Success);
        Assert.Empty(chart.StockDataReferences);
        var toStock = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock);
        Assert.True(toStock.Apply(context).Success);
        Assert.Equal(StockChartSubtype.HighLowClose, chart.StockSubtype);
        Assert.Equal(3, chart.StockDataReferences.Count);
        toStock.Revert(context);
        remove.Revert(context);
        Assert.Equal(originalDimensions, chart.StockDataReferences);
        toLine.Revert(context);
        Assert.Equal(ChartType.Stock, chart.Type);
    }

    [Fact]
    public void StockConversionRejectsInsufficientSeriesWithoutMutation()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:C4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true
        };
        sheet.Charts.Add(chart);
        var original = System.Text.Json.JsonSerializer.Serialize(chart);
        Assert.False(new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Stock)
            .Apply(new CommandContext(workbook)).Success);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(chart));
    }

    [Fact]
    public void StockReferencesFollowSheetRenameAndRowInsertionWithUndo()
    {
        var workbook = new Workbook("Test");
        var host = workbook.AddSheet("Host");
        var data = workbook.AddSheet("Data");
        var chart = new ChartModel
        {
            Type = ChartType.Stock, DataRange = GridRange.Parse("A1:D4", host.Id),
            StockDataReferences =
            [
                new(StockChartDimension.High, 0, "'Data'!$B$2:$B$4", "'Data'!$B$1", "'Data'!$A$2:$A$4"),
                new(StockChartDimension.Low, 1, "'Data'!$C$2:$C$4"),
                new(StockChartDimension.Close, 2, "'Data'!$D$2:$D$4")
            ]
        };
        host.Charts.Add(chart);
        var original = chart.StockDataReferences.ToArray();
        var context = new CommandContext(workbook);
        var rename = new RenameSheetCommand(data.Id, "Renamed Data");
        Assert.True(rename.Apply(context).Success);
        Assert.Contains("Renamed Data", chart.StockDataReferences[0].ValuesFormula);
        var insert = new InsertRowsCommand(data.Id, 3, 1);
        Assert.True(insert.Apply(context).Success);
        Assert.EndsWith("$B$5", chart.StockDataReferences[0].ValuesFormula);
        insert.Revert(context);
        rename.Revert(context);
        Assert.Equal(original, chart.StockDataReferences);
    }

    private sealed class CommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId sheetId) => workbook.GetSheet(sheetId)!;
    }

    private static void AssertValues(Workbook workbook, ChartModel chart, Sheet sheet)
    {
        var reader = ViewportService.CreateChartDataCellReader(workbook, chart, includeHiddenCells: true);
        bool Read(uint row, uint col, out ScalarValue? raw, out double value, out string text)
        {
            (raw, text) = reader(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(raw, text, out value);
        }
        var values = ChartSeriesValueResolver.Create(workbook, chart);
        var request = ChartLayoutRequestBuilder.TryBuild(chart, new PlotRect(0, 0, 400, 300),
            (ChartLayoutRequestBuilder.ChartCellValueAccessor)Read, new Measurer(), sheet,
            ChartSeriesNameResolver.Create(workbook, chart), values)!;
        Assert.Equal(2, request.Series.Count);
        Assert.Equal(new double?[] { 42, 84 }, request.Series.Single(s => s.SeriesIndex == 1).Values);
        Assert.Equal(new[] { "Category 2", "Category 3", "Category 4" }, request.Categories);
    }

    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) => TextSize.Empty;
    }
}
