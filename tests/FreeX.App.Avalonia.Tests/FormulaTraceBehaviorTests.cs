using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaTraceBehaviorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TraceUsesActiveCellForBothDirectionsWithinSelection(bool precedents)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 1);
                var start = new CellAddress(sheet.Id, 2, 2);
                var active = new CellAddress(sheet.Id, 3, 3);
                var dependent = new CellAddress(sheet.Id, 1, 4);
                var otherSource = new CellAddress(sheet.Id, 1, 5);
                var otherDependent = new CellAddress(sheet.Id, 3, 4);
                sheet.SetCell(source, new NumberValue(1));
                sheet.SetCell(otherSource, new NumberValue(2));
                sheet.SetCell(start, Cell.FromFormula("A1+1"));
                sheet.SetCell(active, Cell.FromFormula("E1+1"));
                sheet.SetCell(dependent, Cell.FromFormula("B2+1"));
                sheet.SetCell(otherDependent, Cell.FromFormula("C3+1"));
                var selection = new GridRange(start, active);
                window.Session.SelectRanges(selection, [selection], active);
                window.Session.ActiveCell.Should().Be(active);

                Invoke(window, precedents ? "TraceFormulaPrecedents" : "TraceFormulaDependents");
                Arrows(window).Should().ContainSingle().Which.Should().Be(precedents
                    ? new FormulaTraceArrow(otherSource, active, FormulaTraceArrowKind.Precedent)
                    : new FormulaTraceArrow(active, otherDependent, FormulaTraceArrowKind.Dependent));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MovingCellsInvalidatesTracesWhileCopyingLeavesThemVisible()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 1);
                var formula = new CellAddress(sheet.Id, 1, 2);
                var destination = new CellAddress(sheet.Id, 1, 4);
                sheet.SetCell(source, new NumberValue(1));
                sheet.SetCell(formula, Cell.FromFormula("A1+1"));
                window.Session.SelectCell(formula);
                Invoke(window, "TraceFormulaPrecedents");
                var traces = Arrows(window);
                traces.Should().ContainSingle();
                var copy = window.Session.CopySelectedRangeText();
                window.Session.SelectCell(destination);
                var pasted = window.Session.PasteClipboardTextAtActiveCell(copy);
                pasted.Success.Should().BeTrue();
                var invalidate = typeof(MainWindow).GetMethod("InvalidateFormulaTracesAfterEdit", BindingFlags.Instance | BindingFlags.NonPublic)!;
                invalidate.Invoke(window, [pasted]);
                traces.Should().ContainSingle();
                var moved = window.Session.MoveSelectedRangeTo(new GridRange(source, source), new GridRange(destination, destination));
                moved.Success.Should().BeTrue();
                invalidate.Invoke(window, [moved]);
                traces.Should().BeEmpty();
                traces.Add(new FormulaTraceArrow(destination, formula));
                Invoke(window, "UndoLastEdit");
                traces.Should().BeEmpty();
                traces.Add(new FormulaTraceArrow(source, formula));
                Invoke(window, "RedoLastEdit");
                traces.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShiftingCellsClearsStaleTraceArrows(bool insert)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 1);
                var formula = new CellAddress(sheet.Id, 1, 2);
                sheet.SetCell(source, new NumberValue(1));
                sheet.SetCell(formula, Cell.FromFormula("A1+1"));
                window.Session.SelectCell(formula);
                Invoke(window, "TraceFormulaPrecedents");
                Arrows(window).Should().ContainSingle();
                window.Session.SelectCell(source);
                Func<WorkbookWorksheetStructureResult> operation = () => insert
                    ? window.Session.InsertSelectedCells(InsertCellsShiftDirection.Right)
                    : window.Session.DeleteSelectedCells(DeleteCellsShiftDirection.Left);
                typeof(MainWindow).GetMethod("ApplyWorksheetStructureResult", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [operation, "Done", "Failed", false]);
                Arrows(window).Should().BeEmpty();

                Arrows(window).Add(new FormulaTraceArrow(source, formula));
                Invoke(window, "UndoLastEdit");
                Arrows(window).Should().BeEmpty();
                Arrows(window).Add(new FormulaTraceArrow(source, formula));
                Invoke(window, "RedoLastEdit");
                Arrows(window).Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RepeatedTraceExpandsTheFrontierAndReportsWhenExhausted()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                CellAddress Address(uint col) => new(sheet.Id, 1, col);
                sheet.SetCell(Address(1), new NumberValue(1));
                sheet.SetCell(Address(2), Cell.FromFormula("A1+1"));
                sheet.SetCell(Address(3), Cell.FromFormula("B1+1"));
                window.Session.SelectCell(Address(3));

                Invoke(window, "TraceFormulaPrecedents");
                Arrows(window).Should().ContainSingle().Which.Should().Be(new FormulaTraceArrow(Address(2), Address(3)));
                Invoke(window, "TraceFormulaPrecedents");
                Arrows(window).Should().Contain(new FormulaTraceArrow(Address(1), Address(2)));
                Invoke(window, "TraceFormulaPrecedents");
                window.StatusTextForTest.Text.Should().Contain("no more precedent cells");
                Arrows(window).Should().HaveCount(2);

                Invoke(window, "RemoveFormulaTraceArrows");
                window.Session.SelectCell(Address(1));
                Invoke(window, "TraceFormulaDependents");
                Arrows(window).Should().ContainSingle().Which.Kind.Should().Be(FormulaTraceArrowKind.Dependent);
                Invoke(window, "TraceFormulaDependents");
                Arrows(window).Should().HaveCount(2);
                Invoke(window, "TraceFormulaDependents");
                window.StatusTextForTest.Text.Should().Contain("no more dependent cells");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OperationFeedback_RemainsVisibleWithSelectionStatistics()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 1, 1);
                var last = new CellAddress(sheet.Id, 2, 1);
                sheet.SetCell(first, new NumberValue(1));
                sheet.SetCell(last, new NumberValue(2));
                window.Session.SelectRange(new GridRange(first, last));
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Trace complete"]);
                window.StatusTextForTest.Text.Should().Be("Trace complete");
                window.StatusTextForTest.IsVisible.Should().BeTrue();
                var stats = (global::Avalonia.Controls.StackPanel)typeof(MainWindow)
                    .GetField("_selectionStatsPanel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                stats.IsVisible.Should().BeTrue();
                window.Session.SelectCell(first);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.StatusTextForTest.Text.Should().Be("Ready");
                stats.IsVisible.Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TraceError_UsesTheSelectedIssueEvenWhenWorksheetSelectionChanges()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 1);
                var issueAddress = new CellAddress(sheet.Id, 1, 2);
                var other = new CellAddress(sheet.Id, 1, 3);
                sheet.SetCell(source, new NumberValue(1));
                sheet.SetCell(issueAddress, Cell.FromFormula("A1/0"));
                sheet.SetCell(other, Cell.FromFormula("D1/0"));
                var issues = new[] { new FormulaErrorIssue(sheet.Id, sheet.Name, issueAddress, "B1", "#DIV/0!", "=A1/0", "Division by zero") };
                await (Task)typeof(MainWindow).GetMethod("ShowErrorCheckingDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [issues])!;
                var dialog = window.OwnedWindows.Single(child => AutomationProperties.GetAutomationId(child) == "ErrorCheckingDialog");
                var trace = dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "ErrorCheckingTraceErrorButton");
                window.Session.SelectCell(other);
                trace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.ActiveCell.Should().Be(issueAddress);
                Arrows(window).Should().ContainSingle().Which.Should().Be(new FormulaTraceArrow(source, issueAddress));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private static void Invoke(MainWindow window, string method) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);

    private static List<FormulaTraceArrow> Arrows(MainWindow window) =>
        (List<FormulaTraceArrow>)typeof(MainWindow).GetField("_formulaTraceArrows", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(window)!;
}
