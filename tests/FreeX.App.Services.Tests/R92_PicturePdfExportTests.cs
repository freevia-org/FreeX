using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// R92-consumer-wiring-sweep-1: <see cref="WorkbookPdfContentBuilder"/> never emitted a
/// <see cref="PdfImage"/> op for a sheet picture at all -- an Insert &gt; Pictures image (or a raster
/// non-linked Paste Special &gt; Picture) silently never appeared in PDF export on either platform
/// (FreeX's own portable PDF writer and the Avalonia/Skia PDF writer both consume this same builder).
/// These tests exercise the real product entry point, <see cref="WorkbookPdfContentBuilder.BuildWithPageSetup"/>.
/// </summary>
public sealed class R92_PicturePdfExportTests
{
    [Fact]
    public void BuildWithPageSetup_EmitsPictureImageOpFromSharedPrintLayout()
    {
        var workbook = new Workbook { Name = "PictureEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var imageBytes = new byte[] { 137, 80, 78, 71, 1, 2, 3, 4 };
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 2, 2),
            Width = 120,
            Height = 80,
            ImageBytes = imageBytes,
            ContentType = "image/png",
            CropLeft = 0.1,
            CropRight = 0.2
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        var image = ops.OfType<PdfImage>().Should().ContainSingle().Subject;
        image.ContentType.Should().Be("image/png");
        image.ImageBytes.Should().BeSameAs(imageBytes);
        image.SourceCrop.Left.Should().Be(0.1);
        image.SourceCrop.Right.Should().Be(0.2);
        image.Width.Should().BeGreaterThan(0);
        image.Height.Should().BeGreaterThan(0);
    }

