using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class EvaluateFormulaSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EvaluateFormula_UsesPrimaryRangeStartWhenActiveCellDiffers(bool formulaAtStart)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            Window? dialog = null;
            try
            {
                var session = window.Session;
                var sheet = session.ActiveSheet;
                var range = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 4, 4));
                void Enter(CellAddress address, string text)
                {
                    session.BeginFormulaEdit(address);
                    session.CommitCellText(text).Success.Should().BeTrue();
                }

                Enter(range.Start, formulaAtStart ? "=1+2" : "literal");
                Enter(range.End, formulaAtStart ? "literal" : "=1+2");
                window.Show();
                session.SelectRanges(range, [range], range.End);
                session.ActiveCell.Should().Be(range.End);

                var opener = (Task)typeof(MainWindow)
                    .GetMethod("ShowEvaluateFormulaDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)!
                    .Invoke(window, null)!;
                if (formulaAtStart)
                {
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
                    dialog!.GetVisualDescendants().OfType<TextBlock>()
                        .Should().Contain(text => text.Text == $"{sheet.Name}!B2");
                    dialog.Close();
                    dialog = null;
                }

                await opener.WaitAsync(TimeSpan.FromSeconds(5));
                if (!formulaAtStart)
                    window.StatusTextForTest.Text.Should().Be("Select a cell that contains a formula.");
                session.SelectedRange.Should().Be(range);
                session.ActiveCell.Should().Be(range.End);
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
}
