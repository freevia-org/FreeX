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
using Free.Shared.Shell.Avalonia;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping PivotTable editors, their accepted commands and the workbook they produce.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingPivotCalculatedDialogBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task InvalidInput_RetainsTheEditorAndWorkbook_FocusesTheInvalidField_AndCanBeCorrected(
        bool item, bool invalidFormula) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(item);
        var name = Find<TextBox>(dialog, Prefix(item) + "NameBox");
        var formula = Find<TextBox>(dialog, Prefix(item) + "FormulaBox");
        name.Text = invalidFormula ? "Synthetic calculation" : "   ";
        formula.Text = invalidFormula ? "   " : ValidFormula(item);
        var invalid = invalidFormula ? formula : name;
        // Simulate clicking OK after editing the OTHER input: merely restoring the old
        // focused element does not satisfy WPF's explicit invalid-field focus contract.
        (invalidFormula ? name : formula).Focus().Should().BeTrue();
        Click(dialog, Prefix(item) + "SaveButton");
        await DrainAsync();

        dialog.IsVisible.Should().BeTrue();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        warning.MessageButtons.Should().Be(UserMessageButtons.Ok);
        var warningTexts = warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToArray();
        fixture.AssertUnchanged(before);

        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();

        dialog.OwnedWindows.Should().BeEmpty();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(invalid);
        invalid.SelectionStart.Should().Be(0);
        invalid.SelectionEnd.Should().Be(invalid.Text!.Length);
        warningTexts.Should().Contain(UiText.Get(item
            ? invalidFormula ? "PivotCalculated_EnterCalculatedItemFormula" : "PivotCalculated_EnterCalculatedItemName"
            : invalidFormula ? "PivotCalculated_EnterCalculatedFieldFormula" : "PivotCalculated_EnterCalculatedFieldName"));
        fixture.AssertUnchanged(before);

        name.Text = "Synthetic calculation";
        formula.Text = ValidFormula(item);
        Click(dialog, Prefix(item) + "SaveButton");
        await fixture.AwaitClosedAsync();
        fixture.Calculations(item).Should().Equal(("Synthetic calculation", ValidFormula(item)));
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        fixture.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertModel(before);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CancelAfterEditingAndInsertingReferences_PreservesTheWorkbookAndHistory(bool item) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(item);
        Find<TextBox>(dialog, Prefix(item) + "NameBox").Text = "Unsaved synthetic calculation";
        var formula = Find<TextBox>(dialog, Prefix(item) + "FormulaBox");
        formula.Text = "= placeholder";
        formula.SelectionStart = 2;
        formula.SelectionEnd = formula.Text.Length;
        var references = Find<ListBox>(dialog, Prefix(item) + "ReferenceList");
        references.SelectedItem = "Amount";
        Click(dialog, Prefix(item) + "InsertButton");
        formula.Text.Should().Be("= Amount");
        formula.SelectionStart.Should().Be(formula.Text.Length);
        formula.SelectionEnd.Should().Be(formula.Text.Length);
        fixture.AssertUnchanged(before);

        if (item)
        {
            var items = Find<ListBox>(dialog, "PivotCalcItemItemList");
            items.Items.Cast<string>().Should().BeEquivalentTo(new[] { "North", "South" });
            items.SelectedItem = "South";
            formula.SelectionStart = 2;
            formula.SelectionEnd = formula.Text.Length;
            Click(dialog, "PivotCalcItemInsertItemButton");
            formula.Text.Should().Be("= South");
        }

        Click(dialog, Prefix(item) + "CancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AcceptModifyDelete_UsesActualExistingPickerAndCommands_WithUndoRedoAndXlsxReload(bool item) => Run(async fixture =>
    {
        await fixture.SaveAsync(!item, "Other calculation", ValidFormula(!item));
        var before = fixture.Capture();
        await fixture.SaveAsync(item, "Synthetic calculation", ValidFormula(item));
        fixture.Calculations(item).Should().Equal(("Synthetic calculation", ValidFormula(item)));
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        fixture.Session.PeekUndoCommand()!.Label.Should().Be("Configure PivotTable Calculations");
        fixture.Session.IsDirty.Should().BeTrue();
        fixture.AssertXlsxReload();

        var edit = await fixture.OpenAsync(item);
        var existing = Find<ComboBox>(edit, Prefix(item) + "ExistingBox");
        existing.Items.Count.Should().Be(2);
        existing.SelectedIndex = 1;
        await DrainAsync();
        Find<TextBox>(edit, Prefix(item) + "NameBox").Text.Should().Be("Synthetic calculation");
        var formula = Find<TextBox>(edit, Prefix(item) + "FormulaBox");
        formula.Text.Should().Be(ValidFormula(item));
        var changed = item ? "North+South+North" : "Amount*3";
        formula.Text = changed;
        Click(edit, Prefix(item) + "SaveButton");
        await fixture.AwaitClosedAsync();
        fixture.Calculations(item).Should().Equal(("Synthetic calculation", changed));
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 2);
        fixture.AssertXlsxReload();

        fixture.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.Calculations(item).Should().Equal(("Synthetic calculation", ValidFormula(item)));
        fixture.Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.Calculations(item).Should().Equal(("Synthetic calculation", changed));

        var delete = await fixture.OpenAsync(item);
        Find<ComboBox>(delete, Prefix(item) + "ExistingBox").SelectedIndex = 1;
        await DrainAsync();
        Click(delete, Prefix(item) + "DeleteButton");
        await fixture.AwaitClosedAsync();
        fixture.Calculations(item).Should().BeEmpty();
        fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth + 3);
        fixture.Session.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.Calculations(item).Should().Equal(("Synthetic calculation", changed));
        fixture.Session.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.Calculations(item).Should().BeEmpty();
        fixture.AssertXlsxReload();
        fixture.Pivot.RowFields.Should().Equal(before.Rows);
        fixture.Pivot.ColumnFields.Should().Equal(before.Columns);
        fixture.Calculations(!item).Should().Equal(("Other calculation", ValidFormula(!item)));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeleteWithBlankName_ShowsAnOwnedWarningAndKeepsTheEditorAndWorkbook(bool item) => Run(async fixture =>
    {
        await fixture.SaveAsync(item, "Existing calculation", ValidFormula(item));
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(item);
        var name = Find<TextBox>(dialog, Prefix(item) + "NameBox");
        name.Text = "   ";
        Find<TextBox>(dialog, Prefix(item) + "FormulaBox").Focus().Should().BeTrue();
        Click(dialog, Prefix(item) + "DeleteButton");
        await DrainAsync();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        fixture.AssertUnchanged(before);
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        dialog.IsVisible.Should().BeTrue();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(name);
        name.SelectionStart.Should().Be(0);
        name.SelectionEnd.Should().Be(name.Text.Length);
        fixture.AssertUnchanged(before);
        Click(dialog, Prefix(item) + "CancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    private static string Prefix(bool item) => item ? "PivotCalcItem" : "PivotCalcField";
    private static string ValidFormula(bool item) => item ? "North+South" : "Amount*2";

    internal static Task Run(Func<Fixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-shipping-pivot-calculated-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        Fixture? fixture = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            // The shipping App installs this in DialogControlStyles; use the actual assembly's
            // implementation even though the headless host provides a different App instance.
            typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard")!
                .GetMethod("Install", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, null);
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

    internal sealed class Fixture
    {
        private readonly ShippingMainWindow _window;
        public Fixture(ShippingMainWindow window)
        {
            _window = window;
            Session = (WorkbookSession)typeof(ShippingMainWindow)
                .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Sheet = Session.ActiveSheet;
            string[] headers = ["Region", "Product", "Amount"];
            for (var index = 0; index < headers.Length; index++)
                Sheet.SetCell(CellAddress.Parse($"{(char)('A' + index)}1", Sheet.Id), new TextValue(headers[index]));
            Sheet.SetCell(CellAddress.Parse("A2", Sheet.Id), new TextValue("North"));
            Sheet.SetCell(CellAddress.Parse("A3", Sheet.Id), new TextValue("South"));
            Sheet.SetCell(CellAddress.Parse("B2", Sheet.Id), new TextValue("Hardware"));
            Sheet.SetCell(CellAddress.Parse("B3", Sheet.Id), new TextValue("Software"));
            Sheet.SetCell(CellAddress.Parse("C2", Sheet.Id), new NumberValue(10));
            Sheet.SetCell(CellAddress.Parse("C3", Sheet.Id), new NumberValue(30));
            Pivot = new PivotTableModel
            {
                Name = "SyntheticPivot", CacheId = 1,
                SourceRange = Range("A1", "C3"), TargetRange = Range("E3", "H12"),
            };
            Pivot.RowFields.Add(new PivotFieldModel(0));
            Pivot.ColumnFields.Add(new PivotFieldModel(1));
            Pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
            var cache = new PivotCacheModel
            {
                CacheId = 1, SourceType = PivotCacheSourceType.WorksheetRange,
                SourceSheetName = Sheet.Name, SourceReference = "A1:C3",
            };
            cache.Fields.AddRange(headers.Select(header => new PivotCacheFieldModel(header)));
            Session.Workbook.PivotCaches.Add(cache);
            Sheet.PivotTables.Add(Pivot);
            Session.SelectCell(CellAddress.Parse("E3", Sheet.Id));
            Session.MarkSavedFromHost();
        }

        public WorkbookSession Session { get; }
        public Sheet Sheet { get; }
        public PivotTableModel Pivot { get; }
        public Task? PendingOpener { get; private set; }
        private GridRange Range(string start, string end) =>
            new(CellAddress.Parse(start, Sheet.Id), CellAddress.Parse(end, Sheet.Id));
        public (string Name, string Formula)[] Calculations(bool item) => item
            ? Pivot.CalculatedItems.Select(value => (value.Name, value.Formula)).ToArray()
            : Pivot.CalculatedFields.Select(value => (value.Name, value.Formula)).ToArray();

        public Task<Window> OpenAsync(bool item) => OpenNamedAsync(
            item ? "OpenPivotCalculatedItemDialogAsync" : "OpenPivotCalculatedFieldDialogAsync",
            item ? "PivotCalculatedItemDialog" : "PivotCalculatedFieldDialog");

        public async Task<Window> OpenNamedAsync(string opener, string dialogId)
        {
            if (PendingOpener is { } prior)
                prior.IsCompleted.Should().BeTrue();
            PendingOpener = (Task)typeof(ShippingMainWindow)
                .GetMethod(opener, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, [Pivot])!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            dialog.Owner.Should().BeSameAs(_window);
            AutomationProperties.GetAutomationId(dialog).Should().Be(dialogId);
            return dialog;
        }

        public async Task AwaitClosedAsync()
        {
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
        }

        public async Task SaveAsync(bool item, string name, string formula)
        {
            var dialog = await OpenAsync(item);
            Find<TextBox>(dialog, Prefix(item) + "NameBox").Text = name;
            Find<TextBox>(dialog, Prefix(item) + "FormulaBox").Text = formula;
            Click(dialog, Prefix(item) + "SaveButton");
            await AwaitClosedAsync();
        }

        public Snapshot Capture() => new(Pivot.CalculatedFields.ToArray(), Pivot.CalculatedItems.ToArray(),
            Pivot.RowFields.ToArray(), Pivot.ColumnFields.ToArray(), Session.UndoStackDepth,
            Session.UndoStackVersion, Session.DirtyGeneration, Session.IsDirty);
        public void AssertModel(Snapshot state)
        {
            Pivot.CalculatedFields.Should().Equal(state.Fields);
            Pivot.CalculatedItems.Should().Equal(state.Items);
            Pivot.RowFields.Should().Equal(state.Rows);
            Pivot.ColumnFields.Should().Equal(state.Columns);
        }
        public void AssertUnchanged(Snapshot state)
        {
            AssertModel(state);
            Session.UndoStackDepth.Should().Be(state.UndoDepth);
            Session.UndoStackVersion.Should().Be(state.UndoVersion);
            Session.DirtyGeneration.Should().Be(state.DirtyGeneration);
            Session.IsDirty.Should().Be(state.Dirty);
        }
        public void AssertXlsxReload()
        {
            using var output = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(Session.Workbook, output);
            output.Position = 0;
            var restored = adapter.Load(output).Sheets.Single(sheet => sheet.Name == Sheet.Name)
                .PivotTables.Single(pivot => pivot.Name == Pivot.Name);
            restored.CalculatedFields.Should().Equal(Pivot.CalculatedFields);
            restored.CalculatedItems.Should().Equal(Pivot.CalculatedItems);
        }
    }

    internal sealed record Snapshot(PivotCalculatedFieldModel[] Fields, PivotCalculatedItemModel[] Items,
        PivotFieldModel[] Rows, PivotFieldModel[] Columns, int UndoDepth, long UndoVersion, int DirtyGeneration, bool Dirty);
    internal static T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    internal static void Click(Window dialog, string id) =>
        Find<Button>(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void CloseChildren(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            CloseChildren(child);
            child.Close();
        }
    }
    internal static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}

file static class ShippingPivotCalculatedWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
