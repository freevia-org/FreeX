using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SecondaryAxisTypographyRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public void Pdf_UsesSecondaryAxisTitleAndLabelFormatting()
    {
        var workbook = new Workbook("Secondary axis");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row / 10.0));
        }
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, FirstRowIsHeader = true, FirstColIsCategories = true,
            DataRange = GridRange.Parse("A1:C4", sheet.Id), ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1], UseComboLineForSecondarySeries = true,
            YAxisTitle = "Sales", YAxisTitleFontSize = 12, YAxisTitleTextColor = new CellColor(255, 0, 0),
            SecondaryAxisTitle = "Growth", SecondaryAxisTitleFontSize = 24,
            SecondaryAxisTitleTextColor = new CellColor(0, 0, 255), SecondaryAxisTitleRotation = 1800000,
            SecondaryAxisLabelFontSize = 17, SecondaryAxisLabelTextColor = new CellColor(0, 128, 0),
            Left = 24, Top = 24, Width = 360, Height = 220
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Single().Ops;
        var title = ops.OfType<PdfRotationGroup>()
            .Single(group => group.Ops.OfType<PdfText>().Any(text => text.Text == "Growth"));
        title.RotationDegrees.Should().Be(30);
        title.Ops.OfType<PdfText>().Single().Color.Should().Be(new PdfColor(0, 0, 255));
        ops.OfType<PdfText>().Should().Contain(text => text.Color == new PdfColor(0, 128, 0));
    }

    [Fact]
    public async Task Render_UsesIndependentSecondaryTitleAndTickTypography()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column,
                YAxisTitleFontSize = 12,
                YAxisTitleTextColor = new CellColor(255, 0, 0),
                YAxisLabelFontSize = 10,
                YAxisLabelTextColor = new CellColor(255, 0, 0),
                SecondaryAxisTitleFontSize = 24,
                SecondaryAxisTitleTextColor = new CellColor(0, 0, 255),
                SecondaryAxisTitleRotation = 1800000,
                SecondaryAxisLabelFontSize = 17,
                SecondaryAxisLabelTextColor = new CellColor(0, 128, 0)
            };
            var plot = new PlotRect(50, 20, 200, 150);
            var layout = new ChartLayout
            {
                Type = ChartType.Column, PlotArea = new LayoutRect(50, 20, 200, 150), Series = [],
                ValueAxis = new AxisLayout
                {
                    Side = AxisSide.Left, LinePosition = 50, Title = "Sales",
                    Ticks = [new AxisTick(1, 80, "Primary tick")],
                    Scale = AxisScale.CreateValueAxis(0, 10, plot, AxisSide.Left)
                },
                SecondaryValueAxis = new AxisLayout
                {
                    Side = AxisSide.Right, LinePosition = 250, Title = "Growth",
                    Ticks = [new AxisTick(1, 80, "Secondary tick")],
                    Scale = AxisScale.CreateValueAxis(0, 10, plot, AxisSide.Right)
                }
            };
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 400, 220);
            var labels = canvas.Children.OfType<TextBlock>().ToArray();
            var title = labels.Single(t => t.Text == "Growth");
            title.FontSize.Should().Be(24);
            ((ISolidColorBrush)title.Foreground!).Color.Should().Be(Color.FromRgb(0, 0, 255));
            ((RotateTransform)title.RenderTransform!).Angle.Should().Be(30);
            var tick = labels.Single(t => t.Text == "Secondary tick");
            tick.FontSize.Should().Be(17);
            ((ISolidColorBrush)tick.Foreground!).Color.Should().Be(Color.FromRgb(0, 128, 0));
            labels.Single(t => t.Text == "Primary tick").FontSize.Should().Be(10);
        }, CancellationToken.None);
    }
}
