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

/// <summary>Natural shipping Finish/overwrite callbacks, model history and the workbook they produce.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingTextToColumnsBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task NewWizard_DefaultsToTabAndSplitsTabSeparatedValues() => Run(async f =>
    {
        f.SetSource("North\t42");
        var before = f.Capture();
        var dialog = await f.OpenAsync();
        Find<CheckBox>(dialog, "TextToColumnsTabBox").IsChecked.Should().BeTrue();
        Find<CheckBox>(dialog, "TextToColumnsCommaBox").IsChecked.Should().BeFalse();
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook => AssertSplit(workbook, "North", 42));
    });

    [Fact]
    public Task Finish_RejectsOutputBeyondLastColumn_AndAllowsCorrectingDestination() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Find<TextBox>(dialog, "TextToColumnsDestinationBox").Text = "XFD3";
        Click(dialog, "TextToColumnsApplyButton");
        await DrainAsync();
        var warning = AssertMessage(dialog, UserMessageIcon.Warning, UserMessageButtons.Ok,
            "TextToColumns_OutsideWorksheetBounds");
        f.AssertUnchanged(before);
        ClickMessage(warning, yes: true);
        await DrainAsync();
        Find<TextBox>(dialog, "TextToColumnsDestinationBox").Text = "C3";
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook => AssertSplit(workbook, "East", 42));
    });

    [Theory]
    [InlineData("destination", "TextToColumns_EnterASingleDestinationCellSuchAsF2", "TextToColumnsDestinationBox")]
    [InlineData("breaks", "TextToColumns_EnterAtLeastOneFixedWidthBreakPosition", "TextToColumnsBreaksBox")]
    [InlineData("delimiter", "TextToColumns_SelectAtLeastOneDelimiter", "TextToColumnsTabBox")]
    [InlineData("custom", "TextToColumns_CustomDelimiterIsRequired", "TextToColumnsOtherCharBox")]
    [InlineData("decimal", "TextToColumns_EnterASingleDecimalSeparator", "TextToColumnsDecimalSeparatorBox")]
    [InlineData("thousands", "TextToColumns_EnterASingleThousandsSeparator", "TextToColumnsThousandsSeparatorBox")]
    [InlineData("skip", "TableLoc_TtcNoColumnsToWrite", "TextToColumnsDestinationBox")]
    public Task InvalidFinish_KeepsTheWorkbookUnchanged_AndTheSameWizardCanBeCorrected(
        string issue, string messageKey, string targetId) => Run(async f =>
    {
        var dialog = await f.OpenCommaAsync();
        switch (issue)
        {
            case "destination": Find<TextBox>(dialog, "TextToColumnsDestinationBox").Text = "not a cell"; break;
            case "breaks":
                Find<RadioButton>(dialog, "TextToColumnsFixedWidthButton").IsChecked = true;
                await ShowStepTwoAsync(dialog);
                Find<TextBox>(dialog, "TextToColumnsBreaksBox").Text = "";
                break;
            case "delimiter": Find<CheckBox>(dialog, "TextToColumnsCommaBox").IsChecked = false; break;
            case "custom":
                // WPF checks Other's empty editor even when another delimiter remains selected.
                Find<CheckBox>(dialog, "TextToColumnsOtherBox").IsChecked = true;
                Find<TextBox>(dialog, "TextToColumnsOtherCharBox").Text = "";
                break;
            case "decimal": Find<TextBox>(dialog, "TextToColumnsDecimalSeparatorBox").Text = ".."; break;
            case "thousands": Find<TextBox>(dialog, "TextToColumnsThousandsSeparatorBox").Text = ",,"; break;
            case "skip":
                await SetFormatAsync(dialog, 0, "Skip");
                await SetFormatAsync(dialog, 1, "Skip");
                break;
        }
        var before = f.Capture();
        Click(dialog, "TextToColumnsApplyButton");
        await DrainAsync();
        var warning = AssertMessage(dialog, UserMessageIcon.Warning, UserMessageButtons.Ok, messageKey);
        warning.Title.Should().Be(dialog.Title);
        dialog.IsVisible.Should().BeTrue();
        f.PendingOpener!.IsCompleted.Should().BeFalse();
        f.AssertUnchanged(before);
        ClickMessage(warning, yes: true);
        await DrainAsync();
        var target = Find<Control>(dialog, targetId);
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(target);
        target.IsEffectivelyVisible.Should().BeTrue("validation must reveal the step containing the invalid field");
        if (target is TextBox input)
        {
            input.SelectionStart.Should().Be(0);
            input.SelectionEnd.Should().Be(input.Text!.Length);
        }
        f.AssertUnchanged(before);

        // NoColumnsToWrite is an Avalonia guard, not a claim that WPF warns for all-Skip input.
        await NavigateToFormatsAsync(dialog);
        Find<RadioButton>(dialog, "TextToColumnsDelimitedButton").IsChecked = true;
        Find<CheckBox>(dialog, "TextToColumnsCommaBox").IsChecked = true;
        Find<CheckBox>(dialog, "TextToColumnsOtherBox").IsChecked = false;
        Find<TextBox>(dialog, "TextToColumnsDestinationBox").Text = "C3";
        Find<TextBox>(dialog, "TextToColumnsDecimalSeparatorBox").Text = ".";
        Find<TextBox>(dialog, "TextToColumnsThousandsSeparatorBox").Text = ",";
        await SetFormatAsync(dialog, 0, "General");
        await SetFormatAsync(dialog, 1, "General");
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook => AssertSplit(workbook, "East", 42));
    });

    [Fact]
    public Task Cancel_DiscardsEditedOptionsDestinationAndFormats() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Find<TextBox>(dialog, "TextToColumnsDestinationBox").Text = "F4";
        Find<CheckBox>(dialog, "TextToColumnsSpaceBox").IsChecked = true;
        await SetFormatAsync(dialog, 0, "Text");
        Click(dialog, "TextToColumnsCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task Finish_OverwriteNo_ClosesWithoutChangingCellsOrHistory() => Run(async f =>
    {
        f.Sheet.SetCell(Address(f.Sheet, "C3"), new TextValue("keep existing destination"));
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Click(dialog, "TextToColumnsApplyButton");
        await DrainAsync();
        var question = AssertOverwrite(dialog);
        f.AssertUnchanged(before);
        ClickMessage(question, yes: false);
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task Finish_QuotedAndConsecutiveDelimiters_ProducesUndoablePersistedCells() => Run(async f =>
    {
        f.SetSource("\"North, East\",,42");
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Find<CheckBox>(dialog, "TextToColumnsTreatConsecutiveBox").IsChecked = true;
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook => AssertSplit(workbook, "North, East", 42));
    });

    [Fact]
    public Task Finish_TextDateSkipFormulaAndAdvancedNumbers_PersistTheirIntendedTypes() => Run(async f =>
    {
        f.SetSource("0012;1.234,5-;03/04/2026;ignored;=1+2");
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Find<CheckBox>(dialog, "TextToColumnsCommaBox").IsChecked = false;
        Find<CheckBox>(dialog, "TextToColumnsSemicolonBox").IsChecked = true;
        await DrainAsync();
        await SetFormatAsync(dialog, 0, "Text");
        await SetFormatAsync(dialog, 2, "Date");
        Find<ComboBox>(dialog, "TextToColumnsDateFormatBox").SelectedIndex = 1; // WPF/shared order: DMY.
        await SetFormatAsync(dialog, 3, "Skip");
        Find<TextBox>(dialog, "TextToColumnsDecimalSeparatorBox").Text = ",";
        Find<TextBox>(dialog, "TextToColumnsThousandsSeparatorBox").Text = ".";
        Find<CheckBox>(dialog, "TextToColumnsTrailingMinusBox").IsChecked = true;
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook =>
        {
            var sheet = workbook.Sheets.Single(s => s.Name == "Conversion");
            sheet.GetValue(Address(sheet, "C3")).Should().Be(new TextValue("0012"));
            sheet.GetValue(Address(sheet, "D3")).Should().Be(new NumberValue(-1234.5));
            sheet.GetValue(Address(sheet, "E3")).Should().Be(DateTimeValue.FromDateTime(new DateTime(2026, 4, 3)));
            sheet.GetCell(Address(sheet, "F3"))!.FormulaText.Should().Be("1+2");
            sheet.GetValue(Address(sheet, "G3")).Should().BeOfType<BlankValue>();
        });
    });

    [Fact]
    public Task Finish_FixedWidth_TrimsGeneralPaddingAndPreservesExplicitTextPadding() => Run(async f =>
    {
        f.SetSource("  cat    dog  ");
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Find<RadioButton>(dialog, "TextToColumnsFixedWidthButton").IsChecked = true;
        await ShowStepTwoAsync(dialog);
        Find<TextBox>(dialog, "TextToColumnsBreaksBox").Text = "7";
        await DrainAsync();
        await NavigateToFormatsAsync(dialog);
        await SetFormatAsync(dialog, 1, "Text");
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook =>
        {
            var sheet = workbook.Sheets.Single(s => s.Name == "Conversion");
            sheet.GetValue(Address(sheet, "C3")).Should().Be(new TextValue("cat"));
            sheet.GetValue(Address(sheet, "D3")).Should().Be(new TextValue("  dog  "));
        });
    });

    [Fact]
    public Task Finish_InteriorBlankSource_DoesNotEraseTheCorrespondingDestinationRow() => Run(async f =>
    {
        f.SetSource("East,42", null, "West,7");
        f.Sheet.SetCell(Address(f.Sheet, "C4"), new TextValue("preserve blank source row"));
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Click(dialog, "TextToColumnsApplyButton");
        await DrainAsync();
        // The WPF path skips a blank source row, so this sentinel is not an overwrite target.
        dialog.OwnedWindows.Should().BeEmpty();
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndXlsxAsync(before, workbook =>
        {
            AssertSplit(workbook, "East", 42);
            var sheet = workbook.Sheets.Single(s => s.Name == "Conversion");
            sheet.GetValue(Address(sheet, "C4")).Should().Be(new TextValue("preserve blank source row"));
            sheet.GetValue(Address(sheet, "C5")).Should().Be(new TextValue("West"));
            sheet.GetValue(Address(sheet, "D5")).Should().Be(new NumberValue(7));
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Finish_GroupedSheets_ConfirmsConflictsOnEverySheet_AndReadsEachSheetsOwnSource(bool accept) => Run(async f =>
    {
        f.GroupSourceAndPeer();
        f.Peer.SetCell(Address(f.Peer, "C3"), new TextValue("peer-only overwrite"));
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Click(dialog, "TextToColumnsApplyButton");
        await DrainAsync();
        var question = AssertOverwrite(dialog);
        f.AssertUnchanged(before);
        ClickMessage(question, yes: accept);
        await f.AwaitClosedAsync();
        if (!accept)
        {
            f.AssertUnchanged(before);
            return;
        }
        await f.AssertHistoryAndXlsxAsync(before, workbook =>
        {
            AssertSplit(workbook, "East", 42);
            AssertSplit(workbook, "West", 7, "Peer");
        });
    });

    [Fact]
    public Task Finish_ReplacesThePriorRepeatFactory_AndReplaysTheOriginalSourceAndDestination() => Run(async f =>
    {
        // WPF captures currentRange + dialog.Result; repeat re-reads that original range, not selection.
        f.Session.ExecuteRepeatableCommandPreservingSelection(() => new EditCellsCommand(f.Sheet.Id,
            [(Address(f.Sheet, "G1"), Cell.FromValue(new TextValue("prior repeat action")))])).Success.Should().BeTrue();
        var before = f.Capture();
        var dialog = await f.OpenCommaAsync();
        Click(dialog, "TextToColumnsApplyButton");
        await f.AwaitClosedAsync();
        AssertSplit(f.Session.Workbook, "East", 42);
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        f.SetSource("South,9"); // Fixture change: keep the previous repeat action untouched.
        f.Session.SelectCell(Address(f.Sheet, "G4"));
        f.Session.RepeatLastAction().Success.Should().BeTrue();
        await DrainAsync();
        AssertSplit(f.Session.Workbook, "South", 9);
        f.Sheet.GetValue(Address(f.Sheet, "G4")).Should().BeOfType<BlankValue>();
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 2);
        f.AssertXlsx(workbook => AssertSplit(workbook, "South", 9));
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        AssertSplit(f.Session.Workbook, "East", 42);
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        AssertSplit(f.Session.Workbook, "South", 9);
        f.AssertXlsx(workbook => AssertSplit(workbook, "South", 9));
    });

    private static async Task SetFormatAsync(Window dialog, int column, string format)
    {
        Find<ComboBox>(dialog, "TextToColumnsFormatColumnBox").SelectedIndex = column;
        await DrainAsync();
        Find<RadioButton>(dialog, "TextToColumnsFormat" + format + "Button").IsChecked = true;
        await DrainAsync();
    }

    private static async Task NavigateToFormatsAsync(Window dialog)
    {
        var next = Find<Button>(dialog, "TextToColumnsNextButton");
        for (var i = 0; i < 2 && next.IsEnabled; i++)
        {
            Click(dialog, "TextToColumnsNextButton");
            dialog.UpdateLayout();
            await DrainAsync();
        }
        next.IsEnabled.Should().BeFalse();
    }

    private static async Task ShowStepTwoAsync(Window dialog)
    {
        // A never-visible GroupBox has not instantiated its template/content in the visual tree.
        Click(dialog, "TextToColumnsBackButton");
        dialog.UpdateLayout();
        await DrainAsync();
        Find<Button>(dialog, "TextToColumnsNextButton").IsEnabled.Should().BeTrue();
    }

    private static AvaloniaUserMessageDialog AssertMessage(Window dialog, UserMessageIcon icon,
        UserMessageButtons buttons, string key)
    {
        var message = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        message.Owner.Should().BeSameAs(dialog);
        message.MessageIcon.Should().Be(icon);
        message.MessageButtons.Should().Be(buttons);
        message.GetVisualDescendants().OfType<TextBlock>().Select(b => b.Text).Should().Contain(UiText.Get(key));
        return message;
    }

    private static AvaloniaUserMessageDialog AssertOverwrite(Window dialog)
    {
        var question = AssertMessage(dialog, UserMessageIcon.Question, UserMessageButtons.YesNo,
            "MainWindowMessage_TextToColumnsReplaceDataPrompt");
        question.Title.Should().Be(UiText.Get("MainWindowMessage_TextToColumnsTitle"));
        return question;
    }

    private static void ClickMessage(AvaloniaUserMessageDialog message, bool yes) =>
        message.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault == yes)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void AssertSplit(Workbook workbook, string text, double number, string name = "Conversion")
    {
        var sheet = workbook.Sheets.Single(s => s.Name == name);
        sheet.GetValue(Address(sheet, "C3")).Should().Be(new TextValue(text));
        sheet.GetValue(Address(sheet, "D3")).Should().Be(new NumberValue(number));
    }

    private static Task Run(Func<WizardFixture, Task> test) => Headless.Dispatch(async () =>
    {
        typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", true)!
            .GetMethod("Install", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        using var directory = new TestTemporaryDirectory("freex-shipping-text-to-columns-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        WizardFixture? fixture = null;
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
            fixture = new WizardFixture(window);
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

    private sealed class WizardFixture
    {
        private readonly ShippingMainWindow _window;
        private readonly string _untouched;
        public WizardFixture(ShippingMainWindow window)
        {
            _window = window;
            Session = (WorkbookSession)typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Sheet = Session.Workbook.AddSheet("Conversion");
            Peer = Session.Workbook.AddSheet("Peer");
            var untouched = Session.Workbook.AddSheet("Untouched");
            untouched.SetCell(Address(untouched, "A1"), new TextValue("neither grouped nor converted"));
            Sheet.SetCell(Address(Sheet, "H8"), new TextValue("neighbor sentinel"));
            Sheet.SetCell(Address(Sheet, "H7"), Cell.FromFormula("1+2"));
            Peer.SetCell(Address(Peer, "A1"), new TextValue("West,7"));
            Session.SelectSheet(Sheet.Id);
            SetSource("East,42");
            _untouched = Cells(untouched, Session.Workbook);
        }
        public WorkbookSession Session { get; }
        public Sheet Sheet { get; }
        public Sheet Peer { get; }
        public Task? PendingOpener { get; private set; }
        public void SetSource(params string?[] rows)
        {
            for (var i = 0; i < rows.Length; i++)
                if (rows[i] is { } text) Sheet.SetCell(new CellAddress(Sheet.Id, (uint)i + 1, 1), new TextValue(text));
            Session.SelectRange(new GridRange(Address(Sheet, "A1"), new CellAddress(Sheet.Id, (uint)rows.Length, 1)));
        }
        public void GroupSourceAndPeer()
        {
            Session.SelectSheetFromTab(Peer.Id, selectRange: false, toggle: true);
            Session.SelectSheetPreservingGroup(Sheet.Id);
            Session.GetCurrentGroupedEditSheetIds().Should().BeEquivalentTo(new[] { Sheet.Id, Peer.Id });
        }
        public async Task<Window> OpenCommaAsync()
        {
            var dialog = await OpenAsync();
            Find<CheckBox>(dialog, "TextToColumnsTabBox").IsChecked = false;
            Find<CheckBox>(dialog, "TextToColumnsCommaBox").IsChecked = true;
            await DrainAsync();
            return dialog;
        }

        public async Task<Window> OpenAsync()
        {
            PendingOpener = (Task)typeof(ShippingMainWindow).GetMethod("ShowTextToColumnsDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, null)!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be("TextToColumnsDialog");
            dialog.Owner.Should().BeSameAs(_window);
            PendingOpener.IsCompleted.Should().BeFalse();
            await NavigateToFormatsAsync(dialog);
            Find<TextBox>(dialog, "TextToColumnsDestinationBox").Text = "C3";
            return dialog;
        }
        public async Task AwaitClosedAsync()
        {
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
        }
        public Snapshot Capture() => new(AllCells(Session.Workbook), Session.UndoStackDepth, Session.UndoStackVersion,
            Session.IsDirty, Session.DirtyGeneration, Session.SelectedRange, Session.ActiveCell,
            string.Join(",", Session.GetCurrentGroupedEditSheetIds()));
        public void AssertUnchanged(Snapshot before) => Capture().Should().Be(before);
        public async Task AssertHistoryAndXlsxAsync(Snapshot before, Action<Workbook> assertAccepted)
        {
            assertAccepted(Session.Workbook);
            Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
            var accepted = AllCells(Session.Workbook);
            AssertXlsx(assertAccepted);
            Session.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            AllCells(Session.Workbook).Should().Be(before.Cells);
            Session.UndoStackDepth.Should().Be(before.UndoDepth);
            Session.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            AllCells(Session.Workbook).Should().Be(accepted);
            assertAccepted(Session.Workbook);
            AssertXlsx(assertAccepted);
        }
        public void AssertXlsx(Action<Workbook> assertAccepted)
        {
            using var stream = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(Session.Workbook, stream);
            stream.Length.Should().BeGreaterThan(0);
            stream.Position = 0;
            var loaded = adapter.Load(stream);
            assertAccepted(loaded);
            // XLSX rebuilds the style table; compare resolved styles, retaining exact IDs for live history.
            Cells(loaded.Sheets.Single(s => s.Name == "Untouched"), loaded).Should().Be(_untouched);
            loaded.Sheets.Single(s => s.Name == "Conversion").GetValue(new CellAddress(
                loaded.Sheets.Single(s => s.Name == "Conversion").Id, 8, 8)).Should().Be(new TextValue("neighbor sentinel"));
            var sourceSheet = loaded.Sheets.Single(s => s.Name == "Conversion");
            sourceSheet.GetCell(Address(sourceSheet, "H7"))!.FormulaText.Should().Be("1+2");
        }
    }

    private sealed record Snapshot(string Cells, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration,
        GridRange Selection, CellAddress ActiveCell, string GroupedSheets);
    private static string AllCells(Workbook workbook) => JsonSerializer.Serialize(workbook.Sheets.Select(sheet => new { sheet.Name, Cells = Cells(sheet) }));
    private static string Cells(Sheet sheet, Workbook? styleWorkbook = null) => JsonSerializer.Serialize(
        from row in Enumerable.Range(1, 8)
        from col in Enumerable.Range(1, 8)
        let cell = sheet.GetCell((uint)row, (uint)col)
        select cell is null ? null : new
        {
            cell.FormulaText, Value = cell.FormulaText is null ? JsonSerializer.Serialize(cell.Value, cell.Value.GetType()) : null,
            Style = styleWorkbook is null ? (object)cell.StyleId : styleWorkbook.GetStyle(cell.StyleId),
            cell.QuotePrefix, cell.ArrayMode, cell.LegacyArrayRows, cell.LegacyArrayCols,
        });
    private static CellAddress Address(Sheet sheet, string reference) => CellAddress.Parse(reference, sheet.Id);
    private static T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    private static void Click(Window dialog, string id) => Find<Button>(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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

file static class ShippingTextToColumnsWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
}
