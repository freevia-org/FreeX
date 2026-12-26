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
public sealed class FormatCellsFillThemeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task FillAndPatternKeepThemeLinksUntilExplicitRgbIsEntered(int mode)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                workbook.Theme = workbook.Theme.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(12, 34, 56));
                var fillLink = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1);
                var patternLink = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2);
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 1, 1);
                sheet.SetCell(address, new TextValue("value"));
                sheet.GetCell(address)!.StyleId = workbook.RegisterStyle(new CellStyle
                {
                    FillColor = CellColor.Black,
                    FillThemeColor = fillLink,
                    FillPatternStyle = CellFillPatternStyle.DarkGrid,
                    FillPatternColor = CellColor.Black,
                    FillPatternThemeColor = patternLink
                });
                window.Session.SelectCell(address);
                window.Show();
                var task = window.ShowFormatCellsDialogForTestAsync(4);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single(w =>
                    AutomationProperties.GetAutomationId(w) == "FormatCellsCompactDialog");
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == id);
                void Pick(string id, WorkbookThemeColorReference link)
                {
                    var picker = Find<FormatCellsColorPicker>(id);
                    var root = (StackPanel)((Flyout)picker.Flyout!).Content!;
                    var swatches = root.Children.OfType<WrapPanel>().Single().Children.OfType<Button>();
                    var index = CellColorPalettePlanner.BuildDefaultSwatches(workbook.Theme).ToList()
                        .FindIndex(s => s.ThemeColor == link);
                    Assert.True(index >= 0);
                    swatches.ElementAt(index).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                if (mode == 1)
                {
                    fillLink = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3, 0.6);
                    patternLink = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent4, -0.25);
                    Pick("FormatCellsFillColorBox", fillLink);
                    Pick("FormatCellsFillPatternColorBox", patternLink);
                }
                else if (mode == 2)
                    Find<TextBox>("FormatCellsFillColorTextBox").Text = "#0C2238";

                Find<Button>("FormatCellsOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await task;
                var style = workbook.GetStyle(sheet.GetCell(address)!.StyleId);
                Assert.Equal(mode == 2 ? null : fillLink, style.FillThemeColor);
                Assert.Equal(patternLink, style.FillPatternThemeColor);
                Assert.Equal(mode == 2 ? new CellColor(12, 34, 56) : fillLink.Resolve(workbook.Theme),
                    style.ResolveFillColor(workbook.Theme));
                Assert.Equal(patternLink.Resolve(workbook.Theme), style.ResolveFillPatternColor(workbook.Theme));
                if (mode != 0)
                {
                    Assert.True(window.Session.UndoLastEdit().Success);
                    var restored = workbook.GetStyle(sheet.GetCell(address)!.StyleId);
                    Assert.Equal(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1), restored.FillThemeColor);
                    Assert.Equal(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2), restored.FillPatternThemeColor);
                }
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
