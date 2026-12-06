extern alias ProductionAvalonia;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeX.App.Presentation.CustomViews;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;
using static FreeX.App.Avalonia.Tests.ShippingCustomViewDialogFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Shipping manager/Add callbacks, captured state, history, and the XLSX they produce.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingCustomViewDialogBehaviorTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task NewAdd_CapturesIncludeFlags_AndShowRestoresOnlyIncludedState_WithHistoryAndXlsx(
        bool includePrint, bool includeHidden) => Run(async f =>
    {
        await f.SetLiveViewAsync(alternate: false);
        var beforeSave = f.Capture();
        var manager = await f.OpenManagerAsync();
        var add = await f.OpenAddAsync();
        SetSubmission(add, "  Snapshot  ", includePrint, includeHidden);
        f.AssertUnchanged(beforeSave);
        await f.AcceptAddAsync(add);
        f.AssertRows(manager, "Snapshot");
        AssertCaptured(f.Session.Workbook, "Snapshot", includePrint, includeHidden, alternate: false);
        await f.CloseManagerAsync();
        await f.AssertHistoryAndXlsxAsync(beforeSave,
            workbook => AssertCaptured(workbook, "Snapshot", includePrint, includeHidden, alternate: false, fromXlsx: true));

        await f.SetLiveViewAsync(alternate: true);
        var beforeShow = f.Capture();
        manager = await f.OpenManagerAsync();
        f.SelectRow(manager, "Snapshot");
        Click(manager, "CustomViewsShowButton");
        await f.AwaitManagerClosedAsync();
        f.Session.ZoomPercent.Should().Be(140);
        f.Session.ViewportOrigin.Should().Be((10u, 3u));
        f.Session.ActiveCell.Should().Be(f.Address("D12"));
        f.Sheet.ShowGridlines.Should().BeFalse();
        f.Sheet.PageOrientation.Should().Be(includePrint ? WorksheetPageOrientation.Landscape : WorksheetPageOrientation.Portrait);
        f.Sheet.PageHeader.Center.Should().Be(includePrint ? "Synthetic saved header" : "Synthetic changed header");
        f.Sheet.HiddenRows.Should().Equal(includeHidden ? 3u : 6u);
        f.Sheet.HiddenCols.Should().Equal(includeHidden ? 2u : 5u);
        f.Sheet.FilterHiddenRows.Should().Equal(includeHidden ? 4u : 7u);
        f.Sheet.AutoFilter!.Reference.Should().Be(includeHidden ? "A1:B5" : "D1:E8");
        f.AssertVisibleCell("Cell_D12");
        await f.AssertHistoryAndXlsxAsync(beforeShow,
            workbook => AssertCaptured(workbook, "Snapshot", includePrint, includeHidden, alternate: false, fromXlsx: true));
    });

    [Theory]
    [InlineData("button", false)]
    [InlineData("escape", false)]
    [InlineData("close", false)]
    [InlineData("button", true)]
    public Task AddCancel_PreservesNamesCaptureFlagsCurrentViewCellsAndHistory(string route, bool existingName) => Run(async f =>
    {
        if (existingName)
        {
            await f.SetLiveViewAsync(alternate: false);
            await f.SaveThroughManagerAsync("Snapshot", includePrint: true, includeHidden: true);
            await f.CloseManagerAsync();
            await f.SetLiveViewAsync(alternate: true);
        }
        var before = f.Capture();
        var manager = await f.OpenManagerAsync();
        var add = await f.OpenAddAsync();
        SetSubmission(add, existingName ? "Snapshot" : "Discarded synthetic view", includePrint: false, includeHidden: false);
        f.AssertUnchanged(before);
        if (route == "button") Click(add, "CustomViewAddCancelButton");
        else if (route == "escape") add.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        else add.Close();
        await f.AwaitAddClosedAsync();
        f.AssertRows(manager, existingName ? ["Snapshot"] : []);
        f.AssertUnchanged(before);
        await f.CloseManagerAsync();
        f.AssertUnchanged(before);
    });

    [Theory]
    [InlineData(false, false, "Snapshot")]
    [InlineData(false, true, "snapshot")]
    [InlineData(true, false, "SNAPSHOT")]
    [InlineData(true, true, "sNaPsHoT")]
    public Task AddExistingName_RecapturesChangedViewAndFlags_InPlaceWithUndoRedoAndXlsx(
        bool includePrint, bool includeHidden, string submittedName) => Run(async f =>
    {
        await f.SetLiveViewAsync(alternate: false);
        await f.SaveThroughManagerAsync("Snapshot", includePrint: true, includeHidden: true);
        await f.CloseManagerAsync();
        await f.SetLiveViewAsync(alternate: true);
        var before = f.Capture();
        var manager = await f.OpenManagerAsync();
        var add = await f.OpenAddAsync();
        SetSubmission(add, submittedName, includePrint, includeHidden);
        // The portable *new-name* policy remains strict. The shipping capture route must
        // explicitly support the replace-by-name submission that WPF passes to Save.
        CustomViewsPlanner.ValidateName(f.Session.Workbook, submittedName).Error
            .Should().Be(CustomViewsPlanner.NameError.Duplicate);
        f.AssertUnchanged(before);
        Find<Button>(add, "CustomViewAddOkButton").IsEnabled.Should().BeTrue(
            "WPF Add submits an existing name to SaveCustomViewCommand to re-capture it");
        await f.AcceptAddAsync(add);
        f.AssertRows(manager, submittedName);
        AssertCaptured(f.Session.Workbook, submittedName, includePrint, includeHidden, alternate: true);
        await f.CloseManagerAsync();
        await f.AssertHistoryAndXlsxAsync(before,
            workbook => AssertCaptured(workbook, submittedName, includePrint, includeHidden, alternate: true, fromXlsx: true));
    });

    [Fact]
    public Task AddExistingName_UnchangedRecapture_IsNoOpAndKeepsAnUnrelatedRedo() => Run(async f =>
    {
        await f.SetLiveViewAsync(alternate: false);
        await f.SaveThroughManagerAsync("Snapshot", includePrint: true, includeHidden: true);
        await f.CloseManagerAsync();
        var originalStyle = f.Sheet.GetCell(f.Address("D12"))!.StyleId;
        f.Session.SetSelectedRangeBold(true).Success.Should().BeTrue();
        await f.HistoryAsync(redo: false);
        f.Session.CanRedo.Should().BeTrue();
        f.Sheet.GetCell(f.Address("D12"))!.StyleId.Should().Be(originalStyle);
        var before = f.Capture();
        var redoHistory = JsonSerializer.Serialize(f.Session.GetRedoHistory(10));
        var manager = await f.OpenManagerAsync();
        var add = await f.OpenAddAsync();
        SetSubmission(add, "Snapshot", includePrint: true, includeHidden: true);
        Find<Button>(add, "CustomViewAddOkButton").IsEnabled.Should().BeTrue(
            "an unchanged WPF re-capture reaches the command's content-based no-op check");
        await f.AcceptAddAsync(add);
        f.AssertRows(manager, "Snapshot");
        await f.CloseManagerAsync();
        f.AssertUnchanged(before);
        f.Session.CanRedo.Should().BeTrue();
        JsonSerializer.Serialize(f.Session.GetRedoHistory(10)).Should().Be(redoHistory);
        await f.HistoryAsync(redo: true);
        f.Session.Workbook.GetStyle(f.Sheet.GetCell(f.Address("D12"))!.StyleId).Bold.Should().BeTrue();
        AssertCaptured(f.Session.Workbook, "Snapshot", includePrint: true, includeHidden: true, alternate: false);
        f.AssertXlsxReload(workbook => AssertCaptured(workbook, "Snapshot", includePrint: true, includeHidden: true, alternate: false, fromXlsx: true));
    });

    [Fact]
    public Task DeleteSelectedView_UsesActualManagerButton_AndActualUndoRedoRestoresItsPosition() => Run(async f =>
    {
        await f.SetLiveViewAsync(alternate: false);
        await f.SaveThroughManagerAsync("First synthetic view", includePrint: true, includeHidden: false);
        await f.CloseManagerAsync();
        await f.SaveThroughManagerAsync("Second synthetic view", includePrint: false, includeHidden: true);
        await f.CloseManagerAsync();
        var before = f.Capture();
        var manager = await f.OpenManagerAsync();
        f.SelectRow(manager, "First synthetic view");
        Click(manager, "CustomViewsDeleteButton");
        await DrainAsync();
        manager.IsVisible.Should().BeTrue();
        f.AssertRows(manager, "Second synthetic view");
        f.Session.Workbook.CustomViews.Select(view => view.Name).Should().Equal("Second synthetic view");
        await f.CloseManagerAsync();
        await f.AssertHistoryAndXlsxAsync(before,
            workbook => workbook.CustomViews.Select(view => view.Name).Should().Equal("Second synthetic view"));
        await f.HistoryAsync(redo: false);
        f.Session.Workbook.CustomViews.Select(view => view.Name).Should().Equal("First synthetic view", "Second synthetic view");
        manager = await f.OpenManagerAsync();
        f.AssertRows(manager, "First synthetic view", "Second synthetic view");
        await f.CloseManagerAsync();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NewName_BlankAndOverlengthGuardsRemainStrict_WhenTheCaptureRouteSupportsExistingNames(bool overlength) => Run(async f =>
    {
        var before = f.Capture();
        await f.OpenManagerAsync();
        var add = await f.OpenAddAsync();
        Find<TextBox>(add, "CustomViewNameBox").Text = overlength ? new string('x', CustomViewsPlanner.MaxNameLength + 1) : "   ";
        await DrainAsync();
        Find<Button>(add, "CustomViewAddOkButton").IsEnabled.Should().BeFalse();
        var warning = Find<TextBlock>(add, "CustomViewAddWarningText");
        warning.IsVisible.Should().BeTrue();
        warning.Text.Should().Be(UiText.Get(overlength ? "CustomViews_NameTooLong" : "CustomViews_NameBlank"));
        f.AssertUnchanged(before);
        Click(add, "CustomViewAddCancelButton");
        await f.AwaitAddClosedAsync();
        await f.CloseManagerAsync();
        f.AssertUnchanged(before);
    });

    private static void SetSubmission(Window add, string name, bool includePrint, bool includeHidden)
    {
        Find<TextBox>(add, "CustomViewNameBox").Text = name;
        Find<CheckBox>(add, "CustomViewPrintSettingsCheckBox").IsChecked = includePrint;
        Find<CheckBox>(add, "CustomViewHiddenFilterCheckBox").IsChecked = includeHidden;
    }

    private static void AssertCaptured(Workbook workbook, string name, bool includePrint, bool includeHidden, bool alternate, bool fromXlsx = false)
    {
        var view = workbook.CustomViews.Should().ContainSingle().Which;
        view.Name.Should().Be(name);
        view.IncludePrintSettings.Should().Be(includePrint);
        view.IncludeHiddenRowsColumnsAndFilterSettings.Should().Be(includeHidden);
        view.Sheets.Should().HaveCount(workbook.Sheets.Count);
        view.ActiveSheetIndex.Should().Be(workbook.Sheets.ToList().FindIndex(sheet => sheet.Name == "CustomViewsSynthetic"));
        var state = view.Sheets.Single(sheet => sheet.SheetName == "CustomViewsSynthetic");
        state.ZoomPercent.Should().Be(alternate ? 80 : 140);
        state.ShowGridlines.Should().Be(alternate);
        state.ActiveRow.Should().Be(alternate ? 35u : 12u);
        state.ActiveCol.Should().Be(alternate ? 11u : 4u);
        state.ViewTopRow.Should().Be(alternate ? 30u : 10u);
        state.ViewLeftCol.Should().Be(alternate ? 9u : 3u);
        if (includePrint)
        {
            state.PageOrientation.Should().Be(alternate ? WorksheetPageOrientation.Portrait : WorksheetPageOrientation.Landscape);
            state.PrintSettings!.PageHeader.Center.Should().Be(alternate ? "Synthetic changed header" : "Synthetic saved header");
            var area = state.PrintAreas.Should().ContainSingle().Which;
            (area.Start.Row, area.Start.Col, area.End.Row, area.End.Col).Should()
                .Be(alternate ? (1u, 6u, 10u, 8u) : (1u, 1u, 8u, 3u));
        }
        else
        {
            state.PageOrientation.Should().BeNull();
            state.PrintAreas.Should().BeNull();
            state.PrintSettings.Should().BeNull();
        }
        if (includeHidden)
            state.AutoFilter!.Reference.Should().Be(alternate ? "D1:E8" : "A1:B5");
        else
            state.AutoFilter.Should().BeNull();

        // Both hosts share the XLSX mapper. Its CT_CustomSheetView intentionally does
        // not persist saved HiddenRows/HiddenCols/FilterHiddenRows lists. Keep strict
        // live capture/apply/history assertions, and test persisted flags/filter/print
        // and base view state above without inventing a macOS-only XLSX capability.
        if (!fromXlsx)
        {
            if (includeHidden)
            {
                state.HiddenRows.Should().Equal(alternate ? 6u : 3u);
                state.HiddenCols.Should().Equal(alternate ? 5u : 2u);
                state.FilterHiddenRows.Should().Equal(alternate ? 7u : 4u);
            }
            else
            {
                state.HiddenRows.Should().BeNull();
                state.HiddenCols.Should().BeNull();
                state.FilterHiddenRows.Should().BeNull();
            }
        }
    }
}

internal sealed class ShippingCustomViewDialogFixture
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
    private readonly ShippingMainWindow _window;
    private Task? _managerOpener;

    private ShippingCustomViewDialogFixture(ShippingMainWindow window)
    {
        _window = window;
        Session = (WorkbookSession)typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        Sheet = Session.Workbook.AddSheet("CustomViewsSynthetic");
        Sheet.SetCell(Address("D12"), new NumberValue(42));
        Sheet.SetCell(Address("J10"), new TextValue("untouched synthetic cell"));
        var other = Session.Workbook.AddSheet("UntouchedSynthetic");
        other.SetCell(CellAddress.Parse("A1", other.Id), new TextValue("unrelated synthetic sheet"));
        // Shared Core Apply/Undo snapshots materialize absent A1/origin coordinates as 1.
        // Establish that same semantic fixture state before strict model/history captures.
        foreach (var sheet in Session.Workbook.Sheets)
        {
            sheet.ActiveRow ??= 1;
            sheet.ActiveCol ??= 1;
            sheet.ViewTopRow ??= 1;
            sheet.ViewLeftCol ??= 1;
        }
        Session.SelectSheet(Sheet.Id);
        Session.SelectCell(Address("D12"));
        Session.MarkSavedFromHost();
    }

    internal WorkbookSession Session { get; }
    internal Sheet Sheet { get; }
    internal CellAddress Address(string a1) => CellAddress.Parse(a1, Sheet.Id);

    internal static Task Run(Func<ShippingCustomViewDialogFixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-shipping-custom-views-");
        var oldProduct = AppProduct.Current;
        var oldOptions = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var oldColors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        var oldCulture = CultureInfo.CurrentCulture;
        var oldUiCulture = CultureInfo.CurrentUICulture;
        ShippingMainWindow? window = null;
        ShippingCustomViewDialogFixture? fixture = null;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", throwOnError: true)!
                .GetMethod("Install", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, null);
            window = new ShippingMainWindow([]);
            window.Show();
            Layout(window);
            await DrainAsync();
            fixture = new ShippingCustomViewDialogFixture(window);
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
                        CloseChildren(window);
                        await DrainAsync();
                        if (fixture?._managerOpener is { } pending) await pending.WaitAsync(TimeSpan.FromSeconds(5));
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
                AppProduct.Current = oldProduct;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, oldOptions);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, oldColors);
                CultureInfo.CurrentCulture = oldCulture;
                CultureInfo.CurrentUICulture = oldUiCulture;
            }
        }
        return true;
    }, CancellationToken.None);

    internal async Task SetLiveViewAsync(bool alternate)
    {
        Session.SelectCell(Address(alternate ? "K35" : "D12"));
        Session.SetZoomPercent(alternate ? 80 : 140).Success.Should().BeTrue();
        Session.SetShowGridlines(alternate).Success.Should().BeTrue();
        Session.SetViewportOrigin(alternate ? 30u : 10u, alternate ? 9u : 3u);
        Sheet.PageOrientation = alternate ? WorksheetPageOrientation.Portrait : WorksheetPageOrientation.Landscape;
        Sheet.PageHeader = new("", alternate ? "Synthetic changed header" : "Synthetic saved header", "");
        var area = alternate ? ("F1", "H10") : ("A1", "C8");
        Sheet.SetPrintAreas([new GridRange(Address(area.Item1), Address(area.Item2))]);
        Sheet.HiddenRows.Clear(); Sheet.HiddenRows.Add(alternate ? 6u : 3u);
        Sheet.HiddenCols.Clear(); Sheet.HiddenCols.Add(alternate ? 5u : 2u);
        Sheet.FilterHiddenRows.Clear(); Sheet.FilterHiddenRows.Add(alternate ? 7u : 4u);
        Sheet.AutoFilter = new WorksheetAutoFilterModel(alternate ? "D1:E8" : "A1:B5", null);
        await DrainAsync();
    }

    internal async Task<Window> OpenManagerAsync()
    {
        if (_managerOpener is { } previous) previous.IsCompleted.Should().BeTrue();
        _managerOpener = (Task)typeof(ShippingMainWindow).GetMethod("OpenCustomViewsDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_window, null)!;
        await DrainAsync();
        var manager = Dialog("CustomViewsDialog");
        Layout(manager);
        await DrainAsync();
        return manager;
    }

    internal async Task<Window> OpenAddAsync()
    {
        Click(Dialog("CustomViewsDialog"), "CustomViewsAddButton");
        await DrainAsync();
        var add = Dialog("CustomViewAddDialog");
        Layout(add);
        await DrainAsync();
        return add;
    }

    internal async Task SaveThroughManagerAsync(string name, bool includePrint, bool includeHidden)
    {
        await OpenManagerAsync();
        var add = await OpenAddAsync();
        Find<TextBox>(add, "CustomViewNameBox").Text = name;
        Find<CheckBox>(add, "CustomViewPrintSettingsCheckBox").IsChecked = includePrint;
        Find<CheckBox>(add, "CustomViewHiddenFilterCheckBox").IsChecked = includeHidden;
        await AcceptAddAsync(add);
    }

    internal async Task AcceptAddAsync(Window add)
    {
        Click(add, "CustomViewAddOkButton");
        await AwaitAddClosedAsync();
    }

    internal async Task AwaitAddClosedAsync()
    {
        await DrainAsync();
        Dialogs(_window).Should().NotContain(window => AutomationProperties.GetAutomationId(window) == "CustomViewAddDialog",
            "the real Add accept/cancel callback must close naturally");
        Dialog("CustomViewsDialog").IsVisible.Should().BeTrue();
        _managerOpener!.IsCompleted.Should().BeFalse();
    }

    internal async Task CloseManagerAsync()
    {
        Click(Dialog("CustomViewsDialog"), "CustomViewsCloseButton");
        await AwaitManagerClosedAsync();
    }

    internal async Task AwaitManagerClosedAsync()
    {
        await DrainAsync();
        _window.OwnedWindows.Should().BeEmpty();
        await _managerOpener!.WaitAsync(TimeSpan.FromSeconds(5));
        await DrainAsync();
    }

    internal void AssertRows(Window manager, params string[] names) => RowNames(manager).Should().Equal(names);
    internal void SelectRow(Window manager, string name)
    {
        var list = Find<ListBox>(manager, "CustomViewsList");
        list.SelectedIndex = Array.IndexOf(RowNames(manager), name);
        list.SelectedIndex.Should().BeGreaterThanOrEqualTo(0);
    }

    private static string[] RowNames(Window manager) => Find<ListBox>(manager, "CustomViewsList").Items.Cast<Control>()
        .Select(row => row.GetVisualDescendants().OfType<TextBlock>().First().Text!).ToArray();

    internal async Task HistoryAsync(bool redo)
    {
        var button = (Button)typeof(ShippingMainWindow).GetField(redo ? "_redoButton" : "_undoButton", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
        button.IsEnabled.Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
    }

    internal async Task AssertHistoryAndXlsxAsync(Snapshot before, Action<Workbook> assertReload)
    {
        var accepted = ModelSignature();
        Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        Session.IsDirty.Should().BeTrue();
        AssertXlsxReload(assertReload);
        await HistoryAsync(redo: false);
        ModelSignature().Should().Be(before.Model);
        Session.UndoStackDepth.Should().Be(before.UndoDepth);
        await HistoryAsync(redo: true);
        ModelSignature().Should().Be(accepted);
        AssertXlsxReload(assertReload);
    }

    internal void AssertXlsxReload(Action<Workbook> assertWorkbook)
    {
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(Session.Workbook, stream);
        stream.Length.Should().BeGreaterThan(0);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        assertWorkbook(loaded);
        foreach (var original in Session.Workbook.Sheets)
        {
            var restored = loaded.Sheets.Single(sheet => sheet.Name == original.Name);
            foreach (var (address, cell) in original.EnumerateCells())
            {
                var reloaded = restored.GetCell(new CellAddress(restored.Id, address.Row, address.Col));
                reloaded.Should().NotBeNull();
                reloaded!.Value.Should().Be(cell.Value);
                reloaded.FormulaText.Should().Be(cell.FormulaText);
                loaded.GetStyle(reloaded.StyleId).Should().BeEquivalentTo(Session.Workbook.GetStyle(cell.StyleId));
            }
        }
    }

    internal Snapshot Capture() => new(ModelSignature(), Session.UndoStackDepth, Session.UndoStackVersion,
        Session.CanRedo, Session.IsDirty, Session.DirtyGeneration);

    internal void AssertUnchanged(Snapshot snapshot)
    {
        ModelSignature().Should().Be(snapshot.Model);
        Session.UndoStackDepth.Should().Be(snapshot.UndoDepth);
        Session.UndoStackVersion.Should().Be(snapshot.UndoVersion);
        Session.CanRedo.Should().Be(snapshot.CanRedo);
        Session.IsDirty.Should().Be(snapshot.IsDirty);
        Session.DirtyGeneration.Should().Be(snapshot.DirtyGeneration);
    }

    private string ModelSignature() => JsonSerializer.Serialize(new
    {
        Session.Workbook.CustomViews, Session.Workbook.ActiveSheetIndex, Session.ActiveCell, Session.SelectedRange,
        Sheets = Session.Workbook.Sheets.Select(sheet => new
        {
            sheet.Name, sheet.ZoomPercent, sheet.ShowGridlines, sheet.ActiveRow, sheet.ActiveCol,
            sheet.ViewTopRow, sheet.ViewLeftCol, sheet.PageOrientation, sheet.PageHeader,
            PrintAreas = sheet.PrintAreas.Select(area => new { area.Start.Row, area.Start.Col, EndRow = area.End.Row, EndCol = area.End.Col }),
            HiddenRows = sheet.HiddenRows.Order(), HiddenCols = sheet.HiddenCols.Order(), FilterHiddenRows = sheet.FilterHiddenRows.Order(),
            sheet.AutoFilter,
            Cells = sheet.EnumerateCells().OrderBy(item => item.Address.Row).ThenBy(item => item.Address.Col).Select(item => new
            {
                item.Address.Row, item.Address.Col, item.Cell.FormulaText, item.Cell.StyleId,
                Value = JsonSerializer.Serialize(item.Cell.Value, item.Cell.Value.GetType()),
            }),
        }),
    });

    internal void AssertVisibleCell(string id) => _window.GetVisualDescendants().OfType<Control>()
        .Should().Contain(control => AutomationProperties.GetAutomationId(control) == id && control.IsVisible);

    private Window Dialog(string id) => Dialogs(_window).Single(window => AutomationProperties.GetAutomationId(window) == id);
    private static IEnumerable<Window> Dialogs(Window owner) => owner.OwnedWindows.SelectMany(child => new[] { child }.Concat(Dialogs(child)));
    private static void CloseChildren(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray()) { CloseChildren(child); child.Close(); }
    }

    private static void Layout(Window window)
    {
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        window.UpdateLayout();
    }

    internal static T Find<T>(Window root, string id) where T : Control => root.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    internal static void Click(Window root, string id)
    {
        var button = Find<Button>(root, id);
        button.IsEnabled.Should().BeTrue("the real UI must permit this action before raising its callback");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    internal sealed record Snapshot(string Model, int UndoDepth, long UndoVersion, bool CanRedo, bool IsDirty, int DirtyGeneration);
}

file static class ShippingCustomViewWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}
