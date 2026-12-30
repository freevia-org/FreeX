using System.Globalization;
using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Threading;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AutoFilterCriteriaFlyoutTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task LargeChecklistRealizesOnlyVisibleRows()
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
                Enumerable.Range(1, 1200).Select(i => (ScalarValue)new NumberValue(i)).ToArray());
            var panel = fixture.Open();
            Dispatcher.UIThread.RunJobs();
            var list = panel.GetLogicalDescendants().OfType<ItemsControl>()
                .Single(control => control.ItemCount == 1200 && control.ItemsPanel?.Build() is VirtualizingStackPanel);
            Assert.Equal(1200, list.ItemCount);
            // The headless flyout has no native popup surface. Host the same checklist and
            // scroll container in a measured window to exercise viewport realization.
            var parent = Assert.IsAssignableFrom<Panel>(list.Parent);
            parent.Children.Remove(list);
            var contents = new StackPanel();
            contents.Children.Add(list);
            var scroll = new ScrollViewer { Content = contents, MaxHeight = 220 };
            var host = new Window { Content = scroll, Width = 320, Height = 220 };
            host.Show();
            try
            {
                host.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var realized = list.GetVisualDescendants().OfType<CheckBox>().Count();
                Assert.InRange(realized, 1, 100);

                var first = list.GetVisualDescendants().OfType<CheckBox>().First();
                var firstValue = first.Tag;
                first.Focus();
                first.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Down,
                    KeyModifiers = KeyModifiers.None
                });
                Dispatcher.UIThread.RunJobs();
                var focused = host.FocusManager?.GetFocusedElement() as CheckBox;
                Assert.NotNull(focused);
                Assert.NotEqual(firstValue, focused.Tag);
                first.IsChecked = false;
                scroll.Offset = new global::Avalonia.Vector(0, scroll.Extent.Height);
                host.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.DoesNotContain(list.GetVisualDescendants().OfType<CheckBox>(), box => Equals(box.Tag, firstValue));
                scroll.Offset = default;
                host.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var restored = list.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Tag, firstValue));
                Assert.False(restored.IsChecked);
            }
            finally
            {
                host.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompoundConditionsApplyAndReopenForWorksheetOrTable(bool useTable)
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
                [new NumberValue(10), new NumberValue(20), new NumberValue(30), new NumberValue(40)],
                useTable);
            var panel = fixture.Open();
            var options = AutoFilterMenuPlanner.CreateCriteriaOptions(
                AutoFilterMenuFilterKind.Number,
                InvariantAutoFilterMenuTextProvider.Instance);
            var secondOptions = AutoFilterDialogCriteriaPlanner.GetSecondRowCriteriaOptions(options);
            var firstIndex = options.ToList().FindIndex(option => option.CriteriaPrefix == ">");
            var secondIndex = secondOptions.ToList().FindIndex(option => option.CriteriaPrefix == "<");
            var firstOperator = Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox");
            var secondOperator = Find<ComboBox>(panel, "AutoFilterSecondCriteriaOperatorBox");
            firstOperator.SelectedIndex = firstIndex;
            Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text = "15";
            secondOperator.SelectedIndex = secondIndex;
            Find<TextBox>(panel, "AutoFilterSecondCriteriaValueBox").Text = "35";
            Assert.Equal("and:>15|<35", RawCriteria(panel).Text);
            Click(panel, "AutoFilterOkButton");
            Assert.Equal([2u, 5u], fixture.Sheet.FilterHiddenRows.Order());

            panel = fixture.Open();
            Assert.Equal(firstIndex, Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox").SelectedIndex);
            Assert.Equal(secondIndex, Find<ComboBox>(panel, "AutoFilterSecondCriteriaOperatorBox").SelectedIndex);
            Assert.Equal("15", Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text);
            Assert.Equal("35", Find<TextBox>(panel, "AutoFilterSecondCriteriaValueBox").Text);
            var connector = Find<ComboBox>(panel, "AutoFilterCriteriaConnectorBox");
            Assert.Equal(0, connector.SelectedIndex);
            connector.SelectedIndex = 1;
            Assert.Equal("or:>15|<35", RawCriteria(panel).Text);
            Click(panel, "AutoFilterCancelButton");
            Assert.Equal([2u, 5u], fixture.Sheet.FilterHiddenRows.Order());

            panel = fixture.Open();
            Find<ComboBox>(panel, "AutoFilterCriteriaConnectorBox").SelectedIndex = 1;
            Click(panel, "AutoFilterOkButton");
            Assert.Empty(fixture.Sheet.FilterHiddenRows);

            panel = fixture.Open();
            Assert.Equal(1, Find<ComboBox>(panel, "AutoFilterCriteriaConnectorBox").SelectedIndex);
            RawCriteria(panel).Text = "=20";
            Click(panel, "AutoFilterOkButton");
            Assert.Equal([2u, 4u, 5u], fixture.Sheet.FilterHiddenRows.Order());

            panel = fixture.Open();
            var valueToAdd = panel.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Tag, "40"));
            valueToAdd.IsChecked = true;
            Click(panel, "AutoFilterOkButton");
            Assert.Equal([2u, 4u], fixture.Sheet.FilterHiddenRows.Order());
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SelectAllClearsOnFirstActivationAndOnlyChangesSearchMatches()
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
                [new TextValue("North"), new TextValue("South"), new TextValue("West")]);
            var panel = fixture.Open();
            // The headless flyout already owns its panel. Move the actual checkbox
            // into a measured window so keyboard activation uses Avalonia's button path.
            var all = Find<CheckBox>(panel, "AutoFilterSelectAllBox");
            var parent = Assert.IsAssignableFrom<Panel>(all.Parent);
            parent.Children.Remove(all);
            var host = new Window { Content = all, Width = 350, Height = 100 };
            host.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.True(all.IsChecked);
                Assert.True(all.Focus());
                host.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                host.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                Assert.False(all.IsChecked);

                var search = Find<TextBox>(panel, "AutoFilterSearchBox_1_1");
                search.Text = "North";
                Dispatcher.UIThread.RunJobs();
                Assert.True(all.Focus());
                host.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                host.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
                search.Text = "";
                Dispatcher.UIThread.RunJobs();
                Assert.Null(all.IsChecked);
                Click(panel, "AutoFilterOkButton");
                Assert.Equal([3u, 4u], fixture.Sheet.FilterHiddenRows.Order());
            }
            finally
            {
                host.Content = null;
                host.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ClearingSearchResetsAddCurrentSelectionBeforeNextSearch()
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture([new TextValue("North"), new TextValue("South")]);
            var panel = fixture.Open();
            var search = Find<TextBox>(panel, "AutoFilterSearchBox_1_1");
            var add = Find<CheckBox>(panel, "AutoFilterAddCurrentSelectionBox");
            search.Text = "North";
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(add.IsVisible);
            add.IsChecked = true;
            search.Text = "";
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(add.IsVisible);
            Assert.False(add.IsChecked);
            search.Text = "South";
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(add.IsVisible);
            Assert.False(add.IsChecked);
            Click(panel, "AutoFilterOkButton");
            Assert.Equal([2u], fixture.Sheet.FilterHiddenRows.Order());
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DatePresetFiltersTheColumnAndReopensAsADynamicPreset()
    {
        await Session.Dispatch(() =>
        {
            var today = DateTime.Today;
            using var fixture = new FilterFixture(
                [DateTimeValue.FromDateTime(today.AddDays(-1)),
                 DateTimeValue.FromDateTime(today),
                 DateTimeValue.FromDateTime(today.AddDays(1))]);
            var panel = fixture.Open();
            var datePreset = Find<ComboBox>(panel, "AutoFilterDatePresetBox");
            var firstOperator = Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox");
            datePreset.SelectedIndex = 1;
            Assert.False(firstOperator.IsEnabled);
            var secondOperatorRow = Assert.IsAssignableFrom<Control>(
                Find<ComboBox>(panel, "AutoFilterSecondCriteriaOperatorBox").Parent);
            Assert.False(secondOperatorRow.IsVisible);
            var expectedCriteria = AutoFilterDialogCriteriaPlanner.BuildDatePresetCriteriaText("Today");
            Assert.Equal(expectedCriteria, RawCriteria(panel).Text);
            Click(panel, "AutoFilterOkButton");
            Assert.Equal([2u, 4u], fixture.Sheet.FilterHiddenRows.Order());
            Assert.Equal("today", fixture.Sheet.AutoFilter!.FilterColumns.Single().DynamicFilter!.Type);
            Assert.Empty(fixture.Sheet.AutoFilter.FilterColumns.Single().CustomFilters);

            panel = fixture.Open();
            var reopenedPreset = Find<ComboBox>(panel, "AutoFilterDatePresetBox");
            Assert.Equal(1, reopenedPreset.SelectedIndex);
            Assert.False(Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox").IsEnabled);
            Assert.Equal(expectedCriteria, RawCriteria(panel).Text);
            Assert.Equal(string.Empty, Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text ?? string.Empty);

            reopenedPreset.SelectedIndex = AutoFilterDialogCriteriaPlanner.GetDatePresetIndex("datepreset:thisQuarter");
            Assert.Equal("datepreset:thisQuarter", RawCriteria(panel).Text);
            Click(panel, "AutoFilterOkButton");
            Assert.Equal("thisQuarter", fixture.Sheet.AutoFilter!.FilterColumns.Single().DynamicFilter!.Type);
            panel = fixture.Open();
            Assert.Equal(reopenedPreset.SelectedIndex, Find<ComboBox>(panel, "AutoFilterDatePresetBox").SelectedIndex);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DateChecklistGroupsByYearMonthAndDayAndAppliesSelectedDay()
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
            [
                DateTimeValue.FromDateTime(new DateTime(2024, 1, 3)),
                DateTimeValue.FromDateTime(new DateTime(2024, 1, 10)),
                DateTimeValue.FromDateTime(new DateTime(2024, 2, 1))
            ]);
            var panel = fixture.Open();
            var yearKey = AutoFilterChecklistHierarchyPlanner.YearKey(2024);
            var year = panel.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Tag, yearKey));
            Assert.True(year.IsChecked);
            year.IsChecked = false;

            panel.GetLogicalDescendants().OfType<Button>().First(button => Equals(button.Tag, yearKey))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var januaryKey = AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 1);
            panel.GetLogicalDescendants().OfType<Button>().First(button => Equals(button.Tag, januaryKey))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var dayKey = AutoFilterChecklistHierarchyPlanner.DayKey(2024, 1, 3);
            var day = panel.GetLogicalDescendants().OfType<CheckBox>().Single(box => Equals(box.Tag, dayKey));
            day.IsChecked = true;
            Click(panel, "AutoFilterOkButton");

            Assert.Equal([3u, 4u], fixture.Sheet.FilterHiddenRows.Order());
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebuildingDateGroupsPreservesKeyboardFocus(bool expand)
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
            [
                DateTimeValue.FromDateTime(new DateTime(2024, 1, 3)),
                DateTimeValue.FromDateTime(new DateTime(2024, 2, 1))
            ]);
            var panel = fixture.Open();
            fixture.DetachFlyout();
            var host = new Window { Content = panel, Width = 340, Height = 650 };
            host.Show();
            try
            {
                host.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var key = AutoFilterChecklistHierarchyPlanner.YearKey(2024);
                Control FindTarget() => expand
                    ? panel.GetVisualDescendants().OfType<Button>().Single(button => button.GetType() == typeof(Button) && Equals(button.Tag, key))
                    : panel.GetVisualDescendants().OfType<CheckBox>().Single(box => Equals(box.Tag, key));
                var original = FindTarget();
                Assert.True(original.Focus());
                if (expand)
                    original.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else
                    ((CheckBox)original).IsChecked = false;
                host.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var replacement = FindTarget();
                Assert.NotSame(original, replacement);
                Assert.Same(replacement, host.FocusManager?.GetFocusedElement());
            }
            finally
            {
                host.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SelectingOneDayIncludesEveryTimeOnThatDate()
    {
        await Session.Dispatch(() =>
        {
            var date = new DateTime(2024, 1, 3);
            using var fixture = new FilterFixture(
            [
                new NumberValue(date.AddHours(9).ToOADate()),
                new NumberValue(date.AddHours(15).ToOADate()),
                new NumberValue(date.AddDays(1).ToOADate())
            ]);
            fixture.SetDateFormat();
            var panel = fixture.Open();
            var yearKey = AutoFilterChecklistHierarchyPlanner.YearKey(2024);
            panel.GetLogicalDescendants().OfType<global::Avalonia.Controls.Button>().First(button => Equals(button.Tag, yearKey))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var monthKey = AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 1);
            panel.GetLogicalDescendants().OfType<global::Avalonia.Controls.Button>().First(button => Equals(button.Tag, monthKey))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var day = panel.GetLogicalDescendants().OfType<CheckBox>().Single(box =>
                Equals(box.Tag, AutoFilterChecklistHierarchyPlanner.DayKey(2024, 1, 3)));
            day.IsChecked = false;
            Click(panel, "AutoFilterOkButton");
            Assert.Equal([2u, 3u], fixture.Sheet.FilterHiddenRows.Order());
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SecondOperatorHasNoNoneRowAndNeedsAValueLikeWpf()
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture([new NumberValue(10), new NumberValue(20)]);
            var panel = fixture.Open();
            var options = AutoFilterMenuPlanner.CreateCriteriaOptions(
                AutoFilterMenuFilterKind.Number,
                InvariantAutoFilterMenuTextProvider.Instance);
            var secondOptions = AutoFilterDialogCriteriaPlanner.GetSecondRowCriteriaOptions(options);
            var secondOperator = Find<ComboBox>(panel, "AutoFilterSecondCriteriaOperatorBox");
            Assert.Equal(secondOptions.Count, secondOperator.ItemCount);
            Assert.Equal(0, secondOperator.SelectedIndex);
            Assert.True(Find<ComboBox>(panel, "AutoFilterCriteriaConnectorBox").IsEnabled);

            Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox").SelectedIndex =
                options.ToList().FindIndex(option => option.CriteriaPrefix == ">");
            Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text = "15";
            Assert.Equal(">15", RawCriteria(panel).Text);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task BetweenAndTopBottomUseWpfHorizontalLabelledRows()
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture([new NumberValue(10), new NumberValue(20)]);
            var panel = fixture.Open();
            var options = AutoFilterMenuPlanner.CreateCriteriaOptions(
                AutoFilterMenuFilterKind.Number,
                InvariantAutoFilterMenuTextProvider.Instance);
            var selector = Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox");
            var minimum = Find<TextBox>(panel, "AutoFilterCriteriaValueBox");
            var maximum = Find<TextBox>(panel, "AutoFilterCriteriaMaximumBox");
            var texts = () => panel.GetLogicalDescendants().OfType<TextBlock>()
                .Where(block => block.IsVisible).Select(block => block.Text).ToList();

            selector.SelectedIndex = options.ToList().FindIndex(option => AutoFilterDialogCriteriaPlanner.IsBetweenOption(option));
            Assert.True(maximum.IsVisible);
            Assert.Same(minimum.Parent, maximum.Parent);
            Assert.Contains(UiText.Get("AutoFilter_MinimumLabel"), texts());
            Assert.Contains(UiText.Get("AutoFilter_MaximumLabel"), texts());

            selector.SelectedIndex = options.ToList().FindIndex(option => AutoFilterDialogCriteriaPlanner.IsTopBottomOption(option));
            Assert.False(maximum.IsVisible);
            Assert.Equal(54, minimum.Width);
            Assert.Equal("10", minimum.Text);
            Assert.Contains(UiText.Get("AutoFilter_ShowLabel"), texts());
            Assert.Contains(UiText.Get("AutoFilter_Items"), texts());
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AverageCriteriaReopenAndCanBeChanged(bool useTable, bool above)
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
                [new NumberValue(10), new NumberValue(20), new NumberValue(30), new NumberValue(40)], useTable);
            var options = AutoFilterMenuPlanner.CreateCriteriaOptions(
                AutoFilterMenuFilterKind.Number, InvariantAutoFilterMenuTextProvider.Instance).ToList();
            var prefix = above ? "above average" : "below average";
            var opposite = above ? "below average" : "above average";
            var index = options.FindIndex(option => option.CriteriaPrefix == prefix);
            var oppositeIndex = options.FindIndex(option => option.CriteriaPrefix == opposite);
            var panel = fixture.Open();
            Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox").SelectedIndex = index;
            Click(panel, "AutoFilterOkButton");
            Assert.Equal(above ? new uint[] { 2, 3 } : [4u, 5u], fixture.Sheet.FilterHiddenRows.Order());

            panel = fixture.Open();
            var selector = Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox");
            Assert.Equal(index, selector.SelectedIndex);
            Assert.Equal(prefix, RawCriteria(panel).Text);
            selector.SelectedIndex = oppositeIndex;
            Assert.Equal(opposite, RawCriteria(panel).Text);
            Click(panel, "AutoFilterOkButton");
            Assert.Equal(above ? new uint[] { 4, 5 } : [2u, 3u], fixture.Sheet.FilterHiddenRows.Order());
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, "top:", "2", "1")]
    [InlineData(true, "top:", "2", "1")]
    [InlineData(false, "bottom:", "2", "1")]
    [InlineData(true, "bottom:", "2", "1")]
    [InlineData(false, "toppercent:", "50", "25")]
    [InlineData(true, "toppercent:", "50", "25")]
    [InlineData(false, "bottompercent:", "50", "25")]
    [InlineData(true, "bottompercent:", "50", "25")]
    public async Task TopBottomCriteriaReopenAndCanBeEdited(bool useTable, string prefix, string count, string editedCount)
    {
        await Session.Dispatch(() =>
        {
            using var fixture = new FilterFixture(
                [new NumberValue(10), new NumberValue(20), new NumberValue(30), new NumberValue(40)], useTable);
            var options = AutoFilterMenuPlanner.CreateCriteriaOptions(
                AutoFilterMenuFilterKind.Number, InvariantAutoFilterMenuTextProvider.Instance);
            var index = options.ToList().FindIndex(option => option.CriteriaPrefix == prefix);
            Assert.True(index >= 0);
            var panel = fixture.Open();
            Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox").SelectedIndex = index;
            Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text = count;
            Click(panel, "AutoFilterOkButton");
            Assert.Equal(2, fixture.Sheet.FilterHiddenRows.Count);

            panel = fixture.Open();
            Assert.Equal(index, Find<ComboBox>(panel, "AutoFilterCriteriaOperatorBox").SelectedIndex);
            Assert.Equal(count, Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text);
            Assert.Equal(prefix + count, RawCriteria(panel).Text);
            Find<TextBox>(panel, "AutoFilterCriteriaValueBox").Text = editedCount;
            Click(panel, "AutoFilterOkButton");
            Assert.Equal(prefix.StartsWith("top", StringComparison.Ordinal) ? new uint[] { 2, 3, 4 } : [3u, 4u, 5u],
                fixture.Sheet.FilterHiddenRows.Order());
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ColorPanelGroupsSwatchesBySectionLikeWpf()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var create = typeof(MainWindow).GetMethod(
                    "CreateAutoFilterColorPanel", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var options = new List<AutoFilterColorOption>
                {
                    new("#00B050", AutoFilterColorFilterKind.FontColor, new CellColor(0, 176, 80)),
                    new("#FFC000", AutoFilterColorFilterKind.CellFillColor, new CellColor(255, 192, 0)),
                    new("No Fill", AutoFilterColorFilterKind.NoFill, null),
                };
                var root = Assert.IsAssignableFrom<Control>(
                    create.Invoke(window, [options, new Action<AutoFilterColorOption>(_ => { }), "AutoFilter_FilterByColor"]));
                var headers = root.GetLogicalDescendants().OfType<TextBlock>()
                    .Select(block => block.Text).ToList();
                Assert.Contains(UiText.Get("AutoFilter_FontColor"), headers);
                Assert.Contains(UiText.Get("AutoFilter_CellColor"), headers);
                var buttons = root.GetLogicalDescendants().OfType<Button>().ToList();
                Assert.Equal(3, buttons.Count);
                Assert.All(buttons, button =>
                {
                    Assert.Equal(92, button.Width);
                    Assert.Equal(24, button.Height);
                });
                var buttonTexts = buttons
                    .Select(button => button.GetLogicalDescendants().OfType<TextBlock>().Single().Text).ToList();
                Assert.Equal(["#00B050", "#FFC000", UiText.Get("AutoFilter_NoFill")], buttonTexts);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Today", "datepreset:today")]
    [InlineData("This Month", "datepreset:thisMonth")]
    [InlineData("This Quarter", "datepreset:thisQuarter")]
    [InlineData("Year to Date", "datepreset:yearToDate")]
    public void DatePresetsUseTheIsoCalendarRequiredByTheFilterParser(string preset, string expected)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fa-IR");
            Assert.Equal(expected, AutoFilterDialogCriteriaPlanner.BuildDatePresetCriteriaText(preset));
            var index = AutoFilterDialogCriteriaPlanner.GetDatePresetIndex(expected);
            Assert.Equal(preset, AutoFilterDialogCriteriaPlanner.DatePresetNames[index]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static TextBox RawCriteria(Control panel) => Find<TextBox>(panel, "AutoFilterCriteriaBox_1_1");

    private static void Click(Control panel, string id) =>
        Find<Button>(panel, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static T Find<T>(Control panel, string id) where T : Control =>
        panel.GetLogicalDescendants().OfType<T>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private sealed class FilterFixture : IDisposable
    {
        private readonly MainWindow _window = new([]);
        private static readonly MethodInfo OpenFlyout = typeof(MainWindow).GetMethod(
            "OpenAutoFilterFlyout", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static readonly FieldInfo CurrentFlyout = typeof(MainWindow).GetField(
            "_autoFilterFlyout", BindingFlags.Instance | BindingFlags.NonPublic)!;

        public Sheet Sheet { get; }

        public FilterFixture(ScalarValue[] values, bool useTable = false)
        {
            Sheet = _window.Session.ActiveSheet;
            Sheet.SetCell(new CellAddress(Sheet.Id, 1, 1), new TextValue("Filter"));
            for (var index = 0; index < values.Length; index++)
                Sheet.SetCell(new CellAddress(Sheet.Id, (uint)(index + 2), 1), values[index]);

            var range = new GridRange(new CellAddress(Sheet.Id, 1, 1), new CellAddress(Sheet.Id, (uint)(values.Length + 1), 1));
            if (useTable)
            {
                Sheet.StructuredTables.Add(new StructuredTableModel
                {
                    Id = 1,
                    Name = "FilterTable",
                    DisplayName = "FilterTable",
                    Range = range,
                    HasAutoFilter = true,
                });
            }
            else
            {
                Sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
            }

            _window.Show();
        }

        public void SetDateFormat()
        {
            var styleId = _window.Session.Workbook.RegisterStyle(new CellStyle { NumberFormat = "m/d/yyyy h:mm" });
            for (uint row = 2; row <= 4; row++)
                Sheet.GetCell(row, 1)!.StyleId = styleId;
        }

        public Control Open()
        {
            OpenFlyout.Invoke(_window, [_window, new CellAddress(Sheet.Id, 1, 1)]);
            return Assert.IsAssignableFrom<Control>(Assert.IsType<Flyout>(CurrentFlyout.GetValue(_window)).Content);
        }

        public void DetachFlyout()
        {
            if (CurrentFlyout.GetValue(_window) is Flyout flyout)
            {
                flyout.Hide();
                flyout.Content = null;
            }
        }

        public void Dispose()
        {
            (CurrentFlyout.GetValue(_window) as Flyout)?.Hide();
            _window.AllowCloseWithoutDirtyPromptForParityCapture();
            _window.Close();
        }
    }
}
