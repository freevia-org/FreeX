using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormatCellsBorderPresetInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Presets_ApplyToSelectionPerimeterAndInterior(bool clear, bool inside)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var session = window.Session;
                var sheet = session.ActiveSheet;
                CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
                var range = new GridRange(At(2, 2), At(3, 3));
                if (clear)
                {
                    session.SelectRange(new GridRange(At(1, 1), At(4, 4)));
                    session.SetSelectedRangeBorderPreset(CellBorderPreset.All).Success.Should().BeTrue();
                }
                session.SelectRange(range);
                var task = window.ShowFormatCellsDialogForTestAsync(3);
                try
                {
                    await Drain();
                    var dialog = window.OwnedWindows.Single(w =>
                        AutomationProperties.GetAutomationId(w) == "FormatCellsCompactDialog");
                    Click(dialog, clear ? "FormatCellsBorderPresetNoneButton" : "FormatCellsBorderPresetOutlineButton");
                    if (inside)
                        Click(dialog, "FormatCellsBorderPresetInsideButton");
                    Click(dialog, "FormatCellsOkButton");
                    await task;
                }
                finally
                {
                    foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                    await task;
                }

                CellStyle Style(uint row, uint col) => session.Workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
                var first = Style(2, 2);
                var last = Style(3, 3);
                if (clear)
                {
                    foreach (var style in new[] { first, last })
                        new[] { style.BorderTop, style.BorderRight, style.BorderBottom, style.BorderLeft }
                            .Should().OnlyContain(b => b.Style == BorderStyle.None);
                    Style(1, 2).BorderBottom.Style.Should().Be(BorderStyle.None);
                    Style(2, 1).BorderRight.Style.Should().Be(BorderStyle.None);
                }
                else
                {
                    first.BorderTop.Style.Should().NotBe(BorderStyle.None);
                    first.BorderLeft.Style.Should().NotBe(BorderStyle.None);
                    last.BorderBottom.Style.Should().NotBe(BorderStyle.None);
                    last.BorderRight.Style.Should().NotBe(BorderStyle.None);
                    (first.BorderRight.Style != BorderStyle.None).Should().Be(inside);
                    (first.BorderBottom.Style != BorderStyle.None).Should().Be(inside);
                }
                session.UndoLastEdit().Success.Should().BeTrue();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private static void Click(Window dialog, string id) =>
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetAutomationId(button) == id)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task Drain() =>
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
}
