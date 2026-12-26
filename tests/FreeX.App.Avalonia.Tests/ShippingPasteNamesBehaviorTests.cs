extern alias ProductionAvalonia;

using System.Collections;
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
using FreeX.App.Presentation;
using FreeX.App.Presentation.DefinedNames;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingPasteNamesBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Accept_WithExtendedSelection_StagesFormulaInActiveCell(bool commit) => Run(async f =>
    {
        var first = Address(f.Sheet, "C3");
        f.Sheet.SetCell(first, new TextValue("keep"));
        var range = new GridRange(first, f.Target);
        f.Session.SelectRanges(range, [range], f.Target);
        f.RefreshShell();
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Choose(dialog, "Revenue");
        Click(dialog, "PasteNamesOkButton");
        await f.AwaitClosedAsync();

        f.Session.FormulaEditAddress.Should().Be(f.Target);
        f.FormulaBox.Text.Should().Be("=Revenue");
        f.AssertUnchanged(before);
        await f.PressEditorKeyAsync(commit ? Key.Enter : Key.Escape);
        if (commit)
            await f.AssertHistoryAndXlsxAsync(before, workbook =>
            {
                AssertFormula(workbook, "Revenue", 10);
                var sheet = workbook.Sheets.Single(item => item.Name == "Target");
                sheet.GetValue(Address(sheet, "C3")).Should().Be(new TextValue("keep"));
            });
        else
            f.AssertUnchanged(before with { Selection = f.Session.SelectedRange });
        f.Sheet.GetValue(first).Should().Be(new TextValue("keep"));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task InlineEditor_InsertsAtItsOwnCaretAndKeepsEditingUntilCommitOrCancel(bool commit) => Run(async f =>
    {
        var before = f.Capture();
        await f.BeginInlineAsync("=1++2", 3);
        f.FormulaBox.CaretIndex = 0;
        f.InlineEditor.CaretIndex.Should().Be(3);
        var dialog = await f.OpenAsync();
        Choose(dialog, "Revenue");
        Click(dialog, "PasteNamesOkButton");
        await f.AwaitClosedAsync();

        f.InlineEditor.Text.Should().Be("=1+Revenue+2");
        f.InlineEditor.CaretIndex.Should().Be(10);
        f.InlineEditor.IsFocused.Should().BeTrue();
        f.Session.FormulaEditAddress.Should().Be(f.Target);
        f.AssertUnchanged(before);
        await f.PressInlineKeyAsync(commit ? Key.Enter : Key.Escape);
        if (commit)
            await f.AssertHistoryAndXlsxAsync(before, workbook => AssertFormula(workbook, "1+Revenue+2", 13));
        else
        {
            f.Session.FormulaEditAddress.Should().BeNull();
            f.AssertUnchanged(before);
        }
    });

    [Theory]
    [InlineData("Revenue", 12)]
    [InlineData("Names!Revenue", 22)]
    [InlineData("Tax", 2.25)]
    [InlineData("Names!Tax", 2.5)]
    public Task Accept_InsertsWorkbookOrSheetScopedNameAtTheCaret_AndOnlyEnterCommits(
        string name, double value) => Run(async f =>
    {
        await f.BeginPendingAsync("=+2", caret: 1);
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        f.AssertUnchanged(before);
        Choose(dialog, name);
        Click(dialog, "PasteNamesOkButton");
        await f.AwaitClosedAsync();
        f.AssertAcceptedNameHasNoAutocomplete();
        f.FormulaBox.Text.Should().Be("=" + name + "+2");
        f.FormulaBox.CaretIndex.Should().Be(1 + name.Length);
        f.Session.FormulaEditAddress.Should().Be(f.Target);
        f.AssertUnchanged(before);
        await f.PressEditorKeyAsync(Key.Enter);
        await f.AssertHistoryAndXlsxAsync(before, workbook => AssertFormula(workbook, name + "+2", value));
    });

    [Theory]
    [InlineData("=+2")]
    [InlineData("=SUM(")]
    public Task Cancel_PreservesThePendingFormulaAndCaret_WithoutCommittingThePreviousCell(string text) => Run(async f =>
    {
        await f.BeginPendingAsync(text, text.Length);
        var before = f.Capture();
        var start = f.FormulaBox.SelectionStart;
        var end = f.FormulaBox.SelectionEnd;
        var dialog = await f.OpenAsync();
        Click(dialog, "PasteNamesCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
        f.FormulaBox.Text.Should().Be(text);
        f.FormulaBox.CaretIndex.Should().Be(text.Length);
        f.FormulaBox.SelectionStart.Should().Be(start);
        f.FormulaBox.SelectionEnd.Should().Be(end);
        f.Session.FormulaEditAddress.Should().Be(f.Target);
        await f.PressEditorKeyAsync(Key.Escape);
        f.Session.FormulaEditAddress.Should().BeNull();
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task SelectedText_IsRetainedWhenTheWpfCaretOnlyInsertionStagesAName_AndEscapeDiscardsIt() => Run(async f =>
    {
        await f.BeginPendingAsync("=+2", caret: 2);
        f.FormulaBox.SelectionStart = 1;
        f.FormulaBox.SelectionEnd = 2;
        f.FormulaBox.CaretIndex = 2;
        f.FormulaBox.SelectionStart.Should().Be(1);
        f.FormulaBox.SelectionEnd.Should().Be(2);
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Choose(dialog, "Revenue");
        Click(dialog, "PasteNamesOkButton");
        await f.AwaitClosedAsync();
        // WPF's FormulaInsertionService accepts only text + caret + name, not a selection span.
        f.AssertAcceptedNameHasNoAutocomplete();
        f.FormulaBox.Text.Should().Be("=+Revenue2");
        f.FormulaBox.CaretIndex.Should().Be(9);
        f.Session.FormulaEditAddress.Should().Be(f.Target);
        f.AssertUnchanged(before);
        await f.PressEditorKeyAsync(Key.Escape);
        f.AssertUnchanged(before);
        f.Session.FormulaEditAddress.Should().BeNull();
    });

    [Theory]
    [InlineData("Revenue", 10)]
    [InlineData("Names!Revenue", 20)]
    public Task WorksheetF3_OpensTheActualPicker_AndAcceptanceStagesALiveReferenceUntilEnter(
        string name, double value) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(worksheetF3: true);
        Choose(dialog, name);
        Click(dialog, "PasteNamesOkButton");
        await f.AwaitClosedAsync();
        f.AssertAcceptedNameHasNoAutocomplete();
        f.FormulaBox.Text.Should().Be("=" + name);
        f.Session.FormulaEditAddress.Should().Be(f.Target);
        f.AssertUnchanged(before);
        await f.PressEditorKeyAsync(Key.Enter);
        await f.AssertHistoryAndXlsxAsync(before, workbook => AssertFormula(workbook, name, value));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PasteList_WritesEveryDefinitionToTheSelectedSheetGroup_AsOneUndoablePersistedBlock(bool grouped) => Run(async f =>
    {
        if (grouped) f.GroupTargetAndPeer();
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Find<ListBox>(dialog, "PasteNamesList").Items.OfType<PasteNamesItem>().Select(item => item.Name)
            .Should().Equal("Names!Revenue", "Names!Tax", "Revenue", "Tax");
        Click(dialog, "PasteNamesPasteListButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook =>
        {
            AssertList(workbook, "Target");
            if (grouped) AssertList(workbook, "Peer");
            else workbook.Sheets.Single(sheet => sheet.Name == "Peer").GetValue(
                Address(workbook.Sheets.Single(sheet => sheet.Name == "Peer"), "D4")).Should().Be(new TextValue("peer sentinel"));
        });
    });

    [Fact]
    public Task Cancel_WithASelectedScopedName_DoesNotChangeCellsNamesOrHistory() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Choose(dialog, "Names!Tax");
        Click(dialog, "PasteNamesCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    private static void AssertFormula(Workbook workbook, string formula, double expected)
    {
        var sheet = workbook.Sheets.Single(item => item.Name == "Target");
        sheet.GetCell(Address(sheet, "D4"))!.FormulaText.Should().Be(formula);
        sheet.GetValue(Address(sheet, "D4")).Should().Be(new NumberValue(expected));
    }
    private static void AssertList(Workbook workbook, string destinationSheet)
    {
        var sheet = workbook.Sheets.Single(item => item.Name == destinationSheet);
        var names = workbook.Sheets.Single(item => item.Name == "Names");
        var expectedNames = new[] { "Names!Revenue", "Names!Tax", "Revenue", "Tax" };
        for (var i = 0; i < expectedNames.Length; i++)
            sheet.GetValue(new CellAddress(sheet.Id, (uint)i + 4, 4)).Should().Be(new TextValue(expectedNames[i]));
        sheet.GetValue(Address(sheet, "E5")).Should().Be(new TextValue("=0.5"));
        sheet.GetValue(Address(sheet, "E7")).Should().Be(new TextValue("=0.25"));
        // WPF omits the current sheet prefix; Avalonia includes it. Assert the reference meaning.
        foreach (var (cell, source) in new[] { ("E4", "A2"), ("E6", "A1") })
        {
            var text = sheet.GetValue(Address(sheet, cell)).Should().BeOfType<TextValue>().Which.Value;
            WorkbookRangeTextCodec.TryParse(names.Id, text,
                name => workbook.Sheets.FirstOrDefault(item => item.Name == name)?.Id, out var range).Should().BeTrue();
            range.Should().Be(new GridRange(Address(names, source), Address(names, source)));
        }
    }
    private static void Choose(Window dialog, string name)
    {
        var list = Find<ListBox>(dialog, "PasteNamesList");
        list.SelectedItem = list.Items.OfType<PasteNamesItem>().Single(item => item.Name == name);
    }

    private static Task Run(Func<PickerFixture, Task> test) => Headless.Dispatch(async () =>
    {
        typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", true)!
            .GetMethod("Install", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        using var directory = new TestTemporaryDirectory("freex-shipping-paste-names-");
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
            var names = Session.Workbook.AddSheet("Names");
            Sheet = Session.Workbook.AddSheet("Target");
            Peer = Session.Workbook.AddSheet("Peer");
            var untouched = Session.Workbook.AddSheet("Untouched");
            untouched.SetCell(Address(untouched, "A1"), new TextValue("untouched worksheet"));
            names.SetCell(Address(names, "A1"), new NumberValue(10));
            names.SetCell(Address(names, "A2"), new NumberValue(20));
            Sheet.SetCell(Address(Sheet, "D4"), new NumberValue(77));
            Sheet.SetCell(Address(Sheet, "H8"), new TextValue("neighbor sentinel"));
            Peer.SetCell(Address(Peer, "D4"), new TextValue("peer sentinel"));
            Session.Workbook.DefineNamedRange("Revenue", Single(names, "A1"));
            Session.Workbook.DefineNamedRange("Revenue", Single(names, "A2"), metadata: null, scopeSheetId: names.Id);
            Session.Workbook.NamedFormulas.Add("Tax", "0.25");
            Session.Workbook.DefineNamedFormula("Tax", "0.5", names.Id);
            Session.SelectSheet(Sheet.Id);
            Session.SelectCell(Target);
        }
        public WorkbookSession Session => (WorkbookSession)typeof(ShippingMainWindow)
            .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
        public TextBox FormulaBox => (TextBox)typeof(ShippingMainWindow)
            .GetField("_formulaBox", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
        public TextBox InlineEditor => (TextBox)typeof(ShippingMainWindow)
            .GetField("_inlineCellEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
        public Sheet Sheet { get; }
        public Sheet Peer { get; }
        public CellAddress Target => Address(Sheet, "D4");
        public Task? PendingOpener { get; private set; }
        public void RefreshShell() => typeof(ShippingMainWindow)
            .GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_window, ["Ready"]);
        public async Task BeginInlineAsync(string text, int caret)
        {
            typeof(ShippingMainWindow).GetMethod("BeginInlineCellEdit", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, [Target, text, caret]);
            await DrainAsync();
            InlineEditor.Text.Should().Be(text);
            InlineEditor.CaretIndex.Should().Be(caret);
            Session.FormulaEditAddress.Should().Be(Target);
        }
        public async Task PressInlineKeyAsync(Key key)
        {
            var editor = InlineEditor;
            editor.Focus().Should().BeTrue();
            var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = editor };
            editor.RaiseEvent(args);
            await DrainAsync();
            args.Handled.Should().BeTrue();
        }
        public async Task BeginPendingAsync(string text, int caret)
        {
            typeof(ShippingMainWindow).GetMethod("BeginFormulaEdit", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, [Target, text]);
            await DrainAsync();
            FormulaBox.CaretIndex = caret;
            FormulaBox.SelectionStart = caret;
            FormulaBox.SelectionEnd = caret;
            Session.FormulaEditAddress.Should().Be(Target);
        }
        public async Task<Window> OpenAsync(bool worksheetF3 = false)
        {
            if (worksheetF3)
            {
                var grid = (Control)typeof(ShippingMainWindow).GetField("_sheetGridHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
                grid.Focus().Should().BeTrue();
                var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F3, Source = grid };
                PendingOpener = (Task)typeof(ShippingMainWindow).GetMethod("MainWindow_KeyDownAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(_window, [args])!;
                await DrainAsync();
                args.Handled.Should().BeTrue();
            }
            else PendingOpener = (Task)typeof(ShippingMainWindow).GetMethod("ShowPasteNamesDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, null)!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be("PasteNamesDialog");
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
        public void AssertAcceptedNameHasNoAutocomplete()
        {
            var popup = typeof(ShippingMainWindow).GetField("_functionAutocompletePopup", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(_window) as global::Avalonia.Controls.Primitives.Popup;
            (popup?.IsOpen ?? false).Should().BeFalse("an accepted name must let the first Enter/Escape reach the actual formula editor");
            var editing = (global::FreeX.App.Presentation.FormulaBar.FormulaRangeEditingSession)typeof(ShippingMainWindow)
                .GetField("_formulaRangeEditingSession", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
            editing.FunctionAutocompleteCandidates.Should().BeEmpty("no queued insertion notification may retain a hidden completion candidate");
        }
        public async Task PressEditorKeyAsync(Key key)
        {
            FormulaBox.Focus().Should().BeTrue();
            var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = FormulaBox };
            FormulaBox.RaiseEvent(args);
            await DrainAsync();
            args.Handled.Should().BeTrue();
        }
        public void GroupTargetAndPeer()
        {
            Session.SelectSheetFromTab(Peer.Id, selectRange: false, toggle: true);
            Session.SelectSheetPreservingGroup(Sheet.Id);
            Session.SelectCell(Target);
            Session.GetCurrentGroupedEditSheetIds().Should().BeEquivalentTo(new[] { Sheet.Id, Peer.Id });
        }
        public Snapshot Capture() => new(Model(Session.Workbook), Session.UndoStackDepth, Session.UndoStackVersion,
            Session.IsDirty, Session.DirtyGeneration, Session.SelectedRange);
        public void AssertUnchanged(Snapshot snapshot) => Capture().Should().Be(snapshot);
        public async Task AssertHistoryAndXlsxAsync(Snapshot before, Action<Workbook> assertAccepted)
        {
            assertAccepted(Session.Workbook);
            Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
            var accepted = Model(Session.Workbook);
            AssertXlsx(assertAccepted);
            Session.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            Model(Session.Workbook).Should().Be(before.Model);
            Session.UndoStackDepth.Should().Be(before.UndoDepth);
            Session.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            Model(Session.Workbook).Should().Be(accepted);
            assertAccepted(Session.Workbook);
            AssertXlsx(assertAccepted);
        }
        private void AssertXlsx(Action<Workbook> assertAccepted)
        {
            using var stream = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(Session.Workbook, stream);
            stream.Length.Should().BeGreaterThan(0);
            stream.Position = 0;
            var loaded = adapter.Load(stream);
            assertAccepted(loaded);
            var names = loaded.Sheets.Single(sheet => sheet.Name == "Names");
            loaded.NamedRanges["Revenue"].Should().Be(Single(names, "A1"));
            loaded.ScopedNamedRanges[("Revenue", names.Id)].Should().Be(Single(names, "A2"));
            loaded.NamedFormulas["Tax"].Should().Be("0.25");
            loaded.TryGetNamedFormulaText("Tax", names.Id).Should().Be("0.5");
            names.GetValue(Address(names, "A1")).Should().Be(new NumberValue(10));
            names.GetValue(Address(names, "A2")).Should().Be(new NumberValue(20));
            var target = loaded.Sheets.Single(sheet => sheet.Name == "Target");
            target.GetValue(Address(target, "H8")).Should().Be(new TextValue("neighbor sentinel"));
            var untouched = loaded.Sheets.Single(sheet => sheet.Name == "Untouched");
            untouched.GetValue(Address(untouched, "A1")).Should().Be(new TextValue("untouched worksheet"));
        }
    }
    private static string Model(Workbook workbook) => JsonSerializer.Serialize(new
    {
        Ranges = workbook.NamedRanges.Select(x => new { x.Key, x.Value }),
        ScopedRanges = workbook.ScopedNamedRanges.Select(x => new { x.Key.Name, x.Key.Sheet, x.Value }),
        Formulas = workbook.NamedFormulas.Select(x => new { x.Key, x.Value }),
        ScopedFormulas = workbook.ScopedNamedFormulas.Select(x => new { x.Key.Name, x.Key.Sheet, x.Value }),
        Sheets = workbook.Sheets.Select(sheet => new
        {
            sheet.Name,
            Cells = from row in Enumerable.Range(1, 8) from col in Enumerable.Range(1, 8)
                    let cell = sheet.GetCell((uint)row, (uint)col)
                    select cell is null ? null : new
                    {
                        cell.FormulaText, Value = cell.FormulaText is null ? JsonSerializer.Serialize(cell.Value, cell.Value.GetType()) : null,
                        cell.StyleId, cell.QuotePrefix, cell.ArrayMode,
                    },
        }),
    });
    private sealed record Snapshot(string Model, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration, GridRange Selection);
    private static CellAddress Address(Sheet sheet, string reference) => CellAddress.Parse(reference, sheet.Id);
    private static GridRange Single(Sheet sheet, string reference) => new(Address(sheet, reference), Address(sheet, reference));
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

file static class ShippingPasteNamesWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}
