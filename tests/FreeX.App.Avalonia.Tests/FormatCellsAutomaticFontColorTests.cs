using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormatCellsAutomaticFontColorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AutomaticClearsThemeEvenWhenBaseRgbIsBlack(bool fromPicker) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            var workbook = window.Session.Workbook;
            var sheet = window.Session.ActiveSheet;
            var address = new CellAddress(sheet.Id, 1, 1);
            var theme = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1);
            sheet.SetCell(address, new TextValue("value"));
            sheet.GetCell(address)!.StyleId = workbook.RegisterStyle(new CellStyle
            {
                FontColor = CellColor.Black, FontThemeColor = theme, Bold = true
            });
            window.Session.SelectCell(address);
            window.Show();
            var task = window.ShowFormatCellsDialogForTestAsync(2);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = window.OwnedWindows.Single(w =>
                AutomationProperties.GetAutomationId(w) == "FormatCellsCompactDialog");
            Button Find(string id) => dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                AutomationProperties.GetAutomationId(button) == id);
            if (fromPicker)
            {
                var picker = (FormatCellsColorPicker)Find("FormatCellsFontColorBox");
                var root = (StackPanel)((Flyout)picker.Flyout!).Content!;
                var automatic = root.Children.OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == "FormatCellsColorPickerAutomaticItem");
                automatic.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
                Find("FormatCellsAutomaticFontColorButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Find("FormatCellsOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await task;
            var style = workbook.GetStyle(sheet.GetCell(address)!.StyleId);
            Assert.Null(style.FontThemeColor);
            Assert.Equal(CellColor.Black, style.FontColor);
            Assert.True(style.Bold);
            Assert.True(window.Session.UndoLastEdit().Success);
            Assert.Equal(theme, workbook.GetStyle(sheet.GetCell(address)!.StyleId).FontThemeColor);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
