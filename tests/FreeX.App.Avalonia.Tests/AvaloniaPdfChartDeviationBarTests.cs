using System.Collections.Generic;
using System.Linq;

using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.App.Services;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaPdfChartDeviationBarTests
{
    [Fact]
    public void PdfChart_UpDownBarsUseTheirConfiguredColors()
    {
        var workbook = new Workbook("Deviation bars");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Budget"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Actual"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:C3", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            Left = 160, Top = 80, Width = 300, Height = 150,
            UpBarFillColor = new CellColor(23, 181, 77),
            DownBarFillColor = new CellColor(204, 39, 101)
        };
        sheet.Charts.Add(chart);
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);

        PdfFillRect[] Bars() => Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan)
                .Pages.Single().Ops)
            .OfType<PdfFillRect>()
            .Where(rect => rect.Color == new PdfColor(23, 181, 77) || rect.Color == new PdfColor(204, 39, 101))
            .ToArray();

        Bars().Should().BeEmpty();
        chart.ShowUpDownBars = true;
        var bars = Bars();
        bars.Should().HaveCount(2);
        bars.Should().Contain(rect => rect.Color == new PdfColor(23, 181, 77) && rect.Width > 0 && rect.Height > 0);
        bars.Should().Contain(rect => rect.Color == new PdfColor(204, 39, 101) && rect.Width > 0 && rect.Height > 0);
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            yield return operation;
            var children = operation switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops,
                _ => null
            };
            if (children is not null)
                foreach (var child in Flatten(children))
                    yield return child;
        }
    }
}
