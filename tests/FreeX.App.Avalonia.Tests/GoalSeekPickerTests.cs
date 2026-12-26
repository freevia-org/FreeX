using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using FluentAssertions;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GoalSeekPickerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public void ReferencePreservesSelectionAndRejectsOtherSheets()
    {
        var sheet = SheetId.New();
        GoalSeekPickerReference.Format(new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 2, 2)), sheet)
            .Should().Be("B2");
        GoalSeekPickerReference.Format(GridRange.Parse("B2:C3", sheet), sheet).Should().Be("B2:C3");
        GoalSeekPickerReference.Format(GridRange.Parse("B2:C3", SheetId.New()), sheet).Should().BeNull();
    }

    [Theory]
    [InlineData("range.goal-seek.set-cell")]
    [InlineData("range.goal-seek.changing-cell")]
    public async Task EnterPreservesFullRangeForValidation(string targetId)
    {
        await Session.Dispatch(() =>
        {
            using var workbook = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbook);
            var dialog = new Window();
            var target = new TextBox { Text = "A1" };
            var picker = new Button();
            dialog.Content = new StackPanel { Children = { target, picker } };
            try
            {
                window.Show();
                dialog.Show();
                typeof(MainWindow).GetField("_isDialogRangeInteractionProbe", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                typeof(MainWindow).GetMethod("AttachDialogRangePicker", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [dialog, picker, target, targetId]);
                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.SelectRange(GridRange.Parse("B2:C3", window.Session.ActiveSheet.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                target.Text.Should().Be("B2:C3");

                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.SelectRange(GridRange.Parse("D4:E5", window.Session.ActiveSheet.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                target.Text.Should().Be("B2:C3");
            }
            finally
            {
                dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
