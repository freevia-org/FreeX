using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DataValidationInlineListDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(255, false, false)]
    [InlineData(256, false, true)]
    [InlineData(300, true, false)]
    [InlineData(301, true, true)]
    public Task InlineListLimit_KeepsEditorOpenForNewLongSources(
        int length, bool importedLongSource, bool expectWarning) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            window.Show();
            var sheet = window.Session.ActiveSheet;
            var cell = new CellAddress(sheet.Id, 1, 1);
            var original = importedLongSource ? new string('A', 300) : "Yes,No";
            sheet.DataValidations.Add(new DataValidation
            {
                AppliesTo = new GridRange(cell, cell),
                Type = DvType.List,
                Formula1 = original,
                ShowDropdown = true
            });
            var pending = window.ShowDataValidationDialogForTestAsync();
            await DrainAsync();
            var dialog = window.OwnedWindows.OfType<Window>().Single();
            var source = Find<TextBox>(dialog, "DataValidationFormula1Box");
            var apply = Find<Button>(dialog, "DataValidationApplyButton");
            var edited = new string('A', length - 2) + ",B";
            if (importedLongSource && !expectWarning)
                edited = original;
            source.Text = edited;
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await DrainAsync();

            if (expectWarning)
            {
                pending.IsCompleted.Should().BeFalse();
                var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Single();
                warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
                warning.GetVisualDescendants().OfType<TextBlock>()
                    .Select(block => block.Text).Should().Contain(text => text != null && text.Contains("255"));
                warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();
                dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(source);
                source.SelectionStart.Should().Be(0);
                source.SelectionEnd.Should().Be(edited.Length);
                source.Text = "Yes,No";
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();
            }

            await pending;
            sheet.DataValidations.Single(rule => rule.AppliesTo.Contains(cell)).Formula1
                .Should().Be(expectWarning ? "Yes,No" : edited);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    private static T Find<T>(Window window, string id) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
