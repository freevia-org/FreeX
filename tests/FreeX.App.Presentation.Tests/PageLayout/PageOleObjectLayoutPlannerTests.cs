using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PageOleObjectLayoutPlannerTests
{
    [Fact]
    public void Build_IncludesOnlyVisiblePrintableObjectsIntersectingBody()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0),
            new DrawingAnchorPoint(1, 0, 1, 0));
        var visible = new OleObjectModel { Anchor = anchor };
        var hidden = new OleObjectModel { Anchor = anchor, IsVisible = false };
        var noPrint = new OleObjectModel { Anchor = anchor, PrintObject = false };
        var distant = new OleObjectModel
        {
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(8, 0, 8, 0),
                new DrawingAnchorPoint(9, 0, 9, 0))
        };
        uint[] rows = [1, 2];
        uint[] columns = [1, 2];
        var blocks = PageOleObjectLayoutPlanner.Build([visible, hidden, noPrint, distant], sheet,
            rows, columns, 10, 20, new PrintGridMeasurement(0, 0, 64, 20));
        blocks.Should().ContainSingle();
        blocks[0].Id.Should().Be(visible.Id);
        blocks[0].BodyClip.Should().Be(new LayoutRect(10, 20, 128, 40));
    }

    [Fact]
    public void DefaultExtent_ExcludesHiddenAndNonPrintingOleAndIncludesPartialEndCells()
    {
        var sheet = new Workbook("Test").AddSheet("Sheet1");
        sheet.OleObjects.Add(new OleObjectModel
        {
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(2, 0, 3, 0),
                new DrawingAnchorPoint(4, 1, 5, 1))
        });
        var distant = new DrawingAnchorRange(new DrawingAnchorPoint(20, 0, 20, 0),
            new DrawingAnchorPoint(22, 0, 22, 0));
        sheet.OleObjects.Add(new OleObjectModel { Anchor = distant, IsVisible = false });
        sheet.OleObjects.Add(new OleObjectModel { Anchor = distant, PrintObject = false });
        var extent = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, null)!.Value;
        extent.Start.Row.Should().Be(4);
        extent.Start.Col.Should().Be(3);
        extent.End.Row.Should().Be(6);
        extent.End.Col.Should().Be(5);
    }

    [Fact]
    public void DefaultExtent_ExpandsForPrintableOleOnly()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.OleObjects.Add(new OleObjectModel
        {
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(3, 0, 4, 0),
                new DrawingAnchorPoint(5, 0, 6, 0))
        });
        var extent = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, null);
        extent.Should().NotBeNull();
        extent!.Value.Start.Row.Should().Be(5);
        extent.Value.Start.Col.Should().Be(4);
        extent.Value.End.Row.Should().Be(6);
        extent.Value.End.Col.Should().Be(5);
    }
}
