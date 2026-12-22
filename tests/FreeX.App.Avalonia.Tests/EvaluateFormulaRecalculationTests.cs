using System.Reflection;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class EvaluateFormulaRecalculationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task EvaluateFormula_RecalculatesManualWorkbookBeforeShowingResult()
    {
        await Session.Dispatch(async () =>
        {
            var (window, sheet) = CreateFixture();
            Window? dialog = null;
            try
            {
                window.Show();
                window.Session.SelectCell(new CellAddress(sheet.Id, 2, 1));
                var opener = InvokeEvaluate(window);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                do
                {
                    dialog = window.OwnedWindows.FirstOrDefault(w => w.IsVisible &&
                        AutomationProperties.GetAutomationId(w) == "EvaluateFormulaDialog");
                    if (dialog is not null)
                        break;
                    await Task.Delay(25);
                } while (DateTimeOffset.UtcNow < deadline);

                dialog.Should().NotBeNull();
                sheet.GetValue(2, 1).Should().Be(new NumberValue(200));
                dialog!.GetVisualDescendants().OfType<TextBlock>()
                    .Should().Contain(text => text.Text != null && text.Text.Contains("200"));
                dialog.Close();
                dialog = null;
                await opener.WaitAsync(TimeSpan.FromSeconds(5));
                window.Session.Workbook.CalculationMode.Should().Be(WorkbookCalculationMode.Manual);
            }
            finally
            {
                dialog?.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EvaluateNonFormula_ShowsSelectionWarning()
    {
        await Session.Dispatch(async () =>
        {
            var (window, sheet) = CreateFixture();
            try
            {
                window.Session.SelectCell(new CellAddress(sheet.Id, 1, 1));
                await InvokeEvaluate(window).WaitAsync(TimeSpan.FromSeconds(5));
                window.StatusTextForTest.Text.Should().Be("Select a cell that contains a formula.");
                sheet.GetValue(2, 1).Should().Be(new NumberValue(200));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private static Task InvokeEvaluate(MainWindow window) =>
        (Task)typeof(MainWindow).GetMethod("ShowEvaluateFormulaDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)!
            .Invoke(window, null)!;

    private static (MainWindow Window, Sheet Sheet) CreateFixture()
    {
        var window = new MainWindow([]);
        var sheet = window.Session.Workbook.AddSheet("EvaluateRecalc");
        window.Session.SelectSheet(sheet.Id);
        void Enter(uint row, string text)
        {
            window.Session.BeginFormulaEdit(new CellAddress(sheet.Id, row, 1));
            window.Session.CommitCellText(text).Success.Should().BeTrue();
        }

        Enter(1, "10");
        Enter(2, "=A1*2");
        sheet.GetValue(2, 1).Should().Be(new NumberValue(20));
        window.Session.ExecuteReviewCommand(new SetCalculationModeCommand(WorkbookCalculationMode.Manual))
            .Success.Should().BeTrue();
        Enter(1, "100");
        sheet.GetValue(2, 1).Should().Be(new NumberValue(20));
        return (window, sheet);
    }
}
