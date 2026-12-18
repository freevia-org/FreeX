using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintedObjectExtentPlannerTests
{
    [Theory]
    [InlineData("text")]
    [InlineData("picture")]
    [InlineData("shape")]
    public void RotatedObjectsExtendTheDefaultPrintRangeOnBothSides(string kind)
    {
        var workbook = new Workbook("Rotated extent");
        var sheet = workbook.AddSheet("Data");
        var anchor = new CellAddress(sheet.Id, 6, 6);
        switch (kind)
        {
            case "text":
                sheet.TextBoxes.Add(new TextBoxModel { Anchor = anchor, Width = 10, Height = 300, RotationDegrees = 90 });
                break;
            case "picture":
                sheet.Pictures.Add(new PictureModel { Anchor = anchor, Width = 10, Height = 300, RotationDegrees = 90 });
                break;
            case "shape":
                sheet.DrawingShapes.Add(new DrawingShapeModel { Anchor = anchor, Width = 10, Height = 300, RotationDegrees = 90 });
                break;
        }

        var range = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, null)!.Value;
        range.Start.Col.Should().BeLessThan(6u);
        range.End.Col.Should().BeGreaterThan(6u);
        range.Start.Row.Should().Be(6);
    }

    [Fact]
    public void NegativeOffsetsIncludeEarlierVisibleCells()
    {
        var workbook = new Workbook("Negative offsets");
        var sheet = workbook.AddSheet("Data");
        sheet.HiddenRows.Add(4);
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 6, 6), AnchorOffsetX = -80, AnchorOffsetY = -30,
            Width = 20, Height = 10
        });
        var range = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, null)!.Value;
        range.Start.Col.Should().Be(4);
        range.Start.Row.Should().Be(3);
    }
}
