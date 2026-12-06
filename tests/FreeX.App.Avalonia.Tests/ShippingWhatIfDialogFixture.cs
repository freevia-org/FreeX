extern alias ProductionAvalonia;

using System.Globalization;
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
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Isolated headless host for the shipping what-if dialogs, not a copied dialog builder.</summary>
internal sealed class ShippingWhatIfDialogFixture
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
    private readonly ShippingMainWindow _window;

    private ShippingWhatIfDialogFixture(ShippingMainWindow window)
    {
        _window = window;
        Session = (WorkbookSession)typeof(ShippingMainWindow)
            .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        Sheet = Session.Workbook.AddSheet("WhatIfSynthetic");
        Sheet.SetCell(Address("B1"), new NumberValue(1));
        Sheet.SetFormula(Address("A1"), "B1*2");
        Sheet.SetCell(Address("G1"), new NumberValue(1));
        Sheet.SetFormula(Address("C2"), "G1*2");
        Sheet.SetCell(Address("B3"), new NumberValue(2));
        Sheet.SetCell(Address("B4"), new NumberValue(3));
        Sheet.SetCell(Address("J10"), new TextValue("untouched synthetic cell"));
        var other = Session.Workbook.AddSheet("UntouchedSynthetic");
        other.SetCell(CellAddress.Parse("A1", other.Id), new TextValue("unrelated sheet"));
        Session.SelectSheet(Sheet.Id);
        Session.SelectCell(Address("A1"));
        Session.RecalculateWorkbook();
        Session.MarkSavedFromHost();
    }

    internal WorkbookSession Session { get; }
    internal Sheet Sheet { get; }
    internal Task? PendingOpener { get; private set; }
    internal CellAddress Address(string a1) => CellAddress.Parse(a1, Sheet.Id);
    internal GridRange Range(string start, string end) => new(Address(start), Address(end));

    internal static Task Run(Func<ShippingWhatIfDialogFixture, Task> test, string culture = "en-US") =>
        Headless.Dispatch(async () =>
        {
            using var directory = new TestTemporaryDirectory("freex-shipping-whatif-");
            var oldProduct = AppProduct.Current;
            var oldOptions = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
            var oldColors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
            var oldCulture = CultureInfo.CurrentCulture;
            var oldUiCulture = CultureInfo.CurrentUICulture;
            ShippingMainWindow? window = null;
            ShippingWhatIfDialogFixture? fixture = null;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                var profile = Path.Combine(directory.Path, "profile");
                AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
                RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
                AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
                RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));
                typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", throwOnError: true)!
                    .GetMethod("Install", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, null);
                window = new ShippingMainWindow([]);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                await DrainAsync();
                CultureInfo.CurrentCulture.Name.Should().Be(culture);
                CultureInfo.CurrentUICulture.Name.Should().Be(culture);
                fixture = new ShippingWhatIfDialogFixture(window);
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
                            if (fixture?.PendingOpener is { } pending)
                                await pending.WaitAsync(TimeSpan.FromSeconds(5));
                        }
                        finally
                        {
                            window.AllowCloseWithoutDirtyPromptForParityCapture();
                            window.Close();
                            await DrainAsync();
                            var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                            ((System.Collections.IEnumerable)registry.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!)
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

    internal async Task<Window> OpenAsync(string family)
    {
        if (PendingOpener is { } prior) prior.IsCompleted.Should().BeTrue();
        var name = family switch
        {
            "goal" => "ShowGoalSeekDialogAsync", "table" => "ShowDataTableDialogAsync",
            "scenario" => "ShowScenarioManagerDialogAsync", _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
        PendingOpener = (Task)typeof(ShippingMainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_window, null)!;
        await DrainAsync();
        return CurrentDialog(family switch
        {
            "goal" => "GoalSeekCompactDialog", "table" => "DataTableCompactDialog", _ => "ScenarioManagerCompactDialog",
        });
    }

    internal Window CurrentDialog(string id)
    {
        var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
        AutomationProperties.GetAutomationId(dialog).Should().Be(id);
        dialog.Owner.Should().BeSameAs(_window);
        PendingOpener!.IsCompleted.Should().BeFalse();
        return dialog;
    }

    internal async Task AwaitClosedAsync()
    {
        await DrainAsync();
        _window.OwnedWindows.Should().BeEmpty("the actual accept/cancel path must close naturally");
        await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
        await DrainAsync();
    }

    internal Snapshot Capture() => new(ModelSignature(), Session.UndoStackDepth, Session.UndoStackVersion,
        Session.IsDirty, Session.DirtyGeneration, Session.SelectedRange);

    internal string ModelSignature() => JsonSerializer.Serialize(new
    {
        Sheets = Session.Workbook.Sheets.Select(sheet => new
        {
            sheet.Name,
            Cells = sheet.EnumerateCells().OrderBy(item => item.Address.Row).ThenBy(item => item.Address.Col)
                .Select(item => new
                {
                    item.Address.Row, item.Address.Col, item.Cell.FormulaText, item.Cell.StyleId,
                    Value = JsonSerializer.Serialize(item.Cell.Value, item.Cell.Value.GetType()),
                }),
        }),
        Session.Workbook.Scenarios,
    });

    internal void AssertUnchanged(Snapshot snapshot)
    {
        ModelSignature().Should().Be(snapshot.Model);
        Session.UndoStackDepth.Should().Be(snapshot.UndoDepth);
        Session.UndoStackVersion.Should().Be(snapshot.UndoVersion);
        Session.IsDirty.Should().Be(snapshot.IsDirty);
        Session.DirtyGeneration.Should().Be(snapshot.DirtyGeneration);
        Session.SelectedRange.Should().Be(snapshot.Selection);
        AssertUntouched();
    }

    internal void AssertUntouched()
    {
        Sheet.GetValue(Address("J10")).Should().Be(new TextValue("untouched synthetic cell"));
        var other = Session.Workbook.Sheets.Single(sheet => sheet.Name == "UntouchedSynthetic");
        other.GetValue(CellAddress.Parse("A1", other.Id)).Should().Be(new TextValue("unrelated sheet"));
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
        // XLSX rebuilds the style table (including default ID 0 -> 1). Compare resolved
        // style content here; the live model/history signature above keeps exact IDs.
        foreach (var originalSheet in Session.Workbook.Sheets)
        {
            var reloadedSheet = loaded.Sheets.Single(sheet => sheet.Name == originalSheet.Name);
            foreach (var (address, cell) in originalSheet.EnumerateCells())
            {
                var reloadedCell = reloadedSheet.GetCell(new CellAddress(reloadedSheet.Id, address.Row, address.Col));
                reloadedCell.Should().NotBeNull();
                loaded.GetStyle(reloadedCell!.StyleId).Should().BeEquivalentTo(Session.Workbook.GetStyle(cell.StyleId));
            }
        }
        var other = loaded.Sheets.Single(sheet => sheet.Name == "UntouchedSynthetic");
        other.GetValue(CellAddress.Parse("A1", other.Id)).Should().Be(new TextValue("unrelated sheet"));
    }

    internal async Task AssertUndoRedoAsync(Snapshot before, Action assertAccepted, Action<Workbook> assertReload)
    {
        assertAccepted();
        AssertUntouched();
        Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        Session.IsDirty.Should().BeTrue();
        var accepted = ModelSignature();
        AssertXlsxReload(assertReload);
        Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        ModelSignature().Should().Be(before.Model);
        Session.UndoStackDepth.Should().Be(before.UndoDepth);
        Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        ModelSignature().Should().Be(accepted);
        assertAccepted();
        AssertUntouched();
        AssertXlsxReload(assertReload);
    }

    internal static async Task AssertWarningAsync(Window dialog, TextBox invalid, string expectedMessage)
    {
        await DrainAsync();
        dialog.IsVisible.Should().BeTrue();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        warning.MessageButtons.Should().Be(UserMessageButtons.Ok);
        warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).Should().Contain(expectedMessage);
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        dialog.OwnedWindows.Should().BeEmpty();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(invalid);
        invalid.SelectionStart.Should().Be(0);
        invalid.SelectionEnd.Should().Be(invalid.Text!.Length);
    }

    internal static T Find<T>(Window root, string id) where T : Control => root.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    internal static void Click(Window root, string id) => Find<Button>(root, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void CloseChildren(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray()) { CloseChildren(child); child.Close(); }
    }
    internal static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
    internal sealed record Snapshot(string Model, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration, GridRange Selection);
}

file static class ShippingWhatIfWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
