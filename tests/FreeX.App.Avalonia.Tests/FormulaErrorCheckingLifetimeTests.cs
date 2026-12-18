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
public sealed class FormulaErrorCheckingLifetimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task EditFormula_OpensEditorAndReplacingWorkbookClosesAllStaleChecks()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(address, Cell.FromFormula("1/0"));
                var issues = new[] { new FormulaErrorIssue(sheet.Id, sheet.Name, address, "B2", "#DIV/0!", "=1/0", "Division by zero") };
                var show = typeof(MainWindow).GetMethod("ShowErrorCheckingDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)show.Invoke(window, [issues])!;
                await (Task)show.Invoke(window, [issues])!;
                var dialogs = window.OwnedWindows
                    .Where(child => AutomationProperties.GetAutomationId(child) == "ErrorCheckingDialog").ToArray();
                dialogs.Should().HaveCount(2);
                var edit = dialogs[0].GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "ErrorCheckingEditFormulaButton");
                edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.FormulaEditAddress.Should().Be(address);
                var formulaBox = (TextBox)typeof(MainWindow)
                    .GetField("_formulaBox", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                formulaBox.Text.Should().Be("=1/0");
                formulaBox.Text = "=2+2";
                var commit = typeof(MainWindow).GetMethod("CommitFormulaBox", BindingFlags.Instance | BindingFlags.NonPublic)!;
                ((bool)commit.Invoke(window, null)!).Should().BeTrue();
                sheet.GetCell(address)!.FormulaText.Should().Be("2+2");

                window.ReplaceSession(new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: false));
                dialogs.Should().OnlyContain(dialog => !dialog.IsVisible);
                window.OwnedWindows.Should().NotContain(dialog =>
                    AutomationProperties.GetAutomationId(dialog) == "ErrorCheckingDialog");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
