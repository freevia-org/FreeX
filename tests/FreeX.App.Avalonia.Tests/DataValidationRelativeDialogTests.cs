using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DataValidationRelativeDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task EditingAnInteriorCellShowsAndPreservesItsRelativeFormula() =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var a3 = new CellAddress(sheet.Id, 3, 1);
                sheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1)),
                    Type = DvType.Custom, Formula1 = "=B1+$C1>0"
                });
                window.Session.SelectCell(a3);
                var task = window.ShowDataValidationDialogForTestAsync();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                var formula = dialog.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => AutomationProperties.GetAutomationId(box) == "DataValidationFormula1Box");
                formula.Text.Should().Be("=B3+$C3>0");
                var apply = dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "DataValidationApplyButton");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                await task;
                var saved = sheet.DataValidations.Single(rule => rule.AppliesTo.Contains(a3));
                saved.Formula1.Should().Be("=B3+$C3>0");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
}
