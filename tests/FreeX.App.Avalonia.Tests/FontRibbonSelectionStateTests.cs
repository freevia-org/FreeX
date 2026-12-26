using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FontRibbonSelectionStateTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task FontFieldsFollowActiveCellWithoutFormattingTheSelection()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 1, 1);
                var second = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(first, new TextValue("First"));
                sheet.SetCell(second, new TextValue("Second"));
                var firstStyle = window.Session.Workbook.RegisterStyle(new CellStyle { FontName = "Arial", FontSize = 12 });
                var secondStyle = window.Session.Workbook.RegisterStyle(new CellStyle { FontName = "Consolas", FontSize = 17 });
                sheet.GetCell(first)!.StyleId = firstStyle;
                sheet.GetCell(second)!.StyleId = secondStyle;

                var ribbon = (Control)typeof(MainWindow).GetField("_ribbonControl", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var refresh = (Action)typeof(MainWindow).GetField("_refreshRibbonToggleStates", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var font = ribbon.GetLogicalDescendants().OfType<ComboBox>().First(box => Equals(box.Tag, "Font"));
                var size = ribbon.GetLogicalDescendants().OfType<ComboBox>().First(box => Equals(box.Tag, "Font Size"));

                window.Session.SelectCell(first);
                window.Session.SelectAnchoredRange(first, second);
                refresh();
                font.Text.Should().Be("Arial");
                size.Text.Should().Be("12");

                window.Session.SelectCell(second);
                refresh();
                font.Text.Should().Be("Consolas");
                size.Text.Should().Be("17");
                sheet.GetCell(first)!.StyleId.Should().Be(firstStyle);
                sheet.GetCell(second)!.StyleId.Should().Be(secondStyle);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
