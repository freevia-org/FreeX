using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormatCellsBorderThemeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThemeColorSurvivesEdgeAndRangePresets(bool usePresets)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                workbook.Theme = workbook.Theme.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(12, 34, 56));
                var sheet = window.Session.ActiveSheet;
                CellAddress At(uint row, uint col) => new(sheet.Id, row, col);
                window.Session.SelectRange(new GridRange(At(1, 1), At(2, 2)));
                window.Show();
                var task = window.ShowFormatCellsDialogForTestAsync(3);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FormatCellsCompactDialog");
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == id);
                var link = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1, 0.6);
                if (!usePresets)
                    Find<ToggleButton>("FormatCellsBorderTopToggle").IsChecked = true;
                var picker = Find<FormatCellsColorPicker>(usePresets ? "FormatCellsBorderColorBox" : "FormatCellsBorderTopColorBox");
                var root = (StackPanel)((Flyout)picker.Flyout!).Content!;
                var swatches = root.Children.OfType<WrapPanel>().Single().Children.OfType<Button>();
                var index = CellColorPalettePlanner.BuildDefaultSwatches(workbook.Theme).ToList()
                    .FindIndex(s => s.ThemeColor == link);
                Assert.True(index >= 0);
                swatches.ElementAt(index).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (usePresets)
                {
                    Find<Button>("FormatCellsBorderPresetOutlineButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Find<Button>("FormatCellsBorderPresetInsideButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                Find<Button>("FormatCellsOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await task;
                CellStyle Style(uint row, uint col) => workbook.GetStyle(sheet.GetEffectiveStyleId(row, col));
                Assert.Equal(link, Style(1, 1).BorderTop.ThemeColor);
                Assert.Equal(link.Resolve(workbook.Theme), Style(1, 1).BorderTop.Color);
                if (usePresets)
                {
                    Assert.Equal(link, Style(1, 1).BorderLeft.ThemeColor);
                    Assert.Equal(link, Style(1, 1).BorderRight.ThemeColor);
                    Assert.Equal(link, Style(2, 2).BorderBottom.ThemeColor);
                }
                var changed = workbook.Theme.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(90, 80, 70));
                Assert.Equal(link.Resolve(changed), Style(1, 1).BorderTop.ResolveColor(changed));
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Equal(BorderStyle.None, Style(1, 1).BorderTop.Style);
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
