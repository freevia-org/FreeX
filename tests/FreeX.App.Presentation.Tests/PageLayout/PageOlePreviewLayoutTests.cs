using FluentAssertions;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PageOlePreviewLayoutTests
{
    [Fact]
    public void PreviewIncludesAnchoredObjectsBeyondUsedCellsAndClipsToPrintArea()
    {
        var workbook = new Workbook("Objects");
        var sheet = workbook.AddSheet("Sheet");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A"));
        sheet.OleObjects.Add(new OleObjectModel
        {
            ProgId = "Word.Document.12",
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(2, 0, 3, 0),
                new DrawingAnchorPoint(4, 0, 6, 0)),
            PreviewImageBytes = [137, 80, 78, 71, 13, 10, 26, 10]
        });
        var extent = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, sheet.GetUsedRange())!.Value;
        // The end anchor is at the start of row 7 and column E, so those cells
        // have no object area. The last occupied cells are row 6 and column D.
        extent.End.Row.Should().Be(6);
        extent.End.Col.Should().Be(4);
        sheet.PrintArea = GridRange.Parse("A1:F8", sheet.Id);
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, new FakeTextMeasurer(), out var context).Should().BeTrue();
        var layout = context.BuildPage(0)!;
        var picture = layout.Pictures.Should().ContainSingle().Which;
        picture.OlePreview!.Kind.Should().Be(OleObjectPreviewKind.Raster);
        picture.Bounds.Width.Should().BeGreaterThan(0);
        picture.Bounds.Height.Should().BeGreaterThan(0);
        PrintPreviewInstructionBuilder.Build(layout).Instructions.Should().Contain(i => i.PictureBlock == picture);
    }

    [Fact]
    public void PreviewOmitsHiddenAndNonPrintingObjects()
    {
        var workbook = new Workbook("Objects");
        var sheet = workbook.AddSheet("Sheet");
        sheet.PrintArea = GridRange.Parse("A1:F8", sheet.Id);
        var anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0),
            new DrawingAnchorPoint(2, 0, 2, 0));
        sheet.OleObjects.Add(new OleObjectModel { Anchor = anchor });
        sheet.OleObjects.Add(new OleObjectModel { Anchor = anchor, IsVisible = false });
        sheet.OleObjects.Add(new OleObjectModel { Anchor = anchor, PrintObject = false });

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, new FakeTextMeasurer(), out var context).Should().BeTrue();
        context.BuildPage(0)!.Pictures.Should().ContainSingle();
    }

    [Fact]
    public void MissingPreviewProducesLabelAndInvalidAnchorsAreSkipped()
    {
        var workbook = new Workbook("Objects");
        var sheet = workbook.AddSheet("Sheet");
        sheet.PrintArea = GridRange.Parse("A1:F8", sheet.Id);
        sheet.OleObjects.Add(new OleObjectModel
        {
            ProgId = "Excel.Sheet.12",
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(2, 0, 2, 0))
        });
        sheet.OleObjects.Add(new OleObjectModel { Anchor = new DrawingAnchorRange(
            new DrawingAnchorPoint(uint.MaxValue, 0, 0, 0), new DrawingAnchorPoint(uint.MaxValue, 1, 1, 0)) });
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, new FakeTextMeasurer(), out var context).Should().BeTrue();
        var picture = context.BuildPage(0)!.Pictures.Should().ContainSingle().Which;
        picture.OlePreview!.Kind.Should().Be(OleObjectPreviewKind.Placeholder);
        picture.OlePreview.Label.Should().Be("Microsoft Excel Worksheet");
    }
}
