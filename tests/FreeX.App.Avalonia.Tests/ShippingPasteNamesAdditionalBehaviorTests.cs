extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingPasteNamesAdditionalBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task PasteList_StartsAtActiveCellWithinSelection_AndCanBeUndone() => Run(async f =>
    {
        var topLeft = new CellAddress(f.Sheet.Id, 3, 3);
        var range = new GridRange(topLeft, f.Target);
        f.Session.SelectRanges(range, [range], f.Target);
        var dialog = await f.OpenAsync();
        Click(dialog, "PasteNamesPasteListButton");
        await f.AwaitClosedAsync();

        f.Sheet.GetCell(topLeft).Should().BeNull();
        f.Sheet.GetValue(f.Target).Should().Be(new TextValue("Revenue"));
        f.Session.ActiveCell.Should().Be(f.Target);
        f.Session.SelectedRange.Should().Be(range);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        f.Sheet.GetValue(f.Target).Should().Be(new NumberValue(77));
        f.Session.ActiveCell.Should().Be(f.Target);
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        f.Sheet.GetValue(f.Target).Should().Be(new TextValue("Revenue"));
    });

    [Theory]
    [InlineData("=+2")]
    [InlineData("=SUM(")]
    public Task PasteList_WithAPendingFormula_DoesNotCommitItBeforeWritingTheAcceptedBlock(string pendingText) => Run(async f =>
    {
        typeof(ShippingMainWindow).GetMethod("BeginFormulaEdit", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, [f.Target, pendingText]);
        await DrainAsync();
        var before = f.Capture();
        var referenceCell = new CellAddress(f.Sheet.Id, 4, 5);
        f.Sheet.GetCell(referenceCell).Should().BeNull();
        var dialog = await f.OpenAsync();
        f.Capture().Should().Be(before);
        Click(dialog, "PasteNamesPasteListButton");
        await f.AwaitClosedAsync();

        f.Sheet.GetValue(f.Target).Should().Be(new TextValue("Revenue"));
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        f.Sheet.GetValue(f.Target).Should().Be(new NumberValue(77));
        f.Sheet.GetCell(referenceCell).Should().BeNull();
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        f.Sheet.GetValue(f.Target).Should().Be(new TextValue("Revenue"));
    });

    private static Task Run(Func<Fixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var temp = new TestTemporaryDirectory("freex-paste-names-additional-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        Fixture? fixture = null;
        try
        {
            var profile = Path.Combine(temp.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "colors.json"));
            window = new ShippingMainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new Fixture(window);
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
                        if (fixture?.Pending is { } pending) await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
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

    private sealed class Fixture
    {
        public Fixture(ShippingMainWindow window)
        {
            Window = window;
            var source = Session.Workbook.AddSheet("Names");
            source.SetCell(new CellAddress(source.Id, 1, 1), new NumberValue(10));
            Session.Workbook.DefineNamedRange("Revenue", new GridRange(new CellAddress(source.Id, 1, 1), new CellAddress(source.Id, 1, 1)));
            Sheet = Session.Workbook.AddSheet("Target");
            Sheet.SetCell(Target, new NumberValue(77));
            Session.SelectSheet(Sheet.Id);
            Session.SelectCell(Target);
            Session.MarkSavedFromHost();
        }
        public ShippingMainWindow Window { get; }
        public WorkbookSession Session => Field<WorkbookSession>("_session");
        public TextBox FormulaBox => Field<TextBox>("_formulaBox");
        public Sheet Sheet { get; }
        public CellAddress Target => new(Sheet.Id, 4, 4);
        public Task? Pending { get; private set; }
        private T Field<T>(string name) => (T)typeof(ShippingMainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
        public async Task<Window> OpenAsync()
        {
            Pending = (Task)typeof(ShippingMainWindow).GetMethod("ShowPasteNamesDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Window, null)!;
            await DrainAsync();
            var dialog = Window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be("PasteNamesDialog");
            return dialog;
        }
        public async Task AwaitClosedAsync()
        {
            await Pending!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
            Window.OwnedWindows.Should().BeEmpty();
        }
        public Snapshot Capture() => new(Sheet.GetCell(Target)?.FormulaText, Sheet.GetValue(Target), Session.UndoStackDepth,
            Session.UndoStackVersion, Session.IsDirty, Session.DirtyGeneration);
    }
    private sealed record Snapshot(string? Formula, ScalarValue? Value, int UndoDepth, long UndoVersion, bool Dirty, int Generation);
    private static void Click(Window window, string id) => window.GetVisualDescendants().OfType<Button>()
        .Single(button => AutomationProperties.GetAutomationId(button) == id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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

file static class AdditionalPasteNamesWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}
