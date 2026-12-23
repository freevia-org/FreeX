using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class FormulaAuditPendingEditTests
{
    private static readonly HeadlessUnitTestSession Session = AvaloniaParityCaptureSession.Session;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task Audit_CommitsPendingFormulaBeforeInspecting(bool evaluate, bool inline) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            var sheet = window.Session.ActiveSheet;
            var address = window.Session.ActiveCell;
            if (inline)
                window.BeginInlineCellEditForTest(address, "=1/0", 4);
            else
                window.BeginFormulaEditForTest(address, "=1/0");

            var audit = RunAudit(window, evaluate);
            sheet.GetCell(address)!.FormulaText.Should().Be("1/0");
            window.Session.FormulaEditAddress.Should().BeNull();
            var dialogId = evaluate ? "EvaluateFormulaDialog" : "ErrorCheckingDialog";
            var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == dialogId);
            dialog.Close();
            await audit;
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Audit_DuringPointModePreservesEdit(bool evaluate) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            window.Show();
            var address = window.Session.ActiveCell;
            window.BeginFormulaPointModeEditForTest(address, "=SUM(");
            await RunAudit(window, evaluate);
            window.Session.FormulaEditAddress.Should().Be(address);
            window.FormulaBoxTextForTest.Should().Be("=SUM(");
            window.FormulaPointModeForTest.Should().BeTrue();
            window.OwnedWindows.Should().BeEmpty();
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Audit_RejectedInlineEditRemainsAvailableForCorrection(bool evaluate) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.ActiveSheet;
            var address = window.Session.ActiveCell;
            sheet.SetCell(address, new NumberValue(5));
            sheet.DataValidations.Add(new DataValidation
            {
                AppliesTo = new GridRange(address, address),
                Type = DvType.WholeNumber,
                Operator = DvOperator.Between,
                Formula1 = "1",
                Formula2 = "10",
                AlertStyle = DvAlertStyle.Stop,
                ShowErrorMessage = true,
            });
            window.BeginInlineCellEditForTest(address, "99", 2);
            await RunAudit(window, evaluate);
            sheet.GetValue(address).Should().Be(new NumberValue(5));
            window.Session.FormulaEditAddress.Should().Be(address);
            window.InlineCellEditorTextForTest.Should().Be("99");
            window.OwnedWindows.Should().BeEmpty();
        }
        finally
        {
            Close(window);
        }
        return true;
    }, CancellationToken.None);

    private static Task RunAudit(MainWindow window, bool evaluate) => evaluate
        ? window.EvaluateFormulaForTestAsync()
        : window.CheckFormulaErrorsForTestAsync();

    private static void Close(MainWindow window)
    {
        foreach (var owned in window.OwnedWindows.ToArray())
            if (owned.IsVisible)
                owned.Close();
        window.AllowCloseWithoutDirtyPromptForParityCapture();
        if (window.IsVisible)
            window.Close();
    }
}
