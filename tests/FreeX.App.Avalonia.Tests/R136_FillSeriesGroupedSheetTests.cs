using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Free.Shared.Shell.Avalonia;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// R136 (parity gap): the Avalonia shell's Fill ▸ Series dialog (<c>ShowFillSeriesDialogAsync</c> in
/// MainWindow.FillSeries.cs) built its <c>EditCellsCommand</c> against ONLY the active sheet, unlike
/// the WPF host's <c>FillSeriesMenuItem_Click</c> (MainWindow.HomeEditing.cs), which fans the same
/// computed edits out to every sheet <c>CurrentGroupedEditSheetIds()</c> returns via
/// <c>GroupedEditCellsCommand</c> when sheet tabs are grouped. With multiple sheets grouped, the same
/// Fill ▸ Series gesture therefore filled every grouped sheet on Windows but only the active sheet on
/// Linux/macOS -- a functional divergence that silently produces different workbooks between shells.
///
/// The fix builds the same <c>GroupedEditCellsCommand</c> fan-out in the Avalonia dialog's OK handler,
/// gated on <c>_session.GetCurrentGroupedEditSheetIds()</c> (mirrors <c>EditCellsCommand</c> byte-for-byte
/// in the single/ungrouped-sheet case, matching R130's established grouped-sheet test pattern).
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class R136_FillSeriesGroupedSheetTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task GroupedAutoFill_CarriesValidationLinksAndNotesAndRestoresThemOnUndo()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var active = window.Session.ActiveSheet;
                var other = window.Session.Workbook.AddSheet("Other");
                CellAddress At(Sheet sheet, uint row) => new(sheet.Id, row, 1);
                var seed = At(active, 1);
                active.SetCell(seed, new TextValue("Item 1"));
                active.Hyperlinks[seed] = "https://example.com";
                active.Comments[seed] = "Source note";
                active.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(seed, seed), Type = DvType.List, Formula1 = "Yes,No"
                });
                other.Comments[At(other, 3)] = "Previous note";
                var result = window.Session.ExecuteReviewCommand(new GroupedAutofillCommand(
                    active.Id, [active.Id, other.Id],
                    [(new GridRange(seed, seed), new GridRange(At(active, 2), At(active, 3)))]));
                result.Success.Should().BeTrue();
                other.Hyperlinks[At(other, 2)].Should().Be("https://example.com");
                other.Comments[At(other, 3)].Should().Be("Source note");
                var second = At(other, 2);
                other.DataValidations.Should().Contain(rule => rule.AppliesTo.Contains(second) && rule.Formula1 == "Yes,No");
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                other.Comments[At(other, 3)].Should().Be("Previous note");
                other.Hyperlinks.Should().NotContainKey(At(other, 2));
                other.DataValidations.Should().BeEmpty();
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GroupedAutoFill_ProtectedDestination_RollsBackActiveSheet()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var active = window.Session.ActiveSheet;
                var other = window.Session.Workbook.AddSheet("Other");
                active.SetCell(new CellAddress(active.Id, 1, 1), new NumberValue(1));
                other.IsProtected = true;
                var source = new GridRange(new CellAddress(active.Id, 1, 1), new CellAddress(active.Id, 1, 1));
                var destination = new GridRange(new CellAddress(active.Id, 2, 1), new CellAddress(active.Id, 3, 1));
                var result = window.Session.ExecuteReviewCommand(new GroupedAutofillCommand(
                    active.Id, [active.Id, other.Id], [(source, destination)]));

                result.Success.Should().BeFalse();
                active.GetCell(new CellAddress(active.Id, 2, 1)).Should().BeNull();
                other.GetCell(new CellAddress(other.Id, 2, 1)).Should().BeNull();
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillSeries_GroupedAutoFill_CopiesShiftedFormulasAndFormattingFromActiveSheet()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var active = window.Session.ActiveSheet;
                var other = window.Session.Workbook.AddSheet("Other");
                var style = window.Session.Workbook.RegisterStyle(new CellStyle { Bold = true });
                var seed = Cell.FromFormula("B1*2");
                seed.StyleId = style;
                active.SetCell(new CellAddress(active.Id, 1, 1), seed);
                window.Session.SelectAllVisibleSheets();
                window.Session.SelectRange(new GridRange(
                    new CellAddress(active.Id, 1, 1), new CellAddress(active.Id, 3, 1)));

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();
                var dialog = window.OwnedWindows.OfType<Window>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesDialog");
                dialog.GetVisualDescendants().OfType<RadioButton>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesAutoFillButton").IsChecked = true;
                dialog.GetVisualDescendants().OfType<Button>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesOkButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;

                var copied = other.GetCell(new CellAddress(other.Id, 3, 1))!;
                copied.FormulaText.Should().Be("B3*2");
                copied.StyleId.Should().Be(style);
                other.GetCell(new CellAddress(other.Id, 1, 1)).Should().BeNull();
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                other.GetCell(new CellAddress(other.Id, 3, 1)).Should().BeNull();
                active.GetCell(new CellAddress(active.Id, 3, 1)).Should().BeNull();
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillSeries_GroupedAutoFill_UsesActiveSheetSeedForEverySheet()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var active = window.Session.ActiveSheet;
                var other = window.Session.Workbook.AddSheet("Other");
                active.SetCell(new CellAddress(active.Id, 1, 1), new TextValue("Item 1"));
                window.Session.SelectAllVisibleSheets();
                window.Session.SelectRange(new GridRange(
                    new CellAddress(active.Id, 1, 1), new CellAddress(active.Id, 3, 1)));

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();
                var dialog = window.OwnedWindows.OfType<Window>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesDialog");
                dialog.GetVisualDescendants().OfType<RadioButton>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesAutoFillButton").IsChecked = true;
                dialog.GetVisualDescendants().OfType<Button>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesOkButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;

                active.GetValue(2, 1).Should().Be(new TextValue("Item 2"));
                other.GetValue(2, 1).Should().Be(new TextValue("Item 2"));
                other.GetValue(3, 1).Should().Be(new TextValue("Item 3"));
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                other.GetValue(2, 1).Should().Be(BlankValue.Instance);
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillSeries_AutoFillTextSeed_OpensAndContinuesSeries()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item 1"));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 1)));

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();
                var dialog = window.OwnedWindows.OfType<Window>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesDialog");
                var autoFillButton = dialog.GetVisualDescendants().OfType<RadioButton>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesAutoFillButton");
                autoFillButton.IsChecked = true;
                var okButton = dialog.GetVisualDescendants().OfType<Button>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesOkButton");
                okButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;

                sheet.GetValue(2, 1).Should().Be(new TextValue("Item 2"));
                sheet.GetValue(3, 1).Should().Be(new TextValue("Item 3"));
                window.OwnedWindows.Should().BeEmpty();
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillSeries_AutoFillFormula_CopiesFormattingAndShiftsReferences()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var style = window.Session.Workbook.RegisterStyle(new CellStyle { Bold = true });
                var seed = Cell.FromFormula("B1*2");
                seed.StyleId = style;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), seed);
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(7));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1)));

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();
                var dialog = window.OwnedWindows.OfType<Window>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesDialog");
                dialog.GetVisualDescendants().OfType<RadioButton>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesAutoFillButton").IsChecked = true;
                dialog.GetVisualDescendants().OfType<Button>().Single(
                    candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesOkButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;

                var second = sheet.GetCell(new CellAddress(sheet.Id, 2, 1))!;
                second.FormulaText.Should().Be("B2*2");
                second.StyleId.Should().Be(style);
                sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.FormulaText.Should().Be("B3*2");
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetCell(new CellAddress(sheet.Id, 2, 1)).Should().BeNull();
                sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.FormulaText.Should().Be("B1*2");
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillSeries_UnsupportedBlankSeed_ShowsWarningWithoutOpeningDialog()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 1)));

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();

                var warning = window.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
                warning.MessageIcon.Should().Be(Free.Shared.AppServices.UserMessageIcon.Warning);
                warning.GetVisualDescendants().OfType<TextBlock>()
                    .Select(block => block.Text)
                    .Should().Contain(UiText.Get("FillSeriesStep_SelectNumericOrDateStartMessage"));
                window.OwnedWindows.OfType<Window>()
                    .Should().NotContain(candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesDialog");

                warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillSeries_GroupedSheets_FillsEveryGroupedSheetWithTheSameValues()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();

                var sheet1 = window.Session.Workbook.Sheets[0];
                var sheet2 = window.Session.Workbook.AddSheet("FillSeriesGroupedFanout");

                // Seed B2 on sheet1 with a number BEFORE grouping (and while ungrouped) -- committing
                // a cell edit WHILE sheets are grouped mirrors the write onto every other grouped sheet
                // (real Excel grouped-edit semantics), which would defeat the "only sheet1 has a seed"
                // premise this test depends on to prove the fan-out is the Fill Series command itself.
                window.Session.SelectSheet(sheet1.Id);
                window.Session.BeginFormulaEdit(new CellAddress(sheet1.Id, 2, 2));
                window.Session.CommitCellText("1").Success.Should().BeTrue();

                window.Session.SelectAllVisibleSheets();
                window.Session.IsWorkbookGrouped.Should().BeTrue();
                window.Session.ActiveSheet.Id.Should().Be(sheet1.Id);

                // B2:B4 -- default dialog options (Series in Columns i.e. fill down, Linear, Step 1)
                // reseed at B2 (=1) and fill B3=2, B4=3.
                var range = new GridRange(new CellAddress(sheet1.Id, 2, 2), new CellAddress(sheet1.Id, 4, 2));
                window.Session.SelectRange(range);

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();

                var dialog = window.OwnedWindows.OfType<Window>().Single(
                    w => AutomationProperties.GetAutomationId(w) == "FillSeriesDialog");
                var okButton = dialog.GetVisualDescendants()
                    .OfType<Button>()
                    .First(candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesOkButton");
                okButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;

                window.OwnedWindows.Should().BeEmpty("the dialog must close after a successful fill");

                sheet1.GetValue(3, 2).Should().Be(new NumberValue(2), "the active grouped sheet must be filled");
                sheet1.GetValue(4, 2).Should().Be(new NumberValue(3), "the active grouped sheet must be filled");

                // THE DEFECT (pre-fix): only sheet1 (the active sheet) was filled; sheet2 was left
                // completely untouched despite being part of the same grouped-sheet edit.
                sheet2.GetValue(3, 2).Should().Be(
                    new NumberValue(2),
                    "the non-active grouped sheet must ALSO be filled, matching the WPF host's " +
                    "CurrentGroupedEditSheetIds() fan-out for FillSeriesMenuItem_Click");
                sheet2.GetValue(4, 2).Should().Be(new NumberValue(3), "the non-active grouped sheet must ALSO be filled");
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }

            return true;
        }, CancellationToken.None);
    }

    // No-regression sibling: the ordinary UNGROUPED case must be entirely unaffected -- Fill Series
    // still fills only the active sheet, and a second, unrelated sheet is left completely untouched.
    [Fact]
    public async Task FillSeries_Ungrouped_StillFillsOnlyTheActiveSheet()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();

                var sheet1 = window.Session.Workbook.Sheets[0];
                var sheet2 = window.Session.Workbook.AddSheet("FillSeriesUngroupedFixture");

                window.Session.SelectSheet(sheet1.Id);
                window.Session.IsWorkbookGrouped.Should().BeFalse();
                window.Session.BeginFormulaEdit(new CellAddress(sheet1.Id, 2, 2));
                window.Session.CommitCellText("1").Success.Should().BeTrue();

                var range = new GridRange(new CellAddress(sheet1.Id, 2, 2), new CellAddress(sheet1.Id, 4, 2));
                window.Session.SelectRange(range);

                var task = window.ShowFillSeriesDialogForTestAsync();
                await DrainInputAsync();

                var dialog = window.OwnedWindows.OfType<Window>().Single(
                    w => AutomationProperties.GetAutomationId(w) == "FillSeriesDialog");
                var okButton = dialog.GetVisualDescendants()
                    .OfType<Button>()
                    .First(candidate => AutomationProperties.GetAutomationId(candidate) == "FillSeriesOkButton");
                okButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await DrainInputAsync();
                await task;

                window.OwnedWindows.Should().BeEmpty("the dialog must close after a successful fill");

                sheet1.GetValue(3, 2).Should().Be(new NumberValue(2));
                sheet1.GetValue(4, 2).Should().Be(new NumberValue(3));

                sheet2.GetValue(3, 2).Should().Be(BlankValue.Instance, "an ungrouped, unrelated sheet must not be touched by Fill Series");
                sheet2.GetValue(4, 2).Should().Be(BlankValue.Instance, "an ungrouped, unrelated sheet must not be touched by Fill Series");
            }
            finally
            {
                CloseWindowAndOwnedDialogs(window);
            }

            return true;
        }, CancellationToken.None);
    }

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private static void CloseWindowAndOwnedDialogs(Window window)
    {
        foreach (var owned in window.OwnedWindows.OfType<Window>().ToArray())
        {
            try { owned.Close(); } catch { /* best effort: never mask the real test failure */ }
        }

        try
        {
            (window as MainWindow)?.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        catch { /* best effort */ }
    }
}
