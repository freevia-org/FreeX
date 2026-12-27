using System.Reflection;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RepeatDrawingZOrderTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ZOrderAppliesToGroupedObjectsAndRepeatsOnTheCurrentObject(bool forward) => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            window.Session.SelectAllVisibleSheets();
            window.Session.SelectCell(new CellAddress(first.Id, 2, 2));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);
            window.Session.SelectCell(new CellAddress(first.Id, 5, 6));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Ellipse);
            window.Session.SelectCell(new CellAddress(first.Id, 8, 8));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);

            // Stack order, bottom to top, is (2,2), (5,6), (8,8) on both grouped sheets.
            var selectedField = typeof(MainWindow).GetField(
                "_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!;
            void Select(uint row, uint col)
            {
                window.Session.SelectCell(new CellAddress(first.Id, row, col));
                selectedField.SetValue(window, ShapeAt(first, row, col).Id);
            }

            Select(5, 6);
            typeof(MainWindow).GetMethod("ReorderSelectedDrawingObject", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [forward]);

            var afterFirst = forward ? new[] { "2,2", "8,8", "5,6" } : new[] { "5,6", "2,2", "8,8" };
            Order(first).Should().Equal(afterFirst);
            Order(second).Should().Equal(afterFirst);

            // Repeat on another object: (8,8) moves the same direction on both sheets.
            Select(8, 8);
            window.Session.CanRepeatLastAction.Should().BeTrue();
            window.Session.RepeatLastAction().Success.Should().BeTrue();
            var afterRepeat = forward ? new[] { "2,2", "5,6", "8,8" } : new[] { "5,6", "8,8", "2,2" };
            Order(first).Should().Equal(afterRepeat);
            Order(second).Should().Equal(afterRepeat);

            window.Session.UndoLastEdit().Success.Should().BeTrue();
            Order(first).Should().Equal(afterFirst);
            Order(second).Should().Equal(afterFirst);
            window.Session.RedoLastEdit().Success.Should().BeTrue();
            Order(first).Should().Equal(afterRepeat);
            Order(second).Should().Equal(afterRepeat);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    private static DrawingShapeModel ShapeAt(Sheet sheet, uint row, uint col) =>
        sheet.DrawingShapes.Single(shape => shape.Anchor.Row == row && shape.Anchor.Col == col);

    private static string[] Order(Sheet sheet) =>
        DrawingObjectZOrder.GetNormalizedOrder(sheet)
            .Where(entry => entry.Kind == SelectionPaneObjectKind.Shape)
            .Select(entry => sheet.DrawingShapes.Single(shape => shape.Id == entry.Id).Anchor)
            .Select(anchor => $"{anchor.Row},{anchor.Col}")
            .ToArray();
}
