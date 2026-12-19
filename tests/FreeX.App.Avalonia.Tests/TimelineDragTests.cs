using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class TimelineDragTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task DraggingStartHandle_PreviewsThenCommitsBoundaryOnRelease()
    {
        await Session.Dispatch(() =>
        {
            var owner = new MainWindow([]);
            Window? host = null;
            try
            {
                var sheet = owner.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), DateTimeValue.FromDateTime(new DateTime(2024, 1, 1)));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), DateTimeValue.FromDateTime(new DateTime(2024, 12, 31)));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var pivot = new PivotTableModel
                {
                    Name = "PivotTable1",
                    CacheId = 1,
                    SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
                    TargetRange = new GridRange(new CellAddress(sheet.Id, 3, 4), new CellAddress(sheet.Id, 8, 6))
                };
                pivot.RowFields.Add(new PivotFieldModel(0, Grouping: PivotFieldGrouping.Day));
                pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
                sheet.PivotTables.Add(pivot);
                var timeline = new TimelineModel
                {
                    Name = "Timeline1", SourcePivotTableName = pivot.Name, SourceFieldName = "Date",
                    StartDate = "2024-01-01", EndDate = "2024-12-31",
                    SelectedStartDate = "2024-03-01", SelectedEndDate = "2024-06-30"
                };
                owner.Session.Workbook.Timelines.Add(timeline);

                var layout = TimelineLayoutBuilder.Build(timeline, new LayoutRect(0, 0, 500, 110));
                var create = typeof(MainWindow).GetMethod("CreateTimelineVisual", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var canvas = (Canvas)create.Invoke(owner, [timeline, layout, 500d, 110d, 1d, true])!;
                host = new Window { Width = 520, Height = 140, Content = canvas };
                host.Show();
                host.UpdateLayout();
                var handle = canvas.Children.OfType<Border>().First(border => Equals(border.Background, Brushes.White));
                var originalLeft = handle.Margin.Left;
                var start = canvas.TranslatePoint(new Point(layout.StartHandle.Rect.Center.X, layout.StartHandle.Rect.Center.Y), host)!.Value;
                var date = new DateOnly(2024, 4, 15);
                var ratio = (date.DayNumber - layout.RangeStart!.Value.DayNumber) /
                    (double)(layout.RangeEnd!.Value.DayNumber - layout.RangeStart.Value.DayNumber);
                var target = canvas.TranslatePoint(new Point(layout.TrackRect.Left + ratio * layout.TrackRect.Width,
                    layout.TrackRect.Center.Y), host)!.Value;

                host.MouseMove(start, RawInputModifiers.None);
                host.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                host.MouseMove(target, RawInputModifiers.LeftMouseButton);
                handle.Margin.Left.Should().BeGreaterThan(originalLeft);
                timeline.SelectedStartDate.Should().Be("2024-03-01");
                host.MouseUp(target, MouseButton.Left, RawInputModifiers.None);
                timeline.SelectedStartDate.Should().Be("2024-04-01");
                timeline.SelectedEndDate.Should().Be("2024-06-30");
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
