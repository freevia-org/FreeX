using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

/// <summary>
/// R92-consumer-wiring-sweep-1: before this round, <see cref="PageContentRenderModelBuilder"/> (the
/// single shared model consumed by print, Print Preview, and PDF export on every platform) never
/// produced a picture render block at all -- sheet.Pictures was never read anywhere in the render
/// model, so an Insert &gt; Pictures image silently never printed. These tests exercise the real
/// entry point, <see cref="PageContentRenderModelBuilder.Build"/>, with a real Workbook/Sheet.
/// </summary>
public sealed class R92_PagePictureLayoutPlannerTests
{
    private static readonly SheetId TestSheetId = SheetId.New();

    [Fact]
    public void Build_UsesRefreshedLinkedImageForPrintAndTracksSameSizeChanges()
    {
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(TestSheetId, 1, 1),
            LinkedImageTarget = "photo.png",
            LinkedPreview = new LinkedPicturePreview([1, 2, 3], "image/png")
        };
        var firstStamp = FreeX.App.Presentation.DrawingUI.DrawingObjectRenderMetadataPlanner
            .CalculatePictureRenderStamp([picture]);
        var blocks = PagePictureLayoutPlanner.Build([picture], [1, 2], [1, 2], 0, 0,
            UniformMeasurement(colWidth: 60, rowHeight: 18));
        blocks.Should().ContainSingle().Subject.ImageBytes.Should().Equal(1, 2, 3);
        picture.LinkedPreview = new LinkedPicturePreview([3, 2, 1], "image/png");
        var secondStamp = FreeX.App.Presentation.DrawingUI.DrawingObjectRenderMetadataPlanner
            .CalculatePictureRenderStamp([picture]);
        secondStamp.Should().NotBe(firstStamp);
        picture.ImageBytes.Should().BeNull();
    }

    [Fact]
    public void Build_ResolvesVisibleImagePictureIntoPagePictureBlock()
    {
        var workbook = new Workbook { Name = "PictureEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        var imageBytes = new byte[] { 1, 2, 3, 4, 5 };
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 3, 4),
            Width = 120,
            Height = 80,
            ImageBytes = imageBytes,
            ContentType = "image/png",
            CropLeft = 0.1,
            CropTop = 0.2,
            CropRight = 0.05,
            CropBottom = 0
        };
        sheet.Pictures.Add(picture);

        var blocks = PagePictureLayoutPlanner.Build(
            sheet.Pictures,
            pageRows: [2, 3, 4],
            pageColumns: [3, 4, 5],
            gridLeft: 40,
            gridTop: 20,
            measurement: UniformMeasurement(colWidth: 60, rowHeight: 18));

        var block = blocks.Should().ContainSingle().Subject;
        block.Id.Should().Be(picture.Id);
        block.Bounds.Should().Be(new LayoutRect(100, 38, 120, 80));
        block.ImageBytes.Should().BeSameAs(imageBytes);
        block.ContentType.Should().Be("image/png");
        block.Crop.Left.Should().Be(0.1);
        block.Crop.Top.Should().Be(0.2);
        block.Crop.Right.Should().Be(0.05);
        block.Crop.Bottom.Should().Be(0);
    }

    [Fact]
    public void Build_SkipsHiddenOffPagePicturesAndResolvesCellRangeSnapshots()
    {
        var workbook = new Workbook { Name = "PictureEvidence2.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        var visible = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ImageBytes = [9, 9, 9],
            ContentType = "image/png"
        };
        var hidden = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ImageBytes = [9, 9, 9],
            ContentType = "image/png",
            IsVisible = false
        };
        var offPage = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 9, 9),
            ImageBytes = [9, 9, 9],
            ContentType = "image/png"
        };
        var nonPrinting = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ImageBytes = [9, 9, 9],
            ContentType = "image/png",
            PrintObject = false
        };
        var cellRangeSnapshot = new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Width = 120,
            Height = 60,
            SourceRowCount = 2,
            SourceColumnCount = 2,
        };
        cellRangeSnapshot.Cells.Add(new PictureCellSnapshot(0, 0, "snapshot"));
        // An Image-kind picture with no decoded bytes yet (e.g. still loading) must not crash the
        // planner or produce a block with null/empty bytes a renderer would choke on.
        var noBytes = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ContentType = "image/png"
        };
        sheet.Pictures.AddRange([hidden, visible, nonPrinting, offPage, cellRangeSnapshot, noBytes]);

        var blocks = PagePictureLayoutPlanner.Build(
            sheet.Pictures,
            pageRows: [1, 2],
            pageColumns: [1, 2],
            gridLeft: 0,
            gridTop: 0,
            measurement: UniformMeasurement(colWidth: 50, rowHeight: 20),
            isRightToLeft: true);

        blocks.Should().HaveCount(2);
        blocks.Should().Contain(block => block.Id == visible.Id && block.CellRangeSnapshot == null);
        var snapshotBlock = blocks.Should().ContainSingle(block => block.Id == cellRangeSnapshot.Id).Subject;
        snapshotBlock.Bounds.Should().Be(new LayoutRect(0, 0, 120, 60));
        snapshotBlock.CellRangeSnapshot.Should().NotBeNull();
        snapshotBlock.CellRangeSnapshot!.RowCount.Should().Be(2);
        snapshotBlock.CellRangeSnapshot.ColumnCount.Should().Be(2);
        snapshotBlock.CellRangeSnapshot.Cells.Should().ContainSingle(cell => cell.Text == "snapshot");
        snapshotBlock.IsRightToLeft.Should().BeTrue();
        nonPrinting.IsVisible.Should().BeTrue();
    }

    [Fact]
    public void Build_FromRealWorkbook_PageContentLayoutIncludesPictureBlock()
    {
        var workbook = new Workbook { Name = "PictureEvidence3.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            RotationDegrees = 45,
            FlipHorizontal = true,
            Width = 96,
            Height = 64,
            ImageBytes = [1, 2, 3],
            ContentType = "image/png"
        });

        var printRange = sheet.PrintArea ?? sheet.GetUsedRange()
            ?? new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        var pagePlan = PagePaginationPlanner.Paginate(
            printRange,
            sheet.ScaleToFit,
            sheet.PrintTitleRows,
            sheet.PrintTitleColumns,
            sheet.PaperSize,
            sheet.PageOrientation,
            sheet.PageMargins,
            sheet.RowPageBreaks,
            sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(
            workbook, sheet, pagePlan, 0, new FakeTextMeasurer(), new DateTime(2026, 1, 1));

        layout.Should().NotBeNull();
        var picture = layout!.Pictures.Should().ContainSingle().Subject;
        var instruction = PrintPreviewInstructionBuilder.Build(layout).Instructions
            .Should().ContainSingle(item => item.PictureBlock != null).Subject;
        instruction.PictureBlock.Should().BeSameAs(picture);
        instruction.PictureBlock!.RotationDegrees.Should().Be(45);
        instruction.PictureBlock.FlipHorizontal.Should().BeTrue();
        instruction.PictureBlock.BodyClip.Should().NotBeNull();
    }

    [Fact]
    public void Build_PreservesTransformsAndIncludesPicturesAcrossPageBoundaries()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var picture = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 1),
            AnchorOffsetX = 7,
            AnchorOffsetY = 9,
            Width = 70,
            Height = 65,
            RotationDegrees = 30,
            FlipHorizontal = true,
            FlipVertical = true,
            Kind = PictureKind.Image,
            ImageBytes = [1],
            ContentType = "image/png"
        };
        var measurement = UniformMeasurement(50, 20);
        var first = PagePictureLayoutPlanner.Build([picture], [1, 2], [1, 2], 10, 15, measurement,
            sheet: sheet, uniformGrid: true).Should().ContainSingle().Subject;
        first.Bounds.Should().Be(new LayoutRect(17, 44, 70, 65));
        first.RotationDegrees.Should().Be(30);
        first.FlipHorizontal.Should().BeTrue();
        first.FlipVertical.Should().BeTrue();
        first.BodyClip.Should().Be(new LayoutRect(10, 15, 100, 40));

        var second = PagePictureLayoutPlanner.Build([picture], [1, 3, 4], [1, 2], 10, 15, measurement,
            sheet: sheet, bodyRows: [3, 4], bodyColumns: [1, 2], uniformGrid: true)
            .Should().ContainSingle().Subject;
        second.Bounds.Should().Be(new LayoutRect(17, 24, 70, 65));
        second.BodyClip.Should().Be(new LayoutRect(10, 35, 100, 40));

        PagePictureLayoutPlanner.Build([picture], [8, 9], [1, 2], 10, 15, measurement,
            sheet: sheet, uniformGrid: true).Should().BeEmpty();
    }

    [Fact]
    public void Build_RepeatsPicturesAnchoredInPrintTitles()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var picture = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1), AnchorOffsetX = 3, AnchorOffsetY = 4,
            Width = 25, Height = 12, Kind = PictureKind.Image, ImageBytes = [1], ContentType = "image/png"
        };
        var block = PagePictureLayoutPlanner.Build([picture], [1, 8, 9], [1, 5, 6], 10, 15,
            UniformMeasurement(50, 20), sheet: sheet, bodyRows: [8, 9], bodyColumns: [5, 6], uniformGrid: true)
            .Should().ContainSingle().Subject;
        block.Bounds.Should().Be(new LayoutRect(13, 19, 25, 12));
    }

    [Fact]
    public void Build_RejectsNonFinitePictureGeometry()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var picture = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Kind = PictureKind.Image,
            ImageBytes = [1],
            ContentType = "image/png",
            RotationDegrees = double.NaN
        };
        PagePictureLayoutPlanner.Build([picture], [1], [1], 0, 0, UniformMeasurement(50, 20),
            sheet: sheet).Should().BeEmpty();
    }

    private static PrintGridMeasurement UniformMeasurement(double colWidth, double rowHeight) =>
        new(HeaderWidth: 0, HeaderHeight: 0, ColumnWidth: colWidth, RowHeight: rowHeight);
}
