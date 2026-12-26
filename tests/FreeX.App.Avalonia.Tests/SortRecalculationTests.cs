using System.Reflection;
using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SortRecalculationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SuccessfulSort_RecalculatesDirtyFormulaOutsideSortedRange(bool custom) =>
        Session.Dispatch(() =>
        {
            var fixture = CreateFixture();
            try
            {
                InvokeSort(fixture.Window, fixture.Range, custom);
                fixture.Sheet.GetValue(1, 1).Should().Be(new NumberValue(10));
                fixture.Sheet.GetValue(fixture.Formula).Should().Be(new NumberValue(200));
                fixture.Window.Session.Workbook.CalculationMode.Should().Be(WorkbookCalculationMode.Manual);
            }
            finally
            {
                Close(fixture.Window);
            }
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RejectedSort_DoesNotRecalculateDirtyFormula(bool custom) =>
        Session.Dispatch(() =>
        {
            var fixture = CreateFixture();
            try
            {
                var blank = new CellAddress(fixture.Sheet.Id, 10, 10);
                var invalid = new GridRange(blank, blank);
                fixture.Window.Session.SelectRange(invalid);
                InvokeSort(fixture.Window, invalid, custom);
                fixture.Sheet.GetValue(fixture.Formula).Should().Be(new NumberValue(20));
                fixture.Sheet.GetValue(1, 1).Should().Be(new NumberValue(30));
            }
            finally
            {
                Close(fixture.Window);
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public async Task CancelCustomSort_DoesNotRecalculateDirtyFormula()
    {
        await Session.Dispatch(async () =>
        {
            var fixture = CreateFixture();
            try
            {
                fixture.Window.Show();
                var opener = (Task)typeof(MainWindow).GetMethod("ShowSortDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(fixture.Window, null)!;
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                Window? dialog;
                do
                {
                    dialog = fixture.Window.OwnedWindows.FirstOrDefault(w => w.IsVisible &&
                        AutomationProperties.GetAutomationId(w) == "SortCompactDialog");
                    if (dialog is not null)
                        break;
                    await Task.Delay(25);
                } while (DateTimeOffset.UtcNow < deadline);

                dialog.Should().NotBeNull();
                var cancel = dialog!.GetVisualDescendants().OfType<Button>().Single(b =>
                    AutomationProperties.GetAutomationId(b) == "SortCancelButton");
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, cancel));
                await opener.WaitAsync(TimeSpan.FromSeconds(5));
                fixture.Sheet.GetValue(fixture.Formula).Should().Be(new NumberValue(20));
                fixture.Sheet.GetValue(1, 1).Should().Be(new NumberValue(30));
            }
            finally
            {
                Close(fixture.Window);
            }
            return true;
        }, CancellationToken.None);
    }

    private static void InvokeSort(MainWindow window, GridRange range, bool custom)
    {
        if (custom)
        {
            var plan = SortDialogPlanner.CreateCommandPlan([new SortDialogLevel(0, true)], new SortDialogOptions(), false);
            typeof(MainWindow).GetMethod("ApplyCustomSortPlan", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [plan, range]);
        }
        else
        {
            typeof(MainWindow).GetMethod("SortSelectedRange", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [true]);
        }
    }

    private static (MainWindow Window, Sheet Sheet, GridRange Range, CellAddress Formula) CreateFixture()
    {
        var window = new MainWindow([]);
        var sheet = window.Session.Workbook.AddSheet("SortRecalc");
        window.Session.SelectSheet(sheet.Id);
        void Enter(uint row, uint col, string text)
        {
            window.Session.BeginFormulaEdit(new CellAddress(sheet.Id, row, col));
            window.Session.CommitCellText(text).Success.Should().BeTrue();
        }

        Enter(1, 1, "30");
        Enter(2, 1, "10");
        Enter(3, 1, "20");
        Enter(1, 6, "10");
        Enter(2, 6, "=F1*2");
        var formula = new CellAddress(sheet.Id, 2, 6);
        sheet.GetValue(formula).Should().Be(new NumberValue(20));
        window.Session.ExecuteReviewCommand(new SetCalculationModeCommand(WorkbookCalculationMode.Manual))
            .Success.Should().BeTrue();
        Enter(1, 6, "100");
        sheet.GetValue(formula).Should().Be(new NumberValue(20));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1));
        window.Session.SelectRange(range);
        return (window, sheet, range, formula);
    }

    private static void Close(MainWindow window)
    {
        window.AllowCloseWithoutDirtyPromptForParityCapture();
        window.Close();
    }
}
