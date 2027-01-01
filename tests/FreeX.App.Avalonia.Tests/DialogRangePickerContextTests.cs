using System.Reflection;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Services;
using FreeX.Core.Model;
using FreeX.Core.Commands;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DialogRangePickerContextTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData("range.sparklines.location-range", "C3")]
    [InlineData("range.data-table.row-input-cell", "C3")]
    [InlineData("range.data-table.column-input-cell", "C3")]
    [InlineData("range.text-to-columns.destination", "C3")]
    [InlineData("range.pivot-create.destination", "C3")]
    [InlineData("range.chart-data-source.range", "A1:C3")]
    public async Task SingleCellFieldsUseActiveCellWhileRangeFieldsKeepSelection(string registration, string expected)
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
                var original = workbook.ActiveCell;
                typeof(MainWindow).GetMethod("AttachDialogRangePicker", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [dialog, picker, target, registration]);
                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var range = GridRange.Parse("A1:C3", workbook.ActiveSheet.Id);
                workbook.SelectRanges(range, [range], range.End);
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                target.Text.Should().Be(expected);
                workbook.ActiveCell.Should().Be(original);
            }
            finally
            {
                dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("range.chart-data-source.range", "'Source List'!A1:A3")]
    [InlineData("range.named-ranges.definition-refers-to", "'Source List'!A1:A3")]
    [InlineData("range.text-to-columns.destination", "'Source List'!A1")]
    public async Task OtherPickersKeepTheReferencedSheet(string registration, string expected)
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            var dialog = new Window();
            var target = new TextBox();
            var picker = new Button();
            dialog.Content = new StackPanel { Children = { target, picker } };
            try
            {
                window.Show();
                dialog.Show();
                typeof(MainWindow).GetField("_isDialogRangeInteractionProbe", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                var original = workbookSession.ActiveSheet;
                var other = workbookSession.Workbook.AddSheet("Source List");
                typeof(MainWindow).GetMethod("AttachDialogRangePicker", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [dialog, picker, target, registration]);
                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                workbookSession.SelectSheet(other.Id);
                workbookSession.SelectRange(GridRange.Parse("A1:A3", other.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal(expected, target.Text);
                Assert.Equal(original.Id, workbookSession.ActiveSheet.Id);
                if (registration == "range.named-ranges.definition-refers-to")
                {
                    picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    workbookSession.SelectRange(GridRange.Parse("B2:B4", original.Id));
                    window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                    Assert.Equal($"{SheetNameFormatter.QuoteIfNeeded(original.Name)}!B2:B4", target.Text);
                }
            }
            finally
            {
                dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ValidationPickerSeedsOnlyEmptyFieldsBeforeCancel(bool secondField, bool existingText)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var session = window.Session;
                var sheet = session.ActiveSheet;
                session.SelectRange(GridRange.Parse("B2:B4", sheet.Id));
                var flow = window.ShowDataValidationDialogForTestAsync();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                var type = Find<ComboBox>("DataValidationTypeBox");
                type.SelectedItem = type.Items.OfType<DataValidationTypeChoice>().Single(item => item.Type == DvType.WholeNumber);
                var field = Find<TextBox>(secondField ? "DataValidationFormula2Box" : "DataValidationFormula1Box");
                field.Text = existingText ? "=42" : " ";
                Find<Button>(secondField ? "DataValidationSourcePicker2Button" : "DataValidationSourcePickerButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Assert.Equal(existingText ? "=42" : DataValidationService.FormatListSourceRange(session.SelectedRange, sheet.Name, sheet.Name), field.Text);
                Find<Button>("DataValidationCancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await flow.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    if (dialog.IsVisible) dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ValidationAppliesToOriginalCellsAfterPickingAnotherSheet()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var session = window.Session;
                var original = session.ActiveSheet;
                var destination = GridRange.Parse("B2:B4", original.Id);
                session.SelectRange(destination);
                var source = session.Workbook.AddSheet("Source List");
                var flow = window.ShowDataValidationDialogForTestAsync();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                var type = Find<ComboBox>("DataValidationTypeBox");
                type.SelectedItem = type.Items.OfType<DataValidationTypeChoice>().Single(item => item.Type == DvType.List);
                Find<Button>("DataValidationSourcePickerButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                session.SelectSheet(source.Id);
                session.SelectRange(GridRange.Parse("A1:A3", source.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal("='Source List'!$A$1:$A$3", Find<TextBox>("DataValidationFormula1Box").Text);
                Find<Button>("DataValidationApplyButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await flow.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(original.Id, session.ActiveSheet.Id);
                Assert.Equal(destination, session.SelectedRange);
                var rule = Assert.Single(original.DataValidations);
                Assert.Equal(destination, rule.AppliesTo);
                Assert.Contains("'Source List'!$A$1:$A$3", rule.Formula1);
                Assert.Empty(source.DataValidations);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    if (dialog.IsVisible) dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidationPickerRestoresOriginalSheetAndSelection(bool accept)
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            var dialog = new Window();
            var target = new TextBox { Text = "=original" };
            var picker = new Button();
            dialog.Content = new StackPanel { Children = { target, picker } };
            try
            {
                window.Show();
                dialog.Show();
                typeof(MainWindow).GetField("_isDialogRangeInteractionProbe", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, true);
                var original = workbookSession.ActiveSheet;
                var other = workbookSession.Workbook.AddSheet("Source List");
                var first = GridRange.Parse("B2:C3", original.Id);
                var second = GridRange.Parse("F8:G9", original.Id);
                var active = new CellAddress(original.Id, 3, 3);
                workbookSession.SelectRanges(first, [first, second], active);
                typeof(MainWindow).GetMethod("AttachDialogRangePicker", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [dialog, picker, target, "range.data-validation.formula-1"]);
                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                workbookSession.SelectSheet(other.Id);
                workbookSession.SelectRange(GridRange.Parse("A1:A4", other.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = accept ? Key.Enter : Key.Escape });

                Assert.Equal(accept ? "='Source List'!$A$1:$A$4" : "=original", target.Text);
                Assert.Equal(original.Id, workbookSession.ActiveSheet.Id);
                Assert.Equal(first, workbookSession.SelectedRange);
                Assert.Equal(new[] { first, second }, workbookSession.SelectedRanges);
                Assert.Equal(active, workbookSession.ActiveCell);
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
