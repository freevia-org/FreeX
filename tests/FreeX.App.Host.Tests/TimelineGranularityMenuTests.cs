using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class TimelineGranularityMenuTests
{
    [Fact]
    public void NativeTimelineGranularityMenu_OffersFourExclusiveDisplayChoices()
    {
        StaTestRunner.Run(() =>
        {
            var workbook = new Workbook("Book1");
            workbook.AddSheet("Sheet1");
            var workbookRef = new WorkbookRef { Current = workbook };
            var window = new MainWindow(
                NullLogger<MainWindow>.Instance,
                new ViewportService(),
                new CommandBus(_ => new TestCommandContext(workbookRef.Current)),
                new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()),
                Array.Empty<FreeX.Core.IO.IFileAdapter>(),
                workbookRef,
                workbook,
                NullUserMessageService.Instance,
                platformClipboard: new InMemoryPlatformClipboard());

            try
            {
                var timeline = new TimelineModel { Name = "OrderDate", Level = 2 };
                window.Session.Workbook.Timelines.Add(timeline);
                var menu = window.BuildTimelineGranularityMenu(
                    timeline,
                    FreeX.App.Presentation.SlicerTimeline.TimelineGranularity.Month);

                var items = menu.Items.Cast<MenuItem>().ToArray();
                items.Select(item => item.Header).Should().Equal("Years", "Quarters", "Months", "Days");
                items.Count(item => item.IsChecked).Should().Be(1);
                items.Single(item => item.IsChecked).Header.Should().Be("Months");
                items.Should().OnlyContain(item => item.IsCheckable);

                var dayChoice = items.Single(item => Equals(item.Header, "Days"));
                dayChoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                items.Count(item => item.IsChecked).Should().Be(1);
                items.Single(item => item.IsChecked).Header.Should().Be("Days");
                timeline.Level.Should().Be(3, "the choice must execute the shared session command");
            }
            finally
            {
                MainWindowTestCleanup.CloseWithoutSavePrompt(window);
            }
        });
    }
}
