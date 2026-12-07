extern alias ProductionAvalonia;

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
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Drives the shipping fx/picker/arguments controls; no copied dialog or insertion implementation.</summary>
internal sealed class ShippingFunctionArgumentsEditBoundaryFixture
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
    private readonly ShippingMainWindow _window;

    private ShippingFunctionArgumentsEditBoundaryFixture(ShippingMainWindow window)
    {
        _window = window;
        Session = (WorkbookSession)typeof(ShippingMainWindow)
            .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        Sheet = Session.Workbook.AddSheet("FunctionSynthetic");
        Sheet.SetCell(Address("A1"), new NumberValue(11));
        Sheet.SetCell(Address("B1"), new NumberValue(2));
        Sheet.SetCell(Address("C1"), new NumberValue(3));
        Sheet.SetCell(Address("J10"), new TextValue("untouched synthetic cell"));
        Session.SelectSheet(Sheet.Id);
        Session.SelectCell(Address("A1"));
        Session.RecalculateWorkbook();
        Session.MarkSavedFromHost();
        typeof(ShippingMainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [UiText.Get("MainLoc_Ready")]);
    }

    internal WorkbookSession Session { get; }
    internal Sheet Sheet { get; }
    internal CellAddress Address(string a1) => CellAddress.Parse(a1, Sheet.Id);
    internal TextBox FormulaBox => Find<TextBox>(_window, "FormulaBox");

    internal static Task Run(
        Func<ShippingFunctionArgumentsEditBoundaryFixture, Task> test,
        string culture,
        Func<IDisposable>? configureServices = null,
        Free.Shared.AppServices.Printing.IPlatformPrintService? printService = null) =>
        Headless.Dispatch(async () =>
        {
            using var serviceScope = configureServices?.Invoke();
            using var directory = new TestTemporaryDirectory("freex-shipping-function-boundary-");
            var oldProduct = AppProduct.Current;
            var oldOptions = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
            var oldColors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
            var oldCulture = CultureInfo.CurrentCulture;
            var oldUiCulture = CultureInfo.CurrentUICulture;
            ShippingMainWindow? window = null;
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
                if (printService is null)
                    window = new ShippingMainWindow([]);
                else
                {
                    var assembly = typeof(ShippingMainWindow).Assembly;
                    var share = assembly.GetType("FreeX.App.Avalonia.WorkbookShareSheetServiceFactory", true)!
                        .GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, ["Synthetic Share"]);
                    var access = assembly.GetType("FreeX.App.Avalonia.WorkbookFileAccessServiceFactory", true)!
                        .GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [null]);
                    var constructor = typeof(ShippingMainWindow).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
                        .Single(candidate => candidate.GetParameters().Length == 5 &&
                            candidate.GetParameters()[3].ParameterType == typeof(Free.Shared.AppServices.Printing.IPlatformPrintService));
                    window = (ShippingMainWindow)constructor.Invoke([Array.Empty<string>(), share, access, printService, null]);
                }
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                await DrainAsync();
                await test(new ShippingFunctionArgumentsEditBoundaryFixture(window));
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
                            window.OwnedWindows.Should().BeEmpty();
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

    internal async Task BeginPendingAsync(string text)
    {
        FormulaBox.Focus().Should().BeTrue();
        FormulaBox.Text = text;
        FormulaBox.CaretIndex = Math.Min(3, text.Length);
        FormulaBox.SelectionStart = FormulaBox.CaretIndex;
        FormulaBox.SelectionEnd = FormulaBox.CaretIndex;
        await DrainAsync();
        Session.FormulaEditAddress.Should().Be(Address("A1"));
    }

    internal async Task<Window> OpenPickerAsync()
    {
        // Actual visible fx control invokes InsertFunction -> RunGuarded -> full production opener.
        Click(_window, "FormulaBarFxButton");
        await DrainAsync();
        return Dialog("InsertFunctionDialog");
    }

    internal async Task<Window> ChooseSumAsync(Window picker)
    {
        Find<TextBox>(picker, "InsertFunctionSearchBox").Text = "SUM";
        await DrainAsync();
        var list = Find<ListBox>(picker, "InsertFunctionListBox");
        list.Items.Cast<string>().Should().Contain("SUM");
        list.SelectedItem = "SUM";
        Click(picker, "InsertFunctionOkButton");
        await DrainAsync();
        return Dialog("FunctionArgumentsDialog");
    }

    internal Window Dialog(string id)
    {
        var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
        AutomationProperties.GetAutomationId(dialog).Should().Be(id);
        dialog.Owner.Should().BeSameAs(_window);
        return dialog;
    }

    internal async Task AssertClosedAsync()
    {
        await DrainAsync();
        _window.OwnedWindows.Should().BeEmpty("accept/cancel must complete the real shipping route naturally");
    }

    internal Snapshot Capture() => new(ModelSignature(), Session.UndoStackDepth, Session.UndoStackVersion,
        Session.IsDirty, Session.DirtyGeneration);

    internal string ModelSignature() => JsonSerializer.Serialize(Session.Workbook.Sheets.Select(sheet => new
    {
        sheet.Name,
        Cells = sheet.EnumerateCells().OrderBy(item => item.Address.Row).ThenBy(item => item.Address.Col)
            .Select(item => new { item.Address.Row, item.Address.Col, item.Cell.FormulaText, item.Cell.StyleId,
                Value = JsonSerializer.Serialize(item.Cell.Value, item.Cell.Value.GetType()) }),
    }));

    internal void AssertModelUnchanged(Snapshot snapshot)
    {
        ModelSignature().Should().Be(snapshot.Model);
        Session.UndoStackDepth.Should().Be(snapshot.UndoDepth);
        Session.UndoStackVersion.Should().Be(snapshot.UndoVersion);
        Session.IsDirty.Should().Be(snapshot.IsDirty);
        Session.DirtyGeneration.Should().Be(snapshot.DirtyGeneration);
    }

    internal void AssertStaged(Snapshot before)
    {
        AssertModelUnchanged(before);
        Session.FormulaEditAddress.Should().Be(Address("A1"));
        FormulaBox.Text.Should().Be("=SUM(B1, C1)");
    }

    internal async Task EditKeyAsync(Key key)
    {
        FormulaBox.Focus().Should().BeTrue();
        FormulaBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        await DrainAsync();
    }

    internal void AssertCommittedAndReloaded(Snapshot before)
    {
        Sheet.GetCell(Address("A1"))!.FormulaText.Should().Be("SUM(B1, C1)");
        Sheet.GetValue(Address("A1")).Should().Be(new NumberValue(5));
        Sheet.GetValue(Address("J10")).Should().Be(new TextValue("untouched synthetic cell"));
        Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        Session.IsDirty.Should().BeTrue();
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(Session.Workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var sheet = loaded.Sheets.Single(sheet => sheet.Name == Sheet.Name);
        var a1 = CellAddress.Parse("A1", sheet.Id);
        sheet.GetCell(a1)!.FormulaText.Should().Be("SUM(B1, C1)");
        sheet.GetValue(a1).Should().Be(new NumberValue(5));
        foreach (var (address, cell) in Sheet.EnumerateCells())
        {
            var reloaded = sheet.GetCell(new CellAddress(sheet.Id, address.Row, address.Col));
            reloaded.Should().NotBeNull();
            loaded.GetStyle(reloaded!.StyleId).Should().BeEquivalentTo(Session.Workbook.GetStyle(cell.StyleId));
        }
    }

    internal static T Find<T>(Control root, string id) where T : Control => root.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    internal static void Click(Control root, string id)
    {
        var button = Find<Button>(root, id);
        button.IsEnabled.Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    internal static void Escape(Window dialog) => dialog.RaiseEvent(new KeyEventArgs
        { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
    internal static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        Dispatcher.UIThread.RunJobs();
    }
    private static void CloseChildren(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            CloseChildren(child);
            child.Close();
        }
    }
    internal sealed record Snapshot(string Model, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration);
}

file static class ShippingFunctionArgumentsWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
