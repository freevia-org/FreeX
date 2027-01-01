using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Presentation.Sparklines;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class CrossSheetSparklineDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task EditingSparklineStyleUpdatesGroupButUnchangedDialogPreservesMembers()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var first = new SparklineModel { GroupId = 7, Location = new(sheet.Id, 1, 4), DataRange = GridRange.Parse("A1:C1", sheet.Id) };
                var second = new SparklineModel { GroupId = 7, Location = new(sheet.Id, 2, 4), DataRange = GridRange.Parse("A2:C2", sheet.Id), ShowHighPoint = true };
                sheet.Sparklines.AddRange([first, second]);
                var edit = typeof(MainWindow).GetMethod("ShowEditSparklineDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                async Task Edit(bool change)
                {
                    var flow = (Task)edit.Invoke(window, [second])!;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                    var dialog = window.OwnedWindows.OfType<Window>().Single();
                    T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                        .Single(control => AutomationProperties.GetAutomationId(control) == id);
                    if (change)
                        Find<ComboBox>("SparklineEditTypeBox").SelectedIndex = (int)SparklineKind.Column;
                    Find<Button>("EditSparklineOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await flow.WaitAsync(TimeSpan.FromSeconds(10));
                }

                await Edit(false);
                Assert.False(first.ShowHighPoint);
                Assert.True(second.ShowHighPoint);
                await Edit(true);
                Assert.Equal(SparklineKind.Column, first.Kind);
                Assert.Equal(SparklineKind.Column, second.Kind);
                Assert.True(first.ShowHighPoint && second.ShowHighPoint);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task InvalidDateAxisKeepsEditorOpenUntilItMatchesTheProposedGroupSource()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var session = window.Session;
                var sheet = session.ActiveSheet;
                var group = Enumerable.Range(1, 2).Select(row => new SparklineModel
                {
                    GroupId = 7,
                    Location = CellAddress.Parse($"E{row}", sheet.Id),
                    DataRange = GridRange.Parse($"A{row}:C{row}", sheet.Id)
                }).ToArray();
                sheet.Sparklines.AddRange(group);
                var flow = (Task)typeof(MainWindow).GetMethod("ShowEditSparklineDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [group[0]])!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                Find<CheckBox>("SparklineEditApplySourceToGroup").IsChecked = true;
                Find<TextBox>("SparklineEditDataRangeBox").Text = "A1:D2";
                Find<Expander>("SparklineEditAxisOptions").IsExpanded = true;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dates = Find<TextBox>("SparklineEditDateAxisBox");
                foreach (var invalid in new[] { "A1:B2", "A1:C1" })
                {
                    dates.Text = invalid;
                    Find<Button>("EditSparklineOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                    Assert.False(flow.IsCompleted);
                    Assert.True(dialog.IsVisible);
                    var warning = dialog.OwnedWindows.OfType<Window>().Single();
                    warning.Close();
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                    Assert.All(group, item => Assert.Null(item.DateAxisRange));
                }
                dates.Text = "A1:D1";
                Find<Button>("EditSparklineOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await flow.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.All(group, item => Assert.Equal(GridRange.Parse("A1:D1", sheet.Id), item.DateAxisRange));
                Assert.Equal(GridRange.Parse("A2:D2", sheet.Id), group[1].DataRange);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                {
                    foreach (var child in dialog.OwnedWindows.ToArray()) child.Close();
                    if (dialog.IsVisible) dialog.Close();
                }
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EditGroupSourceFromAnotherSheetPreservesLocations()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var session = window.Session;
                var host = session.ActiveSheet;
                var source = session.Workbook.AddSheet("Replacement Data");
                var group = Enumerable.Range(1, 2).Select(row => new SparklineModel
                {
                    GroupId = 7,
                    Location = CellAddress.Parse($"D{row}", host.Id),
                    DataRange = GridRange.Parse($"A{row}:C{row}", host.Id)
                }).ToArray();
                host.Sparklines.AddRange(group);
                var flow = (Task)typeof(MainWindow).GetMethod("ShowEditSparklineDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [group[0]])!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                Find<CheckBox>("SparklineEditApplySourceToGroup").IsChecked = true;
                Find<CheckBox>("SparklineEditShowAxis").IsChecked = true;
                Find<CheckBox>("SparklineEditShowHidden").IsChecked = true;
                Find<CheckBox>("SparklineEditRightToLeft").IsChecked = true;
                Find<ComboBox>("SparklineEditEmptyCells").SelectedIndex = 2;
                Assert.Equal("A1:C2", Find<TextBox>("SparklineEditDataRangeBox").Text);
                Find<Button>("SparklineEditDataRangePicker").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                session.SelectSheet(source.Id);
                session.SelectRange(GridRange.Parse("F4:H5", source.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("'Replacement Data'!F4:H5", Find<TextBox>("SparklineEditDataRangeBox").Text);
                Find<Expander>("SparklineEditAxisOptions").IsExpanded = true;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                Find<ComboBox>("SparklineEditMinScale").SelectedIndex = (int)SparklineAxisScaling.Custom;
                Find<TextBox>("SparklineEditMinValue").Text = "-2";
                Find<ComboBox>("SparklineEditMaxScale").SelectedIndex = (int)SparklineAxisScaling.Group;
                Find<Button>("SparklineEditDateAxisPicker").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                session.SelectSheet(source.Id);
                session.SelectRange(GridRange.Parse("A1:C1", source.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("'Replacement Data'!A1:C1", Find<TextBox>("SparklineEditDateAxisBox").Text);
                Find<Button>("EditSparklineOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await flow.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(host.Id, session.ActiveSheet.Id);
                Assert.Equal(GridRange.Parse("F4:H4", source.Id), group[0].DataRange);
                Assert.Equal(GridRange.Parse("F5:H5", source.Id), group[1].DataRange);
                Assert.Equal(CellAddress.Parse("D1", host.Id), group[0].Location);
                Assert.Equal(CellAddress.Parse("D2", host.Id), group[1].Location);
                Assert.All(group, item =>
                {
                    Assert.True(item.ShowAxis && item.DisplayHidden && item.RightToLeft);
                    Assert.Equal(SparklineEmptyCellDisplay.Span, item.DisplayEmptyCellsAs);
                    Assert.Equal(SparklineAxisScaling.Custom, item.MinAxisType);
                    Assert.Equal(-2, item.ManualMin);
                    Assert.Equal(SparklineAxisScaling.Group, item.MaxAxisType);
                    Assert.Equal(GridRange.Parse("A1:C1", source.Id), item.DateAxisRange);
                });
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    if (dialog.IsVisible) dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PickedSourceCreatesSparklinesOnOriginalSheet()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var session = window.Session;
                var host = session.ActiveSheet;
                var source = session.Workbook.AddSheet("Source List");
                for (uint row = 1; row <= 2; row++)
                    for (uint col = 1; col <= 3; col++)
                        source.SetCell(new CellAddress(source.Id, row, col), new NumberValue(row * col));
                session.SelectRange(GridRange.Parse("D1:D2", host.Id));
                var flow = (Task)typeof(MainWindow).GetMethod("ShowInsertSparklineDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [SparklineKind.Line, null, null])!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                Find<Button>("SparklineSelectDataRangeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                session.SelectSheet(source.Id);
                session.SelectRange(GridRange.Parse("A1:C2", source.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("'Source List'!A1:C2", Find<TextBox>("SparklineDataRangeBox").Text);
                Find<TextBox>("SparklineLocationRangeBox").Text = "D1:D2";
                Find<Button>("InsertSparklineOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await flow.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(host.Id, session.ActiveSheet.Id);
                Assert.Equal(2, host.Sparklines.Count);
                Assert.All(host.Sparklines, sparkline => Assert.Equal(source.Id, sparkline.DataRange.Start.Sheet));
                Assert.Equal(new double[] { 1, 2, 3 }, SparklineSeriesReader.ReadSeries(session.Workbook, host, host.Sparklines[0]));
                Assert.Empty(source.Sparklines);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    if (dialog.IsVisible) dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
