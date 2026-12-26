using Avalonia.Headless;
using Avalonia.Input;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RepeatDrawingInsertionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData("shape")]
    [InlineData("text")]
    [InlineData("control")]
    public Task RepeatInsertsAtTheNewSelectionOnGroupedSheets(string kind) => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            window.Session.SelectAllVisibleSheets();
            void Select(uint row, uint col) => window.Session.SelectCell(new CellAddress(first.Id, row, col));
            Select(2, 2);
            switch (kind)
            {
                case "shape":
                    window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);
                    break;
                case "text":
                    window.InsertTextBoxAtActiveCellForTest();
                    window.RaiseTextBoxInlineEditorKeyDownForTest(new KeyEventArgs { Key = Key.Escape });
                    break;
                default:
                    window.InsertFormControlAtActiveCell(FormControlKind.CheckBox);
                    break;
            }

            Select(5, 6);
            window.Session.CanRepeatLastAction.Should().BeTrue();
            window.Session.RepeatLastAction().Success.Should().BeTrue();
            void Check(Sheet sheet, bool repeated)
            {
                var anchors = kind switch
                {
                    "shape" => sheet.DrawingShapes.Select(item => item.Anchor).ToArray(),
                    "text" => sheet.TextBoxes.Select(item => item.Anchor).ToArray(),
                    _ => sheet.FormControls.Select(item => item.Anchor!.Value.Start).ToArray()
                };
                anchors.Should().Contain(new CellAddress(sheet.Id, 2, 2));
                anchors.Should().HaveCount(repeated ? 2 : 1);
                if (repeated)
                    anchors.Should().Contain(new CellAddress(sheet.Id, 5, 6));
            }
            Check(first, true);
            Check(second, true);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
            Check(first, false);
            Check(second, false);
            window.Session.RedoLastEdit().Success.Should().BeTrue();
            Check(first, true);
            Check(second, true);
            return true;
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);
}
