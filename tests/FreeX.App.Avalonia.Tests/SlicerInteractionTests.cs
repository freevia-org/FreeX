using System.Reflection;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SlicerInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SlicerVisual_ScrollsToLastItemAndRetainsMultiSelectMode()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var slicer = new SlicerModel { Name = "S", Caption = "Region", ColumnCount = 2 };
                string[] items = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J"];
                var layout = SlicerLayoutBuilder.BuildFull(slicer, items, new LayoutRect(0, 0, 180, 65), showScrollBar: true);
                var create = typeof(MainWindow).GetMethod("CreateSlicerVisual", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Canvas Visual() => (Canvas)create.Invoke(window, [slicer, layout, items, 180d, 65d, 1d, true])!;

                var canvas = Visual();
                var toggle = canvas.Children.OfType<ToggleButton>().Single();
                toggle.IsChecked = true;
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var scroll = canvas.Children.OfType<ScrollBar>().Single();
                scroll.Value = scroll.Maximum;
                var tiles = canvas.Children.OfType<Canvas>().Single();
                tiles.Children.OfType<Border>().Select(tile => ((TextBlock)tile.Child!).Text)
                    .Should().Contain("J");

                var rebuilt = Visual();
                rebuilt.Children.OfType<ToggleButton>().Single().IsChecked.Should().BeTrue();
                var rebuiltScroll = rebuilt.Children.OfType<ScrollBar>().Single();
                rebuiltScroll.Value.Should().Be(0);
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
