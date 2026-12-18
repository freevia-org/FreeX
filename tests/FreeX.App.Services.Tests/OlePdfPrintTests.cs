using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class OlePdfPrintTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");

    [Fact]
    public void BuildWithPageSetup_EmitsVisiblePrintableOleInDrawingOrder()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:F12", sheet.Id);
        var anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0),
            new DrawingAnchorPoint(2, 0, 3, 0));
        var image = new OleObjectModel { Anchor = anchor, PreviewImageBytes = Png };
        var placeholder = new OleObjectModel { Anchor = anchor, FileName = "Visible.bin" };
        sheet.OleObjects.AddRange([image, placeholder,
            new OleObjectModel { Anchor = anchor, IsVisible = false, FileName = "Hidden.bin" },
            new OleObjectModel { Anchor = anchor, PrintObject = false, FileName = "NoPrint.bin" }]);
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, placeholder.Id));
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, image.Id));

        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        plan.IsReady.Should().BeTrue();
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook));
        var groups = document.Pages.Should().ContainSingle().Subject.Ops.OfType<PdfClipGroup>().ToArray();
        var oleGroups = groups.Where(g => g.Ops.OfType<PdfClipGroup>().Any()).ToArray();
        oleGroups.Should().HaveCount(2);
        var first = oleGroups[0].Ops.OfType<PdfClipGroup>().Single().Ops;
        var second = oleGroups[1].Ops.OfType<PdfClipGroup>().Single().Ops;
        first.OfType<PdfText>().Should().ContainSingle(t => t.Text == "Visible.bin");
        second.OfType<PdfImage>().Should().ContainSingle(i => i.ContentType == "image/png" && i.ImageBytes.SequenceEqual(Png));
        using var output = new MemoryStream();
        PortablePdfWriter.Write(document, output);
        output.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void BuildWithPageSetup_OleOutsideExplicitPrintAreaIsNotEmitted()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:B3", sheet.Id);
        sheet.OleObjects.Add(new OleObjectModel
        {
            FileName = "Outside.bin",
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(5, 0, 5, 0), new DrawingAnchorPoint(6, 0, 6, 0))
        });
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook));
        document.Pages.SelectMany(p => p.Ops).OfType<PdfClipGroup>()
            .Should().NotContain(g => g.Ops.OfType<PdfClipGroup>().Any());
    }
    [Fact]
    public void BuildWithPageSetup_BitmapPreviewIsConvertedToPortablePng()
    {
        var bitmap = Convert.FromHexString(
            "424D3A0000000000000036000000280000000100000001000000010018000000000004000000000000000000000000000000000000001E140A00");
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:F12", sheet.Id);
        sheet.OleObjects.Add(new OleObjectModel
        {
            PreviewImageBytes = bitmap,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(2, 0, 3, 0))
        });
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook));
        var outer = document.Pages.Single().Ops.OfType<PdfClipGroup>().Single(g => g.Ops.OfType<PdfClipGroup>().Any());
        var image = outer.Ops.OfType<PdfClipGroup>().Single().Ops.OfType<PdfImage>().Single();
        image.ContentType.Should().Be("image/png");
        image.ImageBytes.Take(8).Should().Equal(137, 80, 78, 71, 13, 10, 26, 10);
        using var output = new MemoryStream();
        PortablePdfWriter.Write(document, output);
        output.Length.Should().BeGreaterThan(0);
    }
    [Fact]
    public void BuildWithPageSetup_EmfPreviewEmitsVectorPaths()
    {
        static byte[] Ints(params int[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();
        var header = new byte[88];
        Ints(1, 88, 0, 0, 99, 49, 0, 0, 2499, 1249, 0x464D4520).CopyTo(header, 0);
        Ints(1000, 1000, 250, 250).CopyTo(header, 72);
        using var emf = new MemoryStream();
        emf.Write(header);
        void Record(int type, byte[] payload)
        {
            emf.Write(Ints(type, payload.Length + 8));
            emf.Write(payload);
        }
        Record(39, [.. Ints(1, 0), 10, 20, 30, 0, .. Ints(0)]);
        Record(37, Ints(1));
        Record(43, Ints(10, 5, 60, 25));
        Record(14, new byte[12]);
        var bytes = emf.ToArray();
        BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 48);

        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:F12", sheet.Id);
        sheet.OleObjects.Add(new OleObjectModel
        {
            PreviewImageBytes = bytes,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(2, 0, 3, 0))
        });
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook));
        var outer = document.Pages.Single().Ops.OfType<PdfClipGroup>().Single(g => g.Ops.OfType<PdfClipGroup>().Any());
        var path = outer.Ops.OfType<PdfClipGroup>().Single().Ops.OfType<PdfPath>().Single();
        path.FillColor.Should().Be(new PdfColor(10, 20, 30));
        path.Contours.Should().ContainSingle();
        using var output = new MemoryStream();
        PortablePdfWriter.Write(document, output);
        output.Length.Should().BeGreaterThan(0);
    }
}
