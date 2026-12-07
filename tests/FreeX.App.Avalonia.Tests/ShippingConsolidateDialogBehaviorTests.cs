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
using FreeX.App.Presentation.Consolidate;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping controls and callbacks; the Windows accepted-result/consent/repeat contract is the oracle.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingConsolidateDialogBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task Cancel_DoesNotChangeWorkbookHistoryDirtyOrRepeatState() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Find<ComboBox>(dialog, "ConsolidateFunctionBox").SelectedIndex = 3;
        Find<TextBox>(dialog, "ConsolidateDestinationCellBox").Text = "F1";
        Click(dialog, "ConsolidateCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task InvalidDestination_KeepsRealFormOpenWithoutMutation() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Find<TextBox>(dialog, "ConsolidateDestinationCellBox").Text = "not-a-cell";
        Click(dialog, "ConsolidateApplyButton");
        await DrainAsync();
        dialog.IsVisible.Should().BeTrue();
        Find<TextBlock>(dialog, "ConsolidateWarningText").IsVisible.Should().BeTrue();
        f.AssertUnchanged(before);
        Click(dialog, "ConsolidateCancelButton");
        await f.AwaitClosedAsync();
    });

    [Fact]
    public Task OccupiedDestination_RequiresOwnedOkCancel_AndCancelDoesNotExecute() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("D1");
        Click(dialog, "ConsolidateApplyButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        var warning = f.AssertOverwriteQuestion();
        ClickMessage(warning, accept: false);
        await DrainAsync();
        f.AssertUnchanged(before);
        await f.CancelRemainingAsync(dialog);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WarningWithoutAffirmativeConsent_CannotAuthorizeChangedDestinationOrFunction(bool changeDestination) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("D1");
        Click(dialog, "ConsolidateApplyButton");
        await DrainAsync();
        f.AssertUnchanged(before);

        // A displayed warning is not consent. If an owned question exists, explicitly decline it;
        // if the old inline path exists, no affirmative action has happened there either.
        if (f.FindQuestion() is { } question)
        {
            ClickMessage(question, accept: false);
            await DrainAsync();
        }
        if (!dialog.IsVisible)
            dialog = await f.OpenAsync("D1");
        if (changeDestination)
            Find<TextBox>(dialog, "ConsolidateDestinationCellBox").Text = "E1";
        else
            Find<ComboBox>(dialog, "ConsolidateFunctionBox").SelectedIndex =
                ConsolidateDialogPlanner.FunctionChoices.ToList().FindIndex(c => c.Function == ConsolidateFunction.Max);

        Click(dialog, "ConsolidateApplyButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        ClickMessage(f.AssertOverwriteQuestion(), accept: false);
        await f.CancelRemainingAsync(dialog);
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task OwnedOverwriteOk_UsesTheSameImmutableAcceptedResult() => Run(async f =>
    {
        var dialog = await f.OpenAsync("D1");
        var destination = Find<TextBox>(dialog, "ConsolidateDestinationCellBox");
        var function = Find<ComboBox>(dialog, "ConsolidateFunctionBox");
        var references = Find<TextBox>(dialog, "ConsolidateReferenceBox");
        var before = f.Capture();
        Click(dialog, "ConsolidateApplyButton");
        await DrainAsync();
        var question = f.AssertOverwriteQuestion();
        f.AssertUnchanged(before);

        // Retained controls simulate a late mutable-input callback after acceptance. WPF has
        // already captured dialog.Result before asking; the accepted request must remain D1/Sum.
        destination.Text = "E1";
        function.SelectedIndex = ConsolidateDialogPlanner.FunctionChoices.ToList()
            .FindIndex(c => c.Function == ConsolidateFunction.Max);
        references.Text = "B1";
        ClickMessage(question, accept: true);
        await f.AwaitClosedAsync();
        f.Sheet.GetValue(Address(f.Sheet, "D1")).Should().Be(new NumberValue(12));
        f.Sheet.GetValue(Address(f.Sheet, "E1")).Should().Be(new NumberValue(202));
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task AcceptTwoSources_ValuesOrLinks_HasOneUndoRedoAndUiWorkbookXlsx(bool links, bool grouped) => Run(async f =>
    {
        if (grouped) f.GroupDestinationAndPeer();
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Find<CheckBox>(dialog, "ConsolidateCreateLinksBox").IsChecked = links;
        Click(dialog, "ConsolidateApplyButton");
        await f.AwaitClosedAsync();

        AssertAccepted(f.Session.Workbook, links);
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        f.Session.PeekUndoCommand()!.Label.Should().Be("Consolidate");
        f.Session.IsDirty.Should().BeTrue();
        f.AssertXlsx(workbook => AssertAccepted(workbook, links));
        var accepted = AllCells(f.Session.Workbook);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AllCells(f.Session.Workbook).Should().Be(before.Cells);
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth);
        f.Session.IsDirty.Should().BeFalse();
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        AllCells(f.Session.Workbook).Should().Be(accepted);
        f.AssertXlsx(workbook => AssertAccepted(workbook, links));
    });

    [Fact]
    public Task Repeat_ReReadsCapturedSources_AndKeepsExplicitAcceptedDestination() => Run(async f =>
    {
        var dialog = await f.OpenAsync();
        Click(dialog, "ConsolidateApplyButton");
        await f.AwaitClosedAsync();
        f.Session.CanRepeatLastAction.Should().BeTrue();
        var beforeRepeat = f.Session.UndoStackDepth;
        // A synthetic external source refresh does not replace the registered command factory.
        f.Sheet.SetCell(Address(f.Sheet, "A1"), new NumberValue(20));
        f.Session.SelectRange(new GridRange(Address(f.Sheet, "H8"), Address(f.Sheet, "H8")));
        f.Session.RepeatLastAction().Success.Should().BeTrue();
        f.Sheet.GetValue(Address(f.Sheet, "F1")).Should().Be(new NumberValue(27));
        f.Sheet.GetValue(Address(f.Sheet, "H8")).Should().Be(new TextValue("neighbor sentinel"));
        f.Session.UndoStackDepth.Should().Be(beforeRepeat + 1);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        f.Sheet.GetValue(Address(f.Sheet, "F1")).Should().Be(new NumberValue(12));
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        f.Sheet.GetValue(Address(f.Sheet, "F1")).Should().Be(new NumberValue(27));
        f.AssertXlsx(workbook => workbook.Sheets.Single(s => s.Name == "Consolidation")
            .GetValue(Address(workbook.Sheets.Single(s => s.Name == "Consolidation"), "F1"))
            .Should().Be(new NumberValue(27)));
    });

    private static void AssertAccepted(Workbook workbook, bool links)
    {
        var sheet = workbook.Sheets.Single(s => s.Name == "Consolidation");
        var result = sheet.GetCell(Address(sheet, "F1"))!;
        result.Should().NotBeNull();
        sheet.GetValue(Address(sheet, "F1")).Should().Be(new NumberValue(12));
        result.FormulaText.Should().Be(links ? "SUM(A1,B1)" : null);
        sheet.GetValue(Address(sheet, "D1")).Should().Be(new NumberValue(101));
        sheet.GetValue(Address(sheet, "E1")).Should().Be(new NumberValue(202));
        // WPF's Consolidate factory captures one explicit destination, even when sheets are grouped.
        foreach (var name in new[] { "Peer", "Untouched" })
        {
            var other = workbook.Sheets.Single(s => s.Name == name);
            other.GetValue(Address(other, "F1")).Should().Be(new NumberValue(303));
        }
    }

    private static Task Run(Func<ConsolidateFixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-shipping-consolidate-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        ConsolidateFixture? fixture = null;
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
            fixture = new ConsolidateFixture(window);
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

    private sealed class ConsolidateFixture
    {
        private readonly ShippingMainWindow _window;
        public ConsolidateFixture(ShippingMainWindow window)
        {
            _window = window;
            Session = (WorkbookSession)typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Sheet = Session.Workbook.AddSheet("Consolidation");
            Peer = Session.Workbook.AddSheet("Peer");
            var untouched = Session.Workbook.AddSheet("Untouched");
            Sheet.SetCell(Address(Sheet, "A1"), new NumberValue(5));
            Sheet.SetCell(Address(Sheet, "B1"), new NumberValue(7));
            Sheet.SetCell(Address(Sheet, "D1"), new NumberValue(101));
            Sheet.SetCell(Address(Sheet, "E1"), new NumberValue(202));
            Sheet.SetCell(Address(Sheet, "H8"), new TextValue("neighbor sentinel"));
            Peer.SetCell(Address(Peer, "F1"), new NumberValue(303));
            untouched.SetCell(Address(untouched, "F1"), new NumberValue(303));
            Session.SelectSheet(Sheet.Id);
            Session.SelectRange(new GridRange(Address(Sheet, "A1"), Address(Sheet, "A1")));
            Session.MarkSavedFromHost();
        }
        public WorkbookSession Session { get; }
        public Sheet Sheet { get; }
        public Sheet Peer { get; }
        public Task? PendingOpener { get; private set; }
        public void GroupDestinationAndPeer()
        {
            Session.SelectSheetFromTab(Peer.Id, selectRange: false, toggle: true);
            Session.SelectSheetPreservingGroup(Sheet.Id);
            Session.GetCurrentGroupedEditSheetIds().Should().BeEquivalentTo(new[] { Sheet.Id, Peer.Id });
        }
        public async Task<Window> OpenAsync(string destination = "F1")
        {
            PendingOpener?.IsCompleted.Should().BeTrue();
            PendingOpener = (Task)typeof(ShippingMainWindow).GetMethod("ShowConsolidateDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, new object?[] { new ConsolidateDialogInitialState("A1;B1", destination) })!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be("ConsolidateDialog");
            dialog.Owner.Should().BeSameAs(_window);
            dialog.IsVisible.Should().BeTrue();
            PendingOpener.IsCompleted.Should().BeFalse();
            return dialog;
        }
        public AvaloniaUserMessageDialog? FindQuestion() => Descendants(_window).OfType<AvaloniaUserMessageDialog>().SingleOrDefault();
        public AvaloniaUserMessageDialog AssertOverwriteQuestion()
        {
            var question = FindQuestion();
            question.Should().NotBeNull("an inline warning alone must not grant destructive overwrite consent");
            question!.MessageButtons.Should().Be(UserMessageButtons.OkCancel);
            question.MessageIcon.Should().Be(UserMessageIcon.Warning);
            question.Owner.Should().NotBeNull();
            return question;
        }
        public async Task CancelRemainingAsync(Window dialog)
        {
            if (dialog.IsVisible) Click(dialog, "ConsolidateCancelButton");
            await AwaitClosedAsync();
        }
        public async Task AwaitClosedAsync()
        {
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
        }
        public Snapshot Capture() => new(AllCells(Session.Workbook), Session.UndoStackDepth, Session.UndoStackVersion,
            Session.IsDirty, Session.DirtyGeneration, Session.CanRepeatLastAction);
        public void AssertUnchanged(Snapshot snapshot) => Capture().Should().Be(snapshot);
        public void AssertXlsx(Action<Workbook> assertWorkbook)
        {
            using var stream = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(Session.Workbook, stream);
            stream.Position = 0;
            assertWorkbook(adapter.Load(stream));
        }
    }

    private sealed record Snapshot(string Cells, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration, bool CanRepeat);
    private static string AllCells(Workbook workbook) => JsonSerializer.Serialize(workbook.Sheets.Select(sheet => new
    {
        sheet.Name,
        Cells = from row in Enumerable.Range(1, 8)
                from col in Enumerable.Range(1, 8)
                let cell = sheet.GetCell((uint)row, (uint)col)
                select cell is null ? null : new
                {
                    cell.FormulaText,
                    Value = cell.FormulaText is null ? JsonSerializer.Serialize(cell.Value, cell.Value.GetType()) : null,
                    cell.StyleId, cell.QuotePrefix, cell.ArrayMode, cell.LegacyArrayRows, cell.LegacyArrayCols,
                },
    }));
    private static IEnumerable<Window> Descendants(Window owner)
    {
        foreach (var child in owner.OwnedWindows)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
    private static CellAddress Address(Sheet sheet, string reference) => CellAddress.Parse(reference, sheet.Id);
    private static T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    private static void Click(Window dialog, string id) => Find<Button>(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void ClickMessage(AvaloniaUserMessageDialog message, bool accept) =>
        message.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault == accept)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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

file static class ShippingConsolidateWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}
