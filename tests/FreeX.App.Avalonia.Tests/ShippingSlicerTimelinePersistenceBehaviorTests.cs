extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Shipping picker warnings and UI-created controls through pane history and XLSX reload.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingSlicerTimelinePersistenceBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task BlankInput_UsesTheWpfOwnedWarningAndTarget_ThenTheSamePickerCanCreateAPersistedControl(
        bool timeline, bool blankCaption) => Run(async f =>
    {
        var dialog = await f.OpenAsync(timeline);
        var prefix = Prefix(timeline);
        var field = Find<ComboBox>(dialog, prefix + "FieldList");
        var caption = Find<TextBox>(dialog, prefix + "CaptionBox");
        field.Text = blankCaption ? Field(timeline) : " ";
        caption.Text = blankCaption ? "  " : Name(timeline);
        var before = f.Capture();
        Click(dialog, prefix + "OkButton");
        await DrainAsync();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.Title.Should().Be(dialog.Title);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        warning.MessageButtons.Should().Be(UserMessageButtons.Ok);
        var key = (timeline, blankCaption) switch
        {
            (false, false) => "PivotSlicerTimeline_SelectFieldToConnect",
            (false, true) => "PivotSlicerTimeline_EnterSlicerCaption",
            (true, false) => "PivotSlicerTimeline_SelectDateFieldToConnect",
            _ => "PivotSlicerTimeline_EnterTimelineCaption",
        };
        warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).Should().Contain(UiText.Get(key));
        dialog.IsVisible.Should().BeTrue();
        f.PendingOpener!.IsCompleted.Should().BeFalse();
        f.AssertUnchanged(before);
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        dialog.OwnedWindows.Should().BeEmpty();
        if (blankCaption)
        {
            dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(caption);
            caption.SelectionStart.Should().Be(0);
            caption.SelectionEnd.Should().Be(caption.Text!.Length);
        }
        else
        {
            // WPF maps to its editable ComboBox and does not request SelectAll for a ComboBox.
            var editor = field.GetVisualDescendants().OfType<TextBox>().First();
            dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        }
        f.AssertUnchanged(before);
        field.Text = Field(timeline);
        caption.Text = " " + Name(timeline) + " ";
        Click(dialog, prefix + "OkButton");
        await f.AwaitClosedAsync();
        await f.AssertInsertionHistoryAndXlsxAsync(before, timeline);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AcceptedPickerOutput_ReloadsIntoTheShippingPane_AndItsFilterClearHistoryPersists(bool timeline) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(timeline);
        Find<ComboBox>(dialog, Prefix(timeline) + "FieldList").Text = Field(timeline);
        Find<TextBox>(dialog, Prefix(timeline) + "CaptionBox").Text = Name(timeline);
        Click(dialog, Prefix(timeline) + "OkButton");
        await f.AwaitClosedAsync();
        await f.AssertInsertionHistoryAndXlsxAsync(before, timeline);

        var identity = Describe(f.Session.Workbook, timeline);
        var loaded = f.RoundTrip(timeline, filtered: false);
        await f.AdoptReloadedAsync(loaded);
        Describe(f.Session.Workbook, timeline).Should().Be(identity);
        var depth = f.Session.UndoStackDepth;
        await f.ApplyFilterAsync(timeline);
        AssertFilter(f.Session.Workbook, timeline, filtered: true);
        f.Session.UndoStackDepth.Should().Be(depth + 1);
        Describe(f.Session.Workbook, timeline).Should().Be(identity);
        f.RoundTrip(timeline, filtered: true);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AssertFilter(f.Session.Workbook, timeline, filtered: false);
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AssertFilter(f.Session.Workbook, timeline, filtered: true);

        var clear = Find<Button>(f.Pane, (timeline ? "TimelinePaneClear_" : "SlicerPaneClear_") + Name(timeline));
        clear.IsEnabled.Should().BeTrue();
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        AssertFilter(f.Session.Workbook, timeline, filtered: false);
        f.Session.UndoStackDepth.Should().Be(depth + 2);
        f.RoundTrip(timeline, filtered: false);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AssertFilter(f.Session.Workbook, timeline, filtered: true);
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AssertFilter(f.Session.Workbook, timeline, filtered: false);
        Describe(f.Session.Workbook, timeline).Should().Be(identity);
        f.RoundTrip(timeline, filtered: false);
    });

    private static void AssertFilter(Workbook workbook, bool timeline, bool filtered)
    {
        if (timeline)
        {
            var control = workbook.Timelines.Should().ContainSingle().Which;
            control.SelectedStartDate.Should().Be(filtered ? "2026-01-05" : null);
            control.SelectedEndDate.Should().Be(filtered ? "2026-01-31" : null);
        }
        else
        {
            var control = workbook.Slicers.Should().ContainSingle().Which;
            if (filtered) control.SelectedItems.Should().Equal("North");
            else control.SelectedItems.Should().BeEmpty();
        }
    }

    private static ControlIdentity Describe(Workbook workbook, bool timeline)
    {
        var owner = workbook.Sheets.Single(sheet => sheet.PivotTables.Any(pivot => pivot.Name == "PickerPivot"));
        if (timeline)
        {
            workbook.Slicers.Should().BeEmpty();
            var control = workbook.Timelines.Should().ContainSingle().Which;
            control.Name.Should().Be(Name(true));
            control.CacheName.Should().Be("Timeline_QA_Timeline");
            control.SourcePivotTableName.Should().Be("PickerPivot");
            control.SourceFieldName.Should().Be("Date");
            control.StartDate.Should().Be("2026-01-05");
            control.EndDate.Should().Be("2026-02-02");
            control.DrawingAnchor.Should().NotBeNull();
            // The common insertion command leaves timeline SourceSheetName null; the reader may fill it.
            (control.SourceSheetName ?? owner.Name).Should().Be("PickerSource");
            return new(control.Name, control.CacheName, control.SourcePivotTableName!, control.SourceFieldName!,
                control.SourceSheetName ?? owner.Name, JsonSerializer.Serialize(control.DrawingAnchor), control.StartDate, control.EndDate);
        }
        workbook.Timelines.Should().BeEmpty();
        var slicer = workbook.Slicers.Should().ContainSingle().Which;
        slicer.Name.Should().Be(Name(false));
        slicer.CacheName.Should().Be("Slicer_QA_Slicer");
        slicer.SourcePivotTableName.Should().Be("PickerPivot");
        slicer.SourceFieldName.Should().Be("Region");
        slicer.DrawingAnchor.Should().NotBeNull();
        (slicer.SourceSheetName ?? owner.Name).Should().Be("PickerSource");
        return new(slicer.Name, slicer.CacheName, slicer.SourcePivotTableName!, slicer.SourceFieldName!,
            slicer.SourceSheetName ?? owner.Name, JsonSerializer.Serialize(slicer.DrawingAnchor), null, null);
    }

    private static Task Run(Func<PickerFixture, Task> test) => Headless.Dispatch(async () =>
    {
        typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", true)!
            .GetMethod("Install", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        using var directory = new TestTemporaryDirectory("freex-shipping-filter-persistence-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        PickerFixture? fixture = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));
            window = new ShippingMainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new PickerFixture(window);
            await test(fixture);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    try
                    {
                        CloseOwned(window);
                        await DrainAsync();
                        if (fixture?.PendingOpener is { } pending) await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
                        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                        ((IEnumerable)registry.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!)
                            .Cast<ShippingMainWindow>().Should().NotContain(window);
                    }
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    private sealed class PickerFixture
    {
        private readonly ShippingMainWindow _window;
        public PickerFixture(ShippingMainWindow window)
        {
            _window = window;
            var sheet = Session.Workbook.AddSheet("PickerSource");
            sheet.SetCell(Address(sheet, "A1"), new TextValue("Region"));
            sheet.SetCell(Address(sheet, "B1"), new TextValue("Date"));
            sheet.SetCell(Address(sheet, "C1"), new TextValue("Amount"));
            sheet.SetCell(Address(sheet, "A2"), new TextValue("North"));
            sheet.SetCell(Address(sheet, "B2"), DateTimeValue.FromDateTime(new DateTime(2026, 1, 5)));
            sheet.SetCell(Address(sheet, "C2"), new NumberValue(10));
            sheet.SetCell(Address(sheet, "A3"), new TextValue("South"));
            sheet.SetCell(Address(sheet, "B3"), DateTimeValue.FromDateTime(new DateTime(2026, 2, 2)));
            sheet.SetCell(Address(sheet, "C3"), new NumberValue(30));
            sheet.SetCell(Address(sheet, "J2"), new TextValue("unrelated source neighbor"));
            var untouched = Session.Workbook.AddSheet("Unrelated");
            untouched.SetCell(Address(untouched, "A1"), new TextValue("unrelated worksheet"));
            var cache = new PivotCacheModel
            {
                CacheId = 1, SourceType = PivotCacheSourceType.WorksheetRange,
                SourceSheetName = sheet.Name, SourceReference = "A1:C3",
            };
            cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["North", "South"]));
            cache.Fields.Add(new PivotCacheFieldModel("Date", ContainsDate: true,
                SharedItems: ["2026-01-05T00:00:00", "2026-02-02T00:00:00"], SharedItemKinds: ['d', 'd']));
            cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true, SharedItems: ["10", "30"], SharedItemKinds: ['n', 'n']));
            Session.Workbook.PivotCaches.Add(cache);
            var pivot = new PivotTableModel
            {
                Name = "PickerPivot", CacheId = cache.CacheId,
                SourceRange = new GridRange(Address(sheet, "A1"), Address(sheet, "C3")),
                TargetRange = new GridRange(Address(sheet, "E5"), Address(sheet, "G9")),
            };
            pivot.RowFields.Add(new PivotFieldModel(0));
            pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
            sheet.PivotTables.Add(pivot);
            PivotTableRefreshService.Refresh(Session.Workbook, sheet, pivot);
            Session.SelectSheet(sheet.Id);
            Session.SelectCell(pivot.TargetRange.Start);
        }
        public WorkbookSession Session => (WorkbookSession)typeof(ShippingMainWindow)
            .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
        public Border Pane
        {
            get
            {
                _window.UpdateLayout();
                var pane = (Border)typeof(ShippingMainWindow).GetField("_slicerTimelinePaneHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
                pane.IsVisible.Should().BeTrue();
                return pane;
            }
        }
        public Task? PendingOpener { get; private set; }
        public async Task<Window> OpenAsync(bool timeline)
        {
            PendingOpener = (Task)typeof(ShippingMainWindow).GetMethod(
                timeline ? "ShowInsertTimelineDialogAsync" : "ShowInsertSlicerDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, null)!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be(Prefix(timeline) + "Dialog");
            dialog.Owner.Should().BeSameAs(_window);
            PendingOpener.IsCompleted.Should().BeFalse();
            return dialog;
        }
        public async Task AwaitClosedAsync()
        {
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
        }
        public Snapshot Capture() => new(Model(Session.Workbook), Session.UndoStackDepth, Session.UndoStackVersion,
            Session.IsDirty, Session.DirtyGeneration, Session.SelectedRange);
        public void AssertUnchanged(Snapshot snapshot) => Capture().Should().Be(snapshot);
        public async Task AssertInsertionHistoryAndXlsxAsync(Snapshot before, bool timeline)
        {
            var identity = Describe(Session.Workbook, timeline);
            AssertFilter(Session.Workbook, timeline, filtered: false);
            Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
            RoundTrip(timeline, filtered: false);
            Session.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            Model(Session.Workbook).Should().Be(before.Model);
            Session.UndoStackDepth.Should().Be(before.UndoDepth);
            Session.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            Describe(Session.Workbook, timeline).Should().Be(identity);
            RoundTrip(timeline, filtered: false);
        }
        public Workbook RoundTrip(bool timeline, bool filtered)
        {
            var identity = Describe(Session.Workbook, timeline);
            using var stream = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(Session.Workbook, stream);
            stream.Length.Should().BeGreaterThan(0);
            stream.Position = 0;
            var loaded = adapter.Load(stream);
            Describe(loaded, timeline).Should().Be(identity);
            AssertFilter(loaded, timeline, filtered);
            AssertSource(loaded);
            return loaded;
        }
        public async Task AdoptReloadedAsync(Workbook loaded)
        {
            var replacement = new WorkbookSessionFactory().Create(
                new StartupWorkbookLoadResult(loaded, "Synthetic filter workbook", "Reloaded synthetic fixture", false),
                720, 1120, includeObjects: true);
            replacement.SelectSheet(loaded.Sheets.Single(sheet => sheet.Name == "PickerSource").Id);
            typeof(ShippingMainWindow).GetMethod("ReplaceSession", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, [replacement]);
            typeof(ShippingMainWindow).GetMethod("RefreshSlicerTimelinePane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, null);
            _window.UpdateLayout();
            await DrainAsync();
            Pane.IsVisible.Should().BeTrue();
        }
        public async Task ApplyFilterAsync(bool timeline)
        {
            if (timeline)
            {
                Find<TextBox>(Pane, "TimelinePaneStart_" + Name(true)).Text = "2026-01-05";
                Find<TextBox>(Pane, "TimelinePaneEnd_" + Name(true)).Text = "2026-01-31";
                await DrainAsync(); // TextChanged stores the date strings consumed by the real Apply callback.
                Click(Pane, "TimelinePaneApply_" + Name(true));
            }
            else Click(Pane, "SlicerPaneTile_" + Name(false) + "_North");
            await DrainAsync();
        }
    }

    private static void AssertSource(Workbook workbook)
    {
        var sheet = workbook.Sheets.Single(s => s.Name == "PickerSource");
        sheet.GetValue(Address(sheet, "A2")).Should().Be(new TextValue("North"));
        sheet.GetValue(Address(sheet, "A3")).Should().Be(new TextValue("South"));
        sheet.GetValue(Address(sheet, "B2")).Should().Be(DateTimeValue.FromDateTime(new DateTime(2026, 1, 5)));
        sheet.GetValue(Address(sheet, "B3")).Should().Be(DateTimeValue.FromDateTime(new DateTime(2026, 2, 2)));
        sheet.GetValue(Address(sheet, "C2")).Should().Be(new NumberValue(10));
        sheet.GetValue(Address(sheet, "C3")).Should().Be(new NumberValue(30));
        sheet.GetValue(Address(sheet, "J2")).Should().Be(new TextValue("unrelated source neighbor"));
        var unrelated = workbook.Sheets.Single(s => s.Name == "Unrelated");
        unrelated.GetValue(Address(unrelated, "A1")).Should().Be(new TextValue("unrelated worksheet"));
    }
    private static string Model(Workbook workbook) => JsonSerializer.Serialize(new
    {
        workbook.Slicers, workbook.Timelines,
        Sheets = workbook.Sheets.Select(sheet => new
        {
            sheet.Name, sheet.PivotTables,
            Cells = from row in Enumerable.Range(1, 12) from col in Enumerable.Range(1, 10)
                    let cell = sheet.GetCell((uint)row, (uint)col)
                    select cell is null ? null : new
                    {
                        cell.FormulaText, Value = JsonSerializer.Serialize(cell.Value, cell.Value.GetType()),
                        cell.StyleId, cell.QuotePrefix, cell.ArrayMode,
                    },
        }),
    });
    private sealed record Snapshot(string Model, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration, GridRange Selection);
    private sealed record ControlIdentity(string Name, string Cache, string Pivot, string Field, string Owner,
        string Anchor, string? Start, string? End);
    private static string Prefix(bool timeline) => timeline ? "InsertTimeline" : "InsertSlicer";
    private static string Name(bool timeline) => timeline ? "QA Timeline" : "QA Slicer";
    private static string Field(bool timeline) => timeline ? "Date" : "Region";
    private static CellAddress Address(Sheet sheet, string reference) => CellAddress.Parse(reference, sheet.Id);
    private static T Find<T>(Control root, string id) where T : Control => root.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    private static void Click(Control root, string id) => Find<Button>(root, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void CloseOwned(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray()) { CloseOwned(child); child.Close(); }
    }
    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}

file static class ShippingFilterPersistenceWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}
