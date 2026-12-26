using FluentAssertions;
using FreeX.Core.Model;
using Free.Shared.Pdf;

namespace FreeX.App.Services.Tests;

/// <summary>
/// R114 finding: <see cref="WorkbookPdfContentBuilder"/> (the Avalonia/portable PDF export path,
/// reused by both <c>SkiaPdfDocumentExporter</c> and <c>AvaloniaPdfDocumentExporter</c>) reads every
/// sparkline's data range off the HOST sheet only, ignoring <see cref="SparklineModel.DataRange"/>'s
/// own <c>Start.Sheet</c> -- so a sparkline whose data lives on a different sheet than the one it is
/// displayed on (Excel's "Edit Data" cross-sheet data range, preserved by <c>XlsxSparklineMapper</c>)
/// silently read whatever sat at the same row/col coordinates on the host sheet instead. These tests
/// drive the real product entry point -- <c>WorkbookExportPrintPlanner</c> →
/// <c>PortablePdfExportPlanner</c> → <see cref="WorkbookPdfContentBuilder.BuildWithPageSetup"/> -- the
/// same call chain the portable PDF exporters use, mirroring R96_PdfDataBarIconSetSparklineTests'
/// harness, and assert ink is actually emitted, not merely that state is readable.
/// </summary>
public sealed class R114_PdfCrossSheetSparklineTests
{
    [Fact]
    public void ColumnDateAxisSpacesPdfBarsFromAnotherSheet()
    {
        var workbook = new Workbook { Name = "Book1.xlsx" };
        var host = workbook.AddSheet("Host");
        var dates = workbook.AddSheet("Dates");
        for (uint col = 1; col <= 3; col++)
            host.SetCell(new CellAddress(host.Id, 1, col), new NumberValue(col));
        double[] positions = [0, 1, 10];
        for (uint col = 1; col <= 3; col++)
            dates.SetCell(new CellAddress(dates.Id, 1, col), new NumberValue(positions[col - 1]));
        host.Sparklines.Add(new SparklineModel
        {
            DataRange = GridRange.Parse("A1:C1", host.Id),
            DateAxisRange = GridRange.Parse("A1:C1", dates.Id),
            Location = CellAddress.Parse("A2", host.Id),
            Kind = SparklineKind.Column,
            SeriesColor = new CellColor(12, 34, 56)
        });
        var doc = BuildDocument(workbook, "A1:C2");
        var bars = doc.Pages[0].Ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops)
            .OfType<PdfFillRect>().Where(bar => bar.Color == new PdfColor(12, 34, 56)).ToArray();
        Assert.Equal(3, bars.Length);
        Assert.Equal(9 * (bars[1].X - bars[0].X), bars[2].X - bars[1].X, 7);
    }

    [Fact]
    public void BuildWithPageSetup_CrossSheetLineSparkline_DrawsInkFromSourceSheetNotHostSheet()
    {
        var workbook = new Workbook { Name = "Book1.xlsx" };
        var hostSheet = workbook.AddSheet("Sheet1");
        var dataSheet = workbook.AddSheet("Sheet2");

        // Host sheet's own A1:C1 (the same row/col coordinates the sparkline's data range uses) hold
        // only TEXT -- non-numeric, so if the reader ever fell back to reading the host sheet by
        // row/col, the series would be entirely blank and no line segments would be drawn at all.
        hostSheet.SetCell(new CellAddress(hostSheet.Id, 1, 1), new TextValue("x"));
        hostSheet.SetCell(new CellAddress(hostSheet.Id, 1, 2), new TextValue("y"));
        hostSheet.SetCell(new CellAddress(hostSheet.Id, 1, 3), new TextValue("z"));

        // The sparkline's actual data source: real numbers on Sheet2.
        dataSheet.SetCell(new CellAddress(dataSheet.Id, 1, 1), new NumberValue(1));
        dataSheet.SetCell(new CellAddress(dataSheet.Id, 1, 2), new NumberValue(9));
        dataSheet.SetCell(new CellAddress(dataSheet.Id, 1, 3), new NumberValue(3));

        hostSheet.Sparklines.Add(new SparklineModel
        {
            DataRange = new GridRange(
                new CellAddress(dataSheet.Id, 1, 1),
                new CellAddress(dataSheet.Id, 1, 3)),
            Location = new CellAddress(hostSheet.Id, 2, 1),
            Kind = SparklineKind.Line,
        });

        var doc = BuildDocument(workbook, "A1:C2");

        doc.Pages[0].Ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops).OfType<PdfLine>().Should().NotBeEmpty(
            "the sparkline's data range lives on Sheet2, so its real numeric values -- not Sheet1's blank text cells at the same coordinates -- must be drawn in the exported PDF");
    }

    [Fact]
    public void BuildWithPageSetup_SameSheetSparkline_StillDrawsInkAsBefore()
    {
        // No-regression sibling: an ordinary same-sheet sparkline (data range's sheet == host sheet,
        // matching R96_PdfDataBarIconSetSparklineTests' existing coverage) must be unaffected by the
        // cross-sheet resolution fix.
        var workbook = new Workbook { Name = "Book1.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(9));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(3));

        sheet.Sparklines.Add(new SparklineModel
        {
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 1, 3)),
            Location = new CellAddress(sheet.Id, 2, 1),
            Kind = SparklineKind.Line,
        });

        var doc = BuildDocument(workbook, "A1:C2");

        doc.Pages[0].Ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops).OfType<PdfLine>().Should().NotBeEmpty(
            "an ordinary same-sheet sparkline must keep drawing its line ink after the cross-sheet fix");
    }

    [Fact]
    public void LineSparklinePdfUsesSharedExtremeMarkerTolerance()
    {
        var workbook = new Workbook { Name = "Book1.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        double[] values = [-2, -2 + 1e-11, 3, 3 - 1e-11];
        for (uint col = 1; col <= values.Length; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new NumberValue(values[col - 1]));

        sheet.Sparklines.Add(new SparklineModel
        {
            DataRange = GridRange.Parse("A1:D1", sheet.Id),
            Location = CellAddress.Parse("E1", sheet.Id),
            Kind = SparklineKind.Line,
            ShowHighPoint = true,
            ShowLowPoint = true,
            HighPointColor = new CellColor(1, 2, 3),
            LowPointColor = new CellColor(4, 5, 6)
        });

        var doc = BuildDocument(workbook, "A1:E2");
        var markers = doc.Pages[0].Ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops)
            .OfType<PdfFillEllipse>().ToArray();
        markers.Count(marker => marker.Color == new PdfColor(1, 2, 3)).Should().Be(2);
        markers.Count(marker => marker.Color == new PdfColor(4, 5, 6)).Should().Be(2);
    }

    [Theory]
    [InlineData(SparklineKind.Line, false)]
    [InlineData(SparklineKind.Line, true)]
    [InlineData(SparklineKind.Column, false)]
    [InlineData(SparklineKind.Column, true)]
    public void SparklinePdfHonorsBlackAndWhite(SparklineKind kind, bool blackAndWhite)
    {
        var workbook = new Workbook { Name = "Book1.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintBlackAndWhite = blackAndWhite;
        for (uint col = 1; col <= 3; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new NumberValue(col));

        var color = new CellColor(12, 34, 56);
        sheet.Sparklines.Add(new SparklineModel
        {
            Kind = kind, DataRange = GridRange.Parse("A1:C1", sheet.Id),
            Location = CellAddress.Parse("D1", sheet.Id), SeriesColor = color,
            ShowMarkers = true, MarkersColor = color
        });

        var doc = BuildDocument(workbook, "A1:D2");
        var ops = doc.Pages[0].Ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops);
        var expected = blackAndWhite ? PdfColor.Black : new PdfColor(12, 34, 56);
        var colors = kind == SparklineKind.Line
            ? ops.OfType<PdfFillEllipse>().Select(item => item.Color)
            : ops.OfType<PdfFillRect>().Select(item => item.Color);
        colors.Count(item => item == expected).Should().BeGreaterThanOrEqualTo(3);
        if (blackAndWhite)
            colors.Should().NotContain(new PdfColor(12, 34, 56));
    }

    private static PdfContentDocument BuildDocument(Workbook workbook, string selectedRange)
    {
        var intent = new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.SelectedRange,
            WorkbookExportPrintOutputKind.Pdf,
            SelectedRange: GridRange.Parse(selectedRange, workbook.GetSheetAt(0)!.Id));

        var exportPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, intent);
        exportPlan.IsReady.Should().BeTrue(exportPlan.StatusText);

        var pdfPlan = PortablePdfExportPlanner.CreatePlan(exportPlan);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);

        var doc = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan);
        doc.Pages.Should().NotBeEmpty();
        return doc;
    }
}