    [Fact]
    public void BuildWithPageSetup_SkipsHiddenAndCellRangeSnapshotPictures()
    {
        var workbook = new Workbook { Name = "PictureEvidenceNoRegression.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 2, 2),
            ImageBytes = [1, 2, 3],
            ContentType = "image/png",
            IsVisible = false
        });
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3)
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        ops.OfType<PdfImage>().Should().BeEmpty();
    }

    [Fact]
    public void BuildWithPageSetup_EmitsCellRangeSnapshotCellsAsVectorContent()
    {
        var workbook = new Workbook { Name = "PictureSnapshotEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3),
            Width = 120,
            Height = 60,
            SourceRowCount = 1,
            SourceColumnCount = 2,
            Cells =
            {
                new PictureCellSnapshot(0, 0, "Copied", new CellStyle { FillColor = new CellColor(240, 40, 40) }),
                new PictureCellSnapshot(0, 1, "Values", new CellStyle { FillColor = new CellColor(40, 180, 60) }),
            },
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan)
            .Pages.Should().ContainSingle().Subject.Ops;

        ops.OfType<PdfImage>().Should().BeEmpty("cell-range snapshots are vector cell grids, not encoded images");
        ops.OfType<PdfFillRect>().Select(rect => rect.Color)
            .Should().Contain([new PdfColor(240, 40, 40), new PdfColor(40, 180, 60)]);
        ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops).OfType<PdfText>()
            .Select(text => text.Text).Should().Contain(["Copied", "Values"]);
    }

    [Fact]
    public void BuildWithPageSetup_RendersCellRangeSnapshotHatchPatternsAsClippedLines()
    {
        var workbook = new Workbook { Name = "PictureSnapshotPatternEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3),
            Width = 120,
            Height = 60,
            SourceRowCount = 1,
            SourceColumnCount = 1,
            Cells =
            {
                new PictureCellSnapshot(0, 0, "", new CellStyle
                {
                    FillColor = new CellColor(240, 240, 240),
                    FillPatternStyle = CellFillPatternStyle.DarkDown,
                    FillPatternColor = new CellColor(180, 20, 40),
                }),
            },
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan)
            .Pages.Should().ContainSingle().Subject.Ops;
        var patternGroup = ops.OfType<PdfClipGroup>()
            .Single(group => group.Ops.OfType<PdfLine>().Any(line => line.Color == new PdfColor(180, 20, 40)));

        patternGroup.Width.Should().BeGreaterThan(0);
        patternGroup.Height.Should().BeGreaterThan(0);
        patternGroup.Ops.OfType<PdfLine>().Should().NotBeEmpty();
    }

    [Fact]
    public void BuildWithPageSetup_CompositesCellRangeSnapshotGrayPatternsOverItsFill()
    {
        var workbook = new Workbook { Name = "PictureSnapshotGrayPatternEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3),
            Width = 120,
            Height = 60,
            SourceRowCount = 1,
            SourceColumnCount = 1,
            Cells =
            {
                new PictureCellSnapshot(0, 0, "", new CellStyle
                {
                    FillColor = new CellColor(200, 200, 200),
                    FillPatternStyle = CellFillPatternStyle.Gray125,
                    FillPatternColor = new CellColor(0, 0, 0),
                }),
            },
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var fills = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan)
            .Pages.Should().ContainSingle().Subject.Ops.OfType<PdfFillRect>().Select(rect => rect.Color);

        fills.Should().Contain(new PdfColor(164, 164, 164),
            "the 18% Gray125 foreground should blend over the copied cell's light gray background");
    }

    [Fact]
    public void BuildWithPageSetup_RightAlignsGeneralCellRangeSnapshotTextOnRtlSheets()
    {
        var workbook = new Workbook { Name = "PictureSnapshotRtlEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsRightToLeft = true;
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3),
            Width = 120,
            Height = 60,
            SourceRowCount = 1,
            SourceColumnCount = 1,
            Cells =
            {
                new PictureCellSnapshot(0, 0, "RTL", new CellStyle
                {
                    HorizontalAlignment = HorizontalAlignment.General,
                }),
            },
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var textGroup = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan)
            .Pages.Should().ContainSingle().Subject.Ops.OfType<PdfClipGroup>()
            .Single(group => group.Ops.OfType<PdfText>().Any(text => text.Text == "RTL"));
        var text = textGroup.Ops.OfType<PdfText>().Single();

        text.X.Should().BeGreaterThan(textGroup.X + (textGroup.Width / 2),
            "General text on an RTL sheet should follow RTL alignment inside the copied cell");
    }

    [Fact]
    public void BuildWithPageSetup_ClipsAndTransformsPicturesAcrossPageBoundaries()
    {
        var workbook = new Workbook { Name = "PictureTransform.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:D12", sheet.Id);
        sheet.RowPageBreaks.Add(5);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 4, 1),
            AnchorOffsetX = 7,
            AnchorOffsetY = 3,
            Width = 70,
            Height = 100,
            RotationDegrees = 25,
            FlipHorizontal = true,
            ImageBytes = [1, 2, 3],
            ContentType = "image/png"
        });

        var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook)).Pages;
        pages.Should().HaveCount(2);
        foreach (var page in pages)
        {
            var clip = page.Ops.OfType<PdfClipGroup>()
                .Single(group => group.Ops.OfType<PdfRotationGroup>().Any());
            var rotation = clip.Ops.OfType<PdfRotationGroup>().Single();
            rotation.RotationDegrees.Should().Be(25);
            rotation.FlipH.Should().BeTrue();
            rotation.Ops.OfType<PdfImage>().Should().ContainSingle();
        }
    }

    private static PortablePdfExportPlan CreatePageSetupPdfPlan(Workbook workbook)
    {
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: 0));

        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        return PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
    }
    [Fact]
    public void BuildWithPageSetup_PictureSnapshotDrawsConditionalBarAndIconAndHidesValues()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 3, 3),
            Width = 160, Height = 40, SourceRowCount = 1, SourceColumnCount = 2,
            Cells =
            {
                new PictureCellSnapshot(0, 0, "bar value") {
                    ConditionalDataBar = new(0, 0.75, new RgbColor(20, 100, 200), true, false, false) },
                new PictureCellSnapshot(0, 1, "icon value") {
                    ConditionalIcon = new("3TrafficLights1", 2, 3, false) }
            }
        });
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook)).Pages.Single().Ops;
        ops.OfType<PdfFillRectLinearGradient>().Should().NotBeEmpty();
        ops.OfType<PdfFillEllipse>().Should().NotBeEmpty();
        ops.OfType<PdfClipGroup>().SelectMany(group => group.Ops).OfType<PdfText>()
            .Should().NotContain(text => text.Text == "bar value" || text.Text == "icon value");
    }

}
