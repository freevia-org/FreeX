using System.Reflection;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class TimelineRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task TimelineVisual_RendersSharedYearAndPeriodLabelsAndHandles()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var timeline = new TimelineModel
                {
                    Name = "Timeline1",
                    Caption = "Date",
                    StartDate = "2024-01-01",
                    EndDate = "2025-12-31",
                    SelectedStartDate = "2024-03-01",
                    SelectedEndDate = "2024-06-30"
                };
                var layout = TimelineLayoutBuilder.Build(timeline, new LayoutRect(0, 0, 500, 110));
                var create = typeof(MainWindow).GetMethod("CreateTimelineVisual", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var canvas = (Canvas)create.Invoke(window, [timeline, layout, 500d, 110d, 1d, false])!;
                var labels = canvas.Children.OfType<TextBlock>().Select(label => label.Text).ToArray();

                foreach (var (year, _, width) in TimelineLayoutBuilder.GetYearBannerSpans(layout))
                    if (width >= 4)
                        labels.Should().Contain(year.ToString(System.Globalization.CultureInfo.InvariantCulture));

                var ticks = TimelineLayoutBuilder.GetTickLabels(layout);
                ticks.Should().NotBeEmpty();
                foreach (var (label, _) in ticks)
                    labels.Should().Contain(label);

                canvas.Children.OfType<Border>().Count(border =>
                    Equals(border.Background, Brushes.White) && border.BorderThickness.Left > 0).Should().Be(2);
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
