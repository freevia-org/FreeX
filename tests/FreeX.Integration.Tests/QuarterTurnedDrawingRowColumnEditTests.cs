using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// A row or column edit moves and sizes a shape or picture turned 45 to 135 degrees by its turned
/// box, which is what Excel anchors it by. Checked in Excel over COM on a 150 x 45 pt rectangle at 90
/// degrees (box D8:E18, the rectangle itself over C11:F13): inserting rows 9-10 widened it to 179 pt,
/// a 30 pt row 9 to 165.5, hiding row 9 narrowed it to 135.5, deleting rows 11-13 to 106.5, a wider
/// column F left it alone while a wider column D or a column inserted at E made it taller, and deleting
/// rows 8-18 or columns D:E deleted it. FreeX went by the rectangle's own cells.
/// Here the box starts 11.33 px into column D (64 px) and ends 7.33 px into E, rows 8 + 4 px to
/// 18 + 6 px (20 px rows), as in that file.
/// </summary>
public sealed class QuarterTurnedDrawingRowColumnEditTests
{
    private const double BoxLeft = 3 * 64 + 11.33, BoxTop = 7 * 20 + 4, BoxWidth = 60, BoxHeight = 202;

    public static TheoryData<string, double, double, double, double> Edits => new()
    {
        // edit, then the box: left, top, width, height
        { "none", BoxLeft, BoxTop, BoxWidth, BoxHeight },
        { "insert rows 9-10", BoxLeft, BoxTop, BoxWidth, BoxHeight + 40 },
        { "row 9 is 40 px", BoxLeft, BoxTop, BoxWidth, BoxHeight + 20 },
        { "hide row 9", BoxLeft, BoxTop, BoxWidth, BoxHeight - 20 },
        { "delete rows 11-13", BoxLeft, BoxTop, BoxWidth, BoxHeight - 60 },
        { "column F is 20", BoxLeft, BoxTop, BoxWidth, BoxHeight },
        { "column D is 20", BoxLeft, BoxTop, BoxWidth + 81, BoxHeight },
        { "insert column E", BoxLeft, BoxTop, BoxWidth + 64, BoxHeight },
    };

    [Theory]
    [MemberData(nameof(Edits))]
    public void ARowOrColumnEdit_MovesAndSizesTheTurnedBox_AsExcelDoes(string edit, double left, double top, double width, double height)
    {
        foreach (var picture in new[] { false, true })
        {
            var (workbook, sheet, bus) = WorkbookWithTurnedObject(picture);
            var before = Describe(sheet);

            bus.Execute(workbook.Id, Command(sheet.Id, edit)).Success.Should().BeTrue();

            var (boxLeft, boxTop, boxWidth, boxHeight) = Box(sheet);
            boxLeft.Should().BeApproximately(left, 0.05, edit);
            boxTop.Should().BeApproximately(top, 0.05, edit);
            boxWidth.Should().BeApproximately(width, 0.05, edit);
            boxHeight.Should().BeApproximately(height, 0.05, edit);

            bus.Undo(workbook.Id).Success.Should().BeTrue();
            Describe(sheet).Should().Be(before, edit);
        }
    }

    [Theory]
    [InlineData("delete rows 8-18")]
    [InlineData("delete columns D-E")]
    public void DeletingAllTheBoxesRowsOrColumns_DeletesIt_AndUndoBringsItBack(string edit)
    {
        var (workbook, sheet, bus) = WorkbookWithTurnedObject(picture: false);
        var before = Describe(sheet);

        bus.Execute(workbook.Id, Command(sheet.Id, edit)).Success.Should().BeTrue();
        sheet.DrawingShapes.Should().BeEmpty();

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        Describe(sheet).Should().Be(before);
    }

