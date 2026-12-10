using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RecommendedPivotTablesRuntimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task SelectingARecommendation_CreatesItsPivotOnANewSheetAndOpensTheFieldList() =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            Task? opener = null;
            Window? dialog = null;
            try
            {
                window.Show();
                var workbook = window.Session.Workbook;
                var source = window.Session.ActiveSheet;
                source.SetCell(Address(source, 1, 1), new TextValue("Region"));
                source.SetCell(Address(source, 1, 2), new TextValue("Product"));
                source.SetCell(Address(source, 1, 3), new TextValue("Units"));
                source.SetCell(Address(source, 2, 1), new TextValue("North"));
                source.SetCell(Address(source, 2, 2), new TextValue("Tea"));
                source.SetCell(Address(source, 2, 3), new NumberValue(12));
                source.SetCell(Address(source, 3, 1), new TextValue("South"));
                source.SetCell(Address(source, 3, 2), new TextValue("Coffee"));
                source.SetCell(Address(source, 3, 3), new NumberValue(8));
                source.SetCell(Address(source, 4, 1), new TextValue("North"));
                source.SetCell(Address(source, 4, 2), new TextValue("Coffee"));
                source.SetCell(Address(source, 4, 3), new NumberValue(5));

                var sourceRange = new GridRange(Address(source, 1, 1), Address(source, 4, 3));
                window.Session.SelectRange(sourceRange);
                var originalSheetCount = workbook.Sheets.Count;
                typeof(MainWindow).GetField("_pivotFieldPaneUserHidden", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);

                opener = InvokePrivateTask(window, "ShowRecommendedPivotTablesAsync");
                dialog = await WaitForOwnedDialogAsync(window, "RecommendedPivotTablesDialog");
                dialog.Should().NotBeNull();

                var recommendationButtons = dialog!.GetVisualDescendants()
                    .OfType<Button>()
                    .Where(button => AutomationProperties.GetAutomationId(button)?.StartsWith(
                        "RecommendedPivotTablesRecommendation",
                        StringComparison.Ordinal) == true)
                    .ToArray();
                recommendationButtons.Should().NotBeEmpty();
                AutomationProperties.GetName(recommendationButtons[0]).Should().Be("Sum of Units by Region");

                recommendationButtons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opener;

                workbook.Sheets.Should().HaveCount(originalSheetCount + 1);
                var destination = workbook.Sheets
                    .Single(sheet => sheet.Id != source.Id && sheet.PivotTables.Count > 0);
                var pivot = destination.PivotTables.Should().ContainSingle().Which;
                pivot.SourceRange.Should().Be(sourceRange);
                pivot.RowFields.Select(field => field.SourceFieldIndex).Should().Equal(0);
                pivot.DataFields.Select(field => field.SourceFieldIndex).Should().Equal(2);
                window.Session.ActiveSheet.Id.Should().Be(destination.Id);
                window.Session.ActiveCell.Should().Be(pivot.TargetRange.Start);

                window.GetVisualDescendants()
                    .OfType<Border>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "PivotFieldListPane")
                    .IsVisible.Should().BeTrue();
            }
            finally
            {
                if (dialog?.IsVisible == true)
                    dialog.Close();

                if (opener is not null)
                {
                    try
                    {
                        await Task.WhenAny(opener, Task.Delay(1000));
                    }
                    catch
                    {
                        // Preserve the original test exception while ensuring owned windows close below.
                    }
                }

                foreach (var owned in window.OwnedWindows.ToArray())
                {
                    if (owned.IsVisible)
                        owned.Close();
                }

                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }

            return true;
        }, CancellationToken.None);

    private static Task InvokePrivateTask(MainWindow owner, string methodName)
    {
        var method = typeof(MainWindow).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing production method {methodName}.");
        return method.Invoke(owner, null) as Task
            ?? throw new InvalidOperationException($"Production method {methodName} did not return a Task.");
    }

    private static async Task<Window?> WaitForOwnedDialogAsync(MainWindow owner, string automationId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var dialog = owner.OwnedWindows.FirstOrDefault(window =>
                string.Equals(
                    AutomationProperties.GetAutomationId(window),
                    automationId,
                    StringComparison.Ordinal));
            if (dialog is not null)
                return dialog;

            await Task.Delay(10);
        }

        return null;
    }

    private static CellAddress Address(Sheet sheet, uint row, uint column) => new(sheet.Id, row, column);
}
