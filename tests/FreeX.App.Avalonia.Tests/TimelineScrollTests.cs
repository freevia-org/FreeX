using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class TimelineScrollTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ScrollbarInput_SavesTheNewPosition(bool keyboard)
    {
        await Session.Dispatch(() =>
        {
            var owner = new MainWindow([]);
            Window? host = null;
            try
            {
                var timeline = new TimelineModel { Name = "T", StartDate = "2024-01-01", EndDate = "2026-12-31" };
                owner.Session.Workbook.Timelines.Add(timeline);
                var layout = TimelineLayoutBuilder.Build(timeline, new LayoutRect(0, 0, 300, 110), scrollable: true);
                var create = typeof(MainWindow).GetMethod("CreateTimelineVisual", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var canvas = (Canvas)create.Invoke(owner, [timeline, layout, 300d, 110d, 1d, true])!;
                host = new Window { Width = 330, Height = 140, Content = canvas };
                host.Show();
                host.UpdateLayout();
                var scroll = canvas.Children.OfType<ScrollBar>().Single();
                if (keyboard)
                {
                    scroll.Focus().Should().BeTrue();
                    host.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    host.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                }
                else
                {
                    var thumb = scroll.GetVisualDescendants().OfType<Thumb>().Single();
                    var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), host)!.Value;
                    host.MouseMove(start, RawInputModifiers.None);
                    host.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                    host.MouseMove(start + new Vector(60, 0), RawInputModifiers.LeftMouseButton);
                    timeline.ScrollPosition.Should().BeNull();
                    host.MouseUp(start + new Vector(60, 0), MouseButton.Left, RawInputModifiers.None);
                }
                scroll.Value.Should().BeGreaterThan(0);
                timeline.ScrollPosition.Should().NotBeNull();
            }
            finally
            {
                host?.Close();
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