    [Fact]
    public void AnUnturnedShape_GrowsWithAColumnInsertedInsideIt_AndWithAllOfTheColumnItStartsIn()
    {
        var workbook = new Workbook("plain");
        var sheet = workbook.AddSheet("S");
        sheet.DefaultColumnWidth = 8.43;
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 4), AnchorOffsetX = 50, Width = 30, Height = 40,
            DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell,
        };
        sheet.DrawingShapes.Add(shape);
        var bus = new CommandBus(_ => new TestCommandContext(workbook));

        bus.Execute(workbook.Id, new InsertColumnsCommand(sheet.Id, 5)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(94, 0.01);

        bus.Execute(workbook.Id, new SetColumnWidthCommand(sheet.Id, 4, 4, 20)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(94 + 81, 0.01);
        bus.Execute(workbook.Id, new SetColumnWidthCommand(sheet.Id, 6, 6, 20)).Success.Should().BeTrue();
        shape.Width.Should().BeApproximately(94 + 81, 0.01);
    }

    private static IWorkbookCommand Command(SheetId id, string edit) => edit switch
    {
        "none" => new SetRowHeightCommand(id, 200, 200, 30),
        "insert rows 9-10" => new InsertRowsCommand(id, 9, 2),
        "row 9 is 40 px" => new SetRowHeightCommand(id, 9, 9, 40),
        "hide row 9" => new SetRowsHiddenCommand(id, 9, 9, true),
        "delete rows 11-13" => new DeleteRowsCommand(id, 11, 3),
        "column F is 20" => new SetColumnWidthCommand(id, 6, 6, 20),
        "column D is 20" => new SetColumnWidthCommand(id, 4, 4, 20),
        "insert column E" => new InsertColumnsCommand(id, 5),
        "delete rows 8-18" => new DeleteRowsCommand(id, 8, 11),
        "delete columns D-E" => new DeleteColumnsCommand(id, 4, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(edit)),
    };

    private static (Workbook, Sheet, CommandBus) WorkbookWithTurnedObject(bool picture)
    {
        var workbook = new Workbook("turned");
        var sheet = workbook.AddSheet("S");
        sheet.DefaultColumnWidth = 8.43;
        sheet.DefaultRowHeight = 20;
        // The object itself: the box turned back about its centre.
        var left = BoxLeft + (BoxWidth - BoxHeight) / 2;
        var top = BoxTop + (BoxHeight - BoxWidth) / 2;
        var column = (uint)(left / 64) + 1;
        var row = (uint)(top / 20) + 1;
        var anchor = new CellAddress(sheet.Id, row, column);
        if (picture)
        {
            sheet.Pictures.Add(new PictureModel
            {
                Anchor = anchor, AnchorOffsetX = left - (column - 1) * 64, AnchorOffsetY = top - (row - 1) * 20,
                Width = BoxHeight, Height = BoxWidth, RotationDegrees = 90, DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell,
                ImageBytes = [1], ContentType = "image/png",
            });
        }
        else
        {
            sheet.DrawingShapes.Add(new DrawingShapeModel
            {
                Anchor = anchor, AnchorOffsetX = left - (column - 1) * 64,
                AnchorOffsetY = top - (row - 1) * 20, Width = BoxHeight, Height = BoxWidth, RotationDegrees = 90,
                DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell,
            });
        }

        return (workbook, sheet, new CommandBus(_ => new TestCommandContext(workbook)));
    }

    // The object's turned box, in sheet pixels.
    private static (double Left, double Top, double Width, double Height) Box(Sheet sheet)
    {
        var (anchor, offsetX, offsetY, width, height) = sheet.DrawingShapes.Count > 0
            ? (sheet.DrawingShapes[0].Anchor, sheet.DrawingShapes[0].AnchorOffsetX, sheet.DrawingShapes[0].AnchorOffsetY, sheet.DrawingShapes[0].Width, sheet.DrawingShapes[0].Height)
            : (sheet.Pictures[0].Anchor, sheet.Pictures[0].AnchorOffsetX, sheet.Pictures[0].AnchorOffsetY, sheet.Pictures[0].Width, sheet.Pictures[0].Height);
        double left = offsetX, top = offsetY;
        for (uint column = 1; column < anchor.Col; column++)
            left += sheet.IsColEffectivelyHidden(column) ? 0 : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth));
        for (uint row = 1; row < anchor.Row; row++)
            top += sheet.IsRowEffectivelyHidden(row) ? 0 : sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);
        return (left + (width - height) / 2, top + (height - width) / 2, height, width);
    }

    private static string Describe(Sheet sheet) =>
        string.Join(";", sheet.DrawingShapes.Select(s => $"{s.Anchor} {s.AnchorOffsetX:0.###},{s.AnchorOffsetY:0.###} {s.Width:0.###}x{s.Height:0.###}")
            .Concat(sheet.Pictures.Select(p => $"{p.Anchor} {p.AnchorOffsetX:0.###},{p.AnchorOffsetY:0.###} {p.Width:0.###}x{p.Height:0.###}")));
}
