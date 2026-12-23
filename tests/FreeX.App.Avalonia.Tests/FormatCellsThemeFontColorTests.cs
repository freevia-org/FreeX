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
public sealed class FormatCellsThemeFontColorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ThemeSwatchUsesWorkbookColorsAndKeepsItsThemeLink()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                var customColor = new CellColor(12, 34, 56);
                workbook.Theme = workbook.Theme.WithColor(WorkbookThemeColorSlot.Accent1, customColor);
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(address, new TextValue("value"));
                window.Session.SelectCell(address);
                window.Show();
                var task = window.ShowFormatCellsDialogForTestAsync(2);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FormatCellsCompactDialog");
                Button Find(string id) => dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == id);
                var picker = (FormatCellsColorPicker)Find("FormatCellsFontColorBox");
                var root = (StackPanel)((Flyout)picker.Flyout!).Content!;
                var swatches = root.Children.OfType<WrapPanel>().Single().Children.OfType<Button>();
                var index = CellColorPalettePlanner.BuildDefaultSwatches(workbook.Theme).ToList()
                    .FindIndex(s => s.ThemeColor == new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.6));
                Assert.True(index >= 0);
                swatches.ElementAt(index).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Find("FormatCellsOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await task;
                var style = workbook.GetStyle(sheet.GetCell(address)!.StyleId);
                var link = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.6);
                Assert.Equal(link, style.FontThemeColor);
                Assert.Equal(link.Resolve(workbook.Theme), style.FontColor);
                Assert.Equal(link.Resolve(workbook.Theme), style.ResolveFontColor(workbook.Theme));
                var changedTheme = workbook.Theme.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(90, 80, 70));
                Assert.Equal(link.Resolve(changedTheme), style.ResolveFontColor(changedTheme));
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Null(workbook.GetStyle(sheet.GetCell(address)!.StyleId).FontThemeColor);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
