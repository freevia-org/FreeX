using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GroupedDrawingInsertionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task InsertDrawingUsesSelectedSheetsAndOneUndo(bool textBox, bool grouped) => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            if (grouped)
                window.Session.SelectAllVisibleSheets();
            window.Session.SelectRange(new GridRange(new(first.Id, 2, 2), new(first.Id, 4, 4)));
            if (textBox)
            {
                window.InsertTextBoxAtActiveCellForTest();
                window.IsTextBoxInlineEditorActiveForTest.Should().BeTrue();
                window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs { Key = Key.Escape });
            }
            else
                window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);

            void CheckSheet(Sheet sheet, bool expected)
            {
                var anchor = textBox ? sheet.TextBoxes.Select(box => box.Anchor).ToArray()
                    : sheet.DrawingShapes.Select(shape => shape.Anchor).ToArray();
                anchor.Should().HaveCount(expected ? 1 : 0);
                if (expected)
                    anchor[0].Should().Be(new CellAddress(sheet.Id, 2, 2));
            }
            CheckSheet(first, true);
            CheckSheet(second, grouped);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
            CheckSheet(first, false);
            CheckSheet(second, false);
            window.Session.RedoLastEdit().Success.Should().BeTrue();
            CheckSheet(first, true);
            CheckSheet(second, grouped);
            return true;
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);
}
