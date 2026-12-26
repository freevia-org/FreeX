using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AutomaticFontColorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AutomaticFromRibbonOrNativeMenuClearsTheSelectedFontColor(bool native) => Session.Dispatch(() =>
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
                FontColor = new CellColor(12, 34, 56), FontThemeColor = theme, Bold = true
            });
            window.Session.SelectCell(address);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var targetType = typeof(MainWindow).GetNestedType("ColorPaletteTarget", BindingFlags.NonPublic)!;
            var target = Enum.Parse(targetType, "Font");
            if (native)
            {
                var menu = (NativeMenu)typeof(MainWindow).GetMethod("CreateNativeColorPaletteMenu", flags)!
                    .Invoke(window, [target, false])!;
                var automatic = menu.Items.OfType<NativeMenuItem>().First();
                ((INativeMenuItemExporterEventsImplBridge)automatic).RaiseClicked();
            }
            else
            {
                var flyout = (Flyout)typeof(MainWindow).GetMethod("CreateColorPaletteFlyout", flags)!
                    .Invoke(window, [target, false])!;
                var root = (StackPanel)((Border)flyout.Content!).Child!;
                var automatic = (Button)root.Children[0];
                automatic.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            var style = workbook.GetStyle(sheet.GetCell(address)!.StyleId);
            Assert.Equal(CellColor.Black, style.FontColor);
            Assert.Null(style.FontThemeColor);
            Assert.True(style.Bold);
            Assert.True(window.Session.UndoLastEdit().Success);
            Assert.Equal(theme, workbook.GetStyle(sheet.GetCell(address)!.StyleId).FontThemeColor);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);
}
