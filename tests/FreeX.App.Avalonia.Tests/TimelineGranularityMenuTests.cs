extern alias ProductionAvalonia;

using System.Reflection;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using FreeX.App.Services;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class TimelineGranularityMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task TimelineGranularityFlyout_OffersFourExclusiveDisplayChoices() => Session.Dispatch(() =>
    {
        var window = new ShippingMainWindow([]);
        try
        {
            var timeline = new TimelineModel { Name = "OrderDate", Level = 2 };
            WorkbookSessionOf(window).Workbook.Timelines.Add(timeline);
            var builder = typeof(ShippingMainWindow).GetMethod(
                "BuildTimelineGranularityFlyout",
                BindingFlags.Instance | BindingFlags.NonPublic);
            builder.Should().NotBeNull();

            var flyout = (MenuFlyout)builder!.Invoke(
                window,
                [timeline,
                    FreeX.App.Presentation.SlicerTimeline.TimelineGranularity.Month])!;
            var items = flyout.Items.OfType<MenuItem>().ToArray();

            items.Select(item => item.Header).Should().Equal("Years", "Quarters", "Months", "Days");
            items.Count(item => item.IsChecked).Should().Be(1);
            items.Single(item => item.IsChecked).Header.Should().Be("Months");
            items.Should().OnlyContain(item => item.ToggleType == MenuItemToggleType.Radio);
            items.Select(item => item.GroupName).Distinct().Should().ContainSingle();
            items.Single(item => Equals(item.Header, "Days"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            timeline.Level.Should().Be(3, "the choice must execute the shared session command");
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);

    private static WorkbookSession WorkbookSessionOf(ShippingMainWindow window) =>
        (WorkbookSession)(typeof(ShippingMainWindow).GetField(
            "_session",
            BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window)
            ?? throw new InvalidOperationException("The shipping workbook session was not found."));
}

file static class TimelineGranularityMenuWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window)
    {
        var field = typeof(ShippingMainWindow).GetField(
            "_allowCloseWithoutDirtyPrompt",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping window close guard was not found.");
        field.SetValue(window, true);
    }
}
