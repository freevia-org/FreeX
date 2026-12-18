using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PageFormControlLayoutTests
{
    [Fact]
    public void Build_ProjectsOffsetsAndIncludesWholeCellFallbackInDefaultExtent()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var offset = new FormControlModel
        {
            Kind = FormControlKind.CheckBox, IsChecked = true, Caption = "Enabled",
            AnchorOffsets = new DrawingAnchorRange(new DrawingAnchorPoint(1, 9525, 1, 9525),
                new DrawingAnchorPoint(3, 0, 3, 0))
        };
        var whole = new FormControlModel
        {
            Kind = FormControlKind.Label, Caption = "Label", Anchor = GridRange.ParseCellOrRange("E5", sheet.Id)
        };
        var unknown = new FormControlModel { Kind = FormControlKind.Unknown, Anchor = GridRange.ParseCellOrRange("Z99", sheet.Id) };
        sheet.FormControls.AddRange([offset, whole, unknown]);
        var blocks = PageFormControlLayoutPlanner.Build(sheet.FormControls, sheet, workbook,
            [1, 2, 3, 4, 5], [1, 2, 3, 4, 5], 10, 20, new PrintGridMeasurement(0, 0, 64, 20));
        blocks.Should().HaveCount(2);
        blocks[0].Bounds.Left.Should().BeGreaterThan(10);
        blocks[0].BodyClip.Should().Be(new LayoutRect(10, 20, 320, 100));
        blocks[1].Bounds.Width.Should().BeGreaterThan(0);
        var extent = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, null)!.Value;
        extent.End.Row.Should().Be(5);
        extent.End.Col.Should().Be(5);
        var paint = PrintFormControlPlanner.BuildInstructions(blocks[0], false);
        paint.Should().Contain(i => i.Kind == PrintPreviewPaintKind.Text && i.Text == "Enabled");
        paint.Should().Contain(i => i.Kind == PrintPreviewPaintKind.Line);
        paint.Should().OnlyContain(i => i.Clip != null);
    }

    [Fact]
    public void Build_ResolvesLinkedListItemsAndClipsOutsidePage()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("First"));
        sheet.SetCell(CellAddress.Parse("A2", sheet.Id), new TextValue("Second"));
        var control = new FormControlModel
        {
            Kind = FormControlKind.ListBox, ListFillRange = "A1:A2", SelectedIndex = 2,
            Anchor = GridRange.Parse("C1:D3", sheet.Id)
        };
        var distant = new FormControlModel { Kind = FormControlKind.Button, Anchor = GridRange.ParseCellOrRange("Z99", sheet.Id) };
        var blocks = PageFormControlLayoutPlanner.Build([control, distant], sheet, workbook,
            [1, 2, 3], [1, 2, 3, 4], 0, 0, new PrintGridMeasurement(0, 0, 64, 20));
        var block = blocks.Should().ContainSingle().Subject;
        block.Items.Should().Equal("First", "Second");
        PrintFormControlPlanner.BuildInstructions(block, false).Should()
            .Contain(i => i.Kind == PrintPreviewPaintKind.Text && i.Text == "Second");
    }
    [Fact]
    public void Build_RepeatsControlsInPrintTitleRowsOnLaterPages()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var control = new FormControlModel
        {
            Kind = FormControlKind.Label, Caption = "Title",
            AnchorOffsets = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0),
                new DrawingAnchorPoint(1, 0, 1, 0))
        };
        var blocks = PageFormControlLayoutPlanner.Build([control], sheet, workbook,
            [1, 8, 9], [1, 2], 10, 20, new PrintGridMeasurement(0, 0, 64, 20),
            bodyRows: [8, 9], bodyColumns: [1, 2]);
        var block = blocks.Should().ContainSingle().Subject;
        block.Bounds.Top.Should().Be(20);
        block.BodyClip.Should().Be(new LayoutRect(10, 20, 128, 20));
    }

}
