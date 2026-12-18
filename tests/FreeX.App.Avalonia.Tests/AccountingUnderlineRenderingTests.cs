using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Layout;
using FreeX.App.Avalonia;
using FreeX.Core.Model;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AccountingUnderlineRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public Task WorksheetAccountingUnderlinesSpanTheCell(bool doubleLine, int count) =>
        Session.Dispatch(() =>
        {
            var style = new CellStyle { Underline = true, DoubleUnderline = doubleLine, AccountingUnderline = true };
            var border = MainWindow.CreateCellBorder("123", null, Brushes.Black, TextAlignment.Right,
                global::Avalonia.Layout.VerticalAlignment.Center, TextWrapping.NoWrap, FontWeight.Normal, FontStyle.Normal,
                12, null, false, style: style, cellWidth: 100, cellHeight: 24, isWorksheetCell: true);
            var host = Assert.IsType<Grid>(border.Child);
            var lines = host.Children.OfType<Canvas>().Single().Children.OfType<Rectangle>().ToArray();
            Assert.Equal(count, lines.Length);
            Assert.All(lines, line => Assert.Equal(96, line.Width));
        }, CancellationToken.None);
}
