using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintChartTextOverlayPlannerTests
{
    private static readonly SheetId SheetId = SheetId.New();

    [Fact]
    public void Build_LegendAndTitleCarryTextFormatting()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = Range(30, 30, 33, 31),
            Title = "Sales",
            ChartTitleBold = false,
            ShowLegend = true,
            LegendBold = true,
            LegendEntries = [new ChartLegendEntryModel(0, null, false, true, 17, new CellColor(210, 20, 40))],
        };
        var overlays = Build(chart);
        overlays.Single(item => item.Role == PrintChartTextOverlayRole.ChartTitle).Bold.Should().BeFalse();
        var legend = overlays.Single(item => item.Role == PrintChartTextOverlayRole.LegendEntry);
        legend.FontSize.Should().Be(17);
        legend.Bold.Should().BeFalse();
        legend.Italic.Should().BeTrue();
        legend.Color.Should().Be(new PresentationRgb(210, 20, 40));
    }

    [Fact]
    public void Build_ManualTitleLayoutsUseChartRelativeBounds()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            Title = "Sales",
            XAxisTitle = "Period",
            YAxisTitle = "Revenue",
            TitleLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = 0.1, Y = 0.2 },
            XAxisTitleLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = 0.2, Y = 0.3 },
            YAxisTitleLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = 0.3, Y = 0.4 },
        };
        var overlays = Build(chart);
        var title = overlays.Single(item => item.Role == PrintChartTextOverlayRole.ChartTitle);
        title.X.Should().BeApproximately(24 + 380 * 0.1, 1e-8);
        title.Y.Should().BeApproximately(24 + 210 * 0.2, 1e-8);
        var x = overlays.Single(item => item.Role == PrintChartTextOverlayRole.CategoryAxisTitle);
        x.X.Should().BeApproximately(24 + 380 * 0.2, 1e-8);
        x.Y.Should().BeApproximately(24 + 210 * 0.3, 1e-8);
        var y = overlays.Single(item => item.Role == PrintChartTextOverlayRole.ValueAxisTitle);
        y.X.Should().BeApproximately(24 + 380 * 0.3, 1e-8);
        y.Y.Should().BeGreaterThan(24 + 210 * 0.4, "the vertical text anchor is below its rotated bounding box");
    }

    [Fact]
    public void Build_ManualVerticalTitleSizeFitsAndCentersRotatedText()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column, YAxisTitle = "Regional revenue", YAxisTitleFontSize = 24,
            YAxisTitleLayout = new ChartManualLayoutModel
            {
                XMode = "edge", YMode = "edge", X = .2, Y = .3, Width = .1, Height = .3
            }
        };
        var overlays = PrintChartTextOverlayPlanner.Build(chart, WorkbookTheme.Office,
            new LayoutRect(24, 24, 380, 210), null, new Dictionary<(uint Row, uint Col), DisplayCell>(),
            (text, font) => new PrintChartOverlayTextMetrics(text.Length * font / 2, text.Length * font / 2), null);
        var title = overlays.Single(item => item.Role == PrintChartTextOverlayRole.ValueAxisTitle);
        title.FontSize.Should().BeLessThan(24);
        title.RotationDegrees.Should().Be(-90);
        (title.X + title.FontSize / 2).Should().BeApproximately(24 + 380 * .2 + 380 * .1 / 2, 1e-8);
        (title.Y - title.Text.Length * title.FontSize / 4).Should().BeApproximately(24 + 210 * .3 + 210 * .3 / 2, 1e-8);
    }

    [Fact]
    public void Build_ManualTitleSizeFitsAndCentersPrintedTextInAuthoredBox()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column, Title = "Regional revenue", ChartTitleFontSize = 24,
            ChartTitleBold = false,
            TitleLayout = new ChartManualLayoutModel
            {
                XMode = "edge", YMode = "edge", X = .2, Y = .3,
                Width = .3, Height = .2
            }
        };
        var overlays = PrintChartTextOverlayPlanner.Build(chart, WorkbookTheme.Office,
            new LayoutRect(24, 24, 380, 210), null, new Dictionary<(uint Row, uint Col), DisplayCell>(),
            (text, font) => new PrintChartOverlayTextMetrics(text.Length * font / 2, text.Length * font / 2), null);
        var title = overlays.Single(item => item.Role == PrintChartTextOverlayRole.ChartTitle);
        title.FontSize.Should().BeLessThan(24);
        title.Bold.Should().BeFalse();
        var textWidth = title.Text.Length * title.FontSize / 2;
        (title.X + textWidth / 2).Should().BeApproximately(24 + 380 * .2 + 380 * .3 / 2, 1e-8);
        title.Y.Should().BeApproximately(24 + 210 * .3 + (210 * .2 - title.FontSize) / 2, 1e-8);
    }

    [Fact]
    public void Build_ManualTitleWithOneCoordinatePreservesAutomaticOtherCoordinate()
    {
        var chart = new ChartModel { Type = ChartType.Column, Title = "Sales" };
        var automatic = Build(chart).Single(item => item.Role == PrintChartTextOverlayRole.ChartTitle);
        chart.TitleLayout = new ChartManualLayoutModel { YMode = "edge", Y = .5 };
        var moved = Build(chart).Single(item => item.Role == PrintChartTextOverlayRole.ChartTitle);
        moved.X.Should().BeApproximately(automatic.X, 1e-8);
        moved.Y.Should().BeApproximately(24 + 210 * .5, 1e-8);
    }

    [Fact]
    public void Build_AxisTitlesUseTheirOwnFontSizesAndColors()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            XAxisTitle = "Period",
            YAxisTitle = "Revenue",
            AxisTitleFontSize = 12,
            XAxisTitleFontSize = 18,
            YAxisTitleFontSize = 9,
            XAxisTitleTextColor = new CellColor(210, 20, 40),
            YAxisTitleTextColor = new CellColor(20, 80, 210),
            XAxisTitleRotation = 2700000,
            YAxisTitleRotation = 0,
        };
        var overlays = Build(chart);
        var x = overlays.Single(item => item.Role == PrintChartTextOverlayRole.CategoryAxisTitle);
        var y = overlays.Single(item => item.Role == PrintChartTextOverlayRole.ValueAxisTitle);
        x.FontSize.Should().Be(18);
        y.FontSize.Should().Be(9);
        x.Color.Should().Be(new PresentationRgb(210, 20, 40));
        y.Color.Should().Be(new PresentationRgb(20, 80, 210));
        x.RotationDegrees.Should().Be(45);
        y.RotationDegrees.Should().Be(0);
    }

    [Fact]
    public void Build_PlansTitleAxisLegendTicksAndDataLabelsFromChartDataCells()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = Range(30, 30, 33, 31),
            Title = "Printable chart label title",
            XAxisTitle = "Printable chart label axis",
            YAxisTitle = "Printable value axis",
            Left = 24,
            Top = 24,
            Width = 380,
            Height = 210,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
            YAxisMinimum = 0,
            YAxisMaximum = 20,
            YAxisMajorUnit = 10,
            YAxisNumberFormat = ChartDataLabelNumberFormat.Currency,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = true
        };

        var overlays = Build(chart);
        var texts = overlays.Select(overlay => overlay.Text).ToList();

        texts.Should().Contain("Printable chart label title");
        texts.Should().Contain("Printable chart label axis");
        texts.Should().Contain("Printable value axis");
        texts.Should().Contain("PDF Rev");
        texts.Should().Contain("PDF tick Jan");
        texts.Should().Contain("$10.00");
        texts.Should().Contain("PDF tick Jan, 8");
        overlays.Single(overlay => overlay.Text == "Printable chart label title")
            .Role.Should().Be(PrintChartTextOverlayRole.ChartTitle);
        overlays.Single(overlay => overlay.Text == "Printable chart label axis")
            .Role.Should().Be(PrintChartTextOverlayRole.CategoryAxisTitle);
        overlays.Single(overlay => overlay.Text == "PDF Rev")
            .Role.Should().Be(PrintChartTextOverlayRole.LegendEntry);
        overlays.Single(overlay => overlay.Text == "PDF tick Jan")
            .Role.Should().Be(PrintChartTextOverlayRole.CategoryTickLabel);
        overlays.Single(overlay => overlay.Text == "$10.00")
            .Role.Should().Be(PrintChartTextOverlayRole.ValueTickLabel);
        overlays.Single(overlay => overlay.Text == "PDF tick Jan, 8")
            .Role.Should().Be(PrintChartTextOverlayRole.DataLabel);
        overlays.Single(overlay => overlay.Text == "Printable value axis")
            .RotationDegrees.Should().Be(-90);
        overlays.Single(overlay => overlay.Text == "Printable value axis")
            .Role.Should().Be(PrintChartTextOverlayRole.ValueAxisTitle);
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.ThreeDPie)]
    [InlineData(ChartType.Doughnut)]
    public void Build_PlansPieFamilyLegendAndPercentageDataLabels(ChartType chartType)
    {
        var chart = new ChartModel
        {
            Type = chartType,
            DataRange = Range(30, 30, 33, 31),
            Title = "Printable pie label title",
            Width = 380,
            Height = 210,
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = true,
            ShowDataLabelPercentage = true
        };

        var overlays = Build(chart);
        var texts = overlays.Select(overlay => overlay.Text).ToList();

        texts.Should().Contain("PDF pie Jan");
        texts.Should().Contain("PDF pie Feb");
        texts.Should().Contain("PDF pie Jan, 8, 24%");
        overlays.Where(overlay => overlay.Text is "PDF pie Jan" or "PDF pie Feb")
            .Should().OnlyContain(overlay => overlay.Role == PrintChartTextOverlayRole.LegendEntry);
        overlays.Single(overlay => overlay.Text == "PDF pie Jan, 8, 24%")
            .Role.Should().Be(PrintChartTextOverlayRole.DataLabel);
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.ThreeDPie)]
    [InlineData(ChartType.Doughnut)]
    public void Build_PieLabelsUseAvailableChartSpaceAndCenterTheCompleteText(ChartType chartType)
    {
        var chart = new ChartModel
        {
            Type = chartType,
            DataRange = Range(30, 30, 33, 31),
            ShowLegend = true,
            LegendPosition = ChartLegendPosition.Right,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = true,
            ShowDataLabelPercentage = true
        };

        IReadOnlyList<PrintChartTextOverlayPlan> Plan(double characterWidth) =>
            PrintChartTextOverlayPlanner.Build(
                chart, WorkbookTheme.Office, new LayoutRect(24, 24, 800, 480),
                ChartDataCellsFor(chartType), new Dictionary<(uint Row, uint Col), DisplayCell>(),
                (text, _) => new(text.Length * characterWidth, text.Length * characterWidth), dataSheet: null);

        const string label = "PDF pie Jan, 8, 24%";
        var narrow = Plan(1).Single(overlay => overlay.Text == label);
        var wide = Plan(12).Single(overlay => overlay.Text == label);
        wide.Role.Should().Be(PrintChartTextOverlayRole.DataLabel);
        (wide.X + label.Length * 12 / 2.0).Should().BeApproximately(narrow.X + label.Length / 2.0, 0.001);

        chart.ShowDataLabelValue = false;
        Plan(12).Should().Contain(overlay => overlay.Text == "PDF pie Jan, 24%" && overlay.Role == PrintChartTextOverlayRole.DataLabel);
    }

    [Fact]
    public void Build_PieLabelAnchorsFollowClockwiseSlicesAndPointOverrides()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = Range(30, 30, 33, 31),
            FirstSliceAngle = 90,
            DataLabelPosition = ChartDataLabelPosition.Center,
            ShowLegend = false,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = false
        };

        PrintChartTextOverlayPlan Label() => PrintChartTextOverlayPlanner.Build(
            chart, WorkbookTheme.Office, new LayoutRect(24, 24, 800, 480),
            ChartDataCellsFor(ChartType.Pie), new Dictionary<(uint Row, uint Col), DisplayCell>(),
            (text, _) => new(text.Length * 2, text.Length * 2), dataSheet: null)
            .Single(overlay => overlay.Text == "PDF pie Jan" && overlay.Role == PrintChartTextOverlayRole.DataLabel);

        static double CenterX(PrintChartTextOverlayPlan label) => label.X + label.Text.Length;
        static double CenterY(PrintChartTextOverlayPlan label) => label.Y + label.FontSize / 2;

        var center = Label();
        var angle = (90 + (8d / 33 * 180)) * Math.PI / 180;
        const double radius = 184.8;
        CenterX(center).Should().BeApproximately(460 + Math.Sin(angle) * radius * 0.5, 0.001);
        CenterY(center).Should().BeApproximately(237.6 - Math.Cos(angle) * radius * 0.5, 0.001);

        chart.PointDataLabelFormats = [new ChartPointDataLabelFormat(0, 0, Position: ChartDataLabelPosition.InsideEnd)];
        chart.ExplodedSliceIndex = 0;
        chart.ExplodedSliceDistance = 0.1;
        var exploded = Label();
        CenterX(exploded).Should().BeApproximately(460 + Math.Sin(angle) * radius * 0.9, 0.001);
        CenterY(exploded).Should().BeApproximately(237.6 - Math.Cos(angle) * radius * 0.9, 0.001);
    }

    [Theory]
    [InlineData(90, true)]
    [InlineData(270, false)]
    public void Build_OutsidePieLabelsKeepTheirLeaderEdgeWhenTextWidthChanges(double firstAngle, bool right)
    {
        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = Range(30, 30, 33, 31),
            FirstSliceAngle = firstAngle,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
            ShowLegend = false,
            ShowDataLabels = true,
            ShowDataLabelCategoryName = true,
            ShowDataLabelValue = false
        };

        double Edge(double characterWidth)
        {
            var label = PrintChartTextOverlayPlanner.Build(
                chart, WorkbookTheme.Office, new LayoutRect(24, 24, 800, 480),
                ChartDataCellsFor(ChartType.Pie), new Dictionary<(uint Row, uint Col), DisplayCell>(),
                (text, _) => new(text.Length * characterWidth, text.Length * characterWidth), dataSheet: null)
                .Single(overlay => overlay.Text == "PDF pie Jan" && overlay.Role == PrintChartTextOverlayRole.DataLabel);
            return right ? label.X : label.X + label.Text.Length * characterWidth;
        }

        var angle = (firstAngle + (8d / 33 * 180)) * Math.PI / 180;
        var expectedEdge = 460 + Math.Sin(angle) * (184.8 + 6) + (right ? 12 : -12);
        Edge(2).Should().BeApproximately(expectedEdge, 0.001);
        Edge(4).Should().BeApproximately(expectedEdge, 0.001);
    }

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Column)]
    public void Build_DataLabelsRespectSeriesAndPointOverrides(ChartType type)
    {
        var chart = new ChartModel
        {
            Type = type,
            DataRange = Range(30, 30, 33, 31),
            ShowDataLabels = false,
            SeriesDataLabelFormats = [new ChartSeriesDataLabelFormat(0, ShowValue: true)],
            PointDataLabelFormats =
            [
                new ChartPointDataLabelFormat(0, 0, TextColor: new CellColor(210, 20, 40), FontSize: 17),
                new ChartPointDataLabelFormat(0, 1, IsDeleted: true),
                new ChartPointDataLabelFormat(0, 2, ShowValue: false, ShowCategoryName: true)
            ]
        };
        var labels = Build(chart).Where(item => item.Role == PrintChartTextOverlayRole.DataLabel).ToArray();
        labels.Should().HaveCount(2);
        labels[0].Text.Should().Be("8");
        labels[0].FontSize.Should().Be(17);
        labels[0].Color.Should().Be(new PresentationRgb(210, 20, 40));
        labels[1].Text.Should().Be(type == ChartType.Pie ? "PDF pie Mar" : "PDF tick Mar");
    }

    [Fact]
    public void BoundOverlayText_UsesRendererMeasurementAndEllipsis()
    {
        PrintChartTextOverlayPlanner.BoundOverlayText(
                "abcdefghi",
                maxWidth: 8,
                fontSize: 12,
                MeasureByCharacterCount)
            .Should()
            .Be("abcdefg" + PrintChartTextOverlayPlanner.Ellipsis);
    }

    [Fact]
    public void SourceGuard_KeepsOverlayDecisionLogicInPresentationPlanner()
    {
        var presentationRoot = RepositoryFileLocator.FindDirectory("src", "FreeX.App.Presentation");
        var repoRoot = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");

        var plannerSource = File.ReadAllText(Path.Combine(
            presentationRoot,
            "PageLayout",
            "PrintChartTextOverlayPlanner.cs"));
        var hostOverlaySource = File.ReadAllText(Path.Combine(
            repoRoot,
            "src",
            "FreeX.App.Host",
            "PrintRenderer.ChartTextOverlays.cs"));

        plannerSource.Should().Contain("PrintChartTextOverlayPlan");
        plannerSource.Should().Contain("PrintChartTextMeasure");
        plannerSource.Should().Contain("ChartDataLabelTextPlanner.FormatDataLabel");
        plannerSource.Should().NotContain("System.Windows");
        plannerSource.Should().NotContain("FormattedText");
        plannerSource.Should().NotContain("PdfTextOverlay");

        hostOverlaySource.Should().Contain("PrintChartTextOverlayPlanner.Build");
        hostOverlaySource.Should().Contain("MeasurePrintedChartOverlayText");
        hostOverlaySource.Should().Contain("CreatePrintedChartTextOverlay");
        hostOverlaySource.Should().NotContain("BuildPrintedChartSeries");
        hostOverlaySource.Should().NotContain("EstimatePrintedChartPlotRect");
        hostOverlaySource.Should().NotContain("ChartDataLabelTextPlanner.FormatDataLabel");
    }

    private static IReadOnlyList<PrintChartTextOverlayPlan> Build(ChartModel chart) =>
        PrintChartTextOverlayPlanner.Build(
            chart,
            WorkbookTheme.Office,
            new LayoutRect(24, 24, 380, 210),
            ChartDataCellsFor(chart.Type),
            new Dictionary<(uint Row, uint Col), DisplayCell>(),
            MeasureByCharacterCount,
            dataSheet: null);

    private static IReadOnlyList<ChartDataCell> ChartDataCellsFor(ChartType chartType)
    {
        var isPie = chartType is ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut;
        return
        [
            Cell(30, 30, "Month"),
            Cell(30, 31, isPie ? "PDF Share" : "PDF Rev"),
            Cell(31, 30, isPie ? "PDF pie Jan" : "PDF tick Jan"),
            Cell(31, 31, "8", new NumberValue(8)),
            Cell(32, 30, isPie ? "PDF pie Feb" : "PDF tick Feb"),
            Cell(32, 31, "14", new NumberValue(14)),
            Cell(33, 30, isPie ? "PDF pie Mar" : "PDF tick Mar"),
            Cell(33, 31, "11", new NumberValue(11))
        ];
    }

    private static ChartDataCell Cell(uint row, uint col, string text, ScalarValue? value = null) =>
        new(SheetId, row, col, text, value);

    private static GridRange Range(uint startRow, uint startCol, uint endRow, uint endCol) =>
        new(
            new CellAddress(SheetId, startRow, startCol),
            new CellAddress(SheetId, endRow, endCol));

    private static PrintChartOverlayTextMetrics MeasureByCharacterCount(string text, double fontSize) =>
        new(text.Length, text.Length);
}
