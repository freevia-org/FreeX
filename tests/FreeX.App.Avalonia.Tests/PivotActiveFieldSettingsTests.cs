using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PivotActiveFieldSettingsTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task FieldRowsSupportKeyboardSelectionWithinTheirBucket() => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.Workbook.AddSheet("Keyboard pivot");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            var pivot = new PivotTableModel
            {
                Name = "PivotKeyboard",
                SourceRange = GridRange.Parse("A1:B2", sheet.Id),
                TargetRange = GridRange.Parse("E1:G4", sheet.Id)
            };
            pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
            sheet.PivotTables.Add(pivot);
            window.Session.SelectSheet(sheet.Id);
            window.Session.SelectCell(new CellAddress(sheet.Id, 2, 6));
            window.Show();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);

            var rows = window.GetVisualDescendants().OfType<Border>().ToArray();
            var first = rows.Single(row => AutomationProperties.GetAutomationId(row) == "PivotField_Available_0_source");
            var second = rows.Single(row => AutomationProperties.GetAutomationId(row) == "PivotField_Available_1_source");
            first.Focus().Should().BeTrue();
            first.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            second.IsFocused.Should().BeTrue();
            second.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Home });
            first.IsFocused.Should().BeTrue();

            var selected = typeof(MainWindow).GetField("_pivotPaneSelectedField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(window).Should().BeOfType<PivotFieldListItemModel>().Subject;
            selected.SourceFieldIndex.Should().Be(0);

            var search = window.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == "PivotFieldListSearchBox");
            search.Focus().Should().BeTrue();
            search.Text = "Am";
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            var filteredSearch = window.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == "PivotFieldListSearchBox");
            filteredSearch.IsFocused.Should().BeTrue();
            filteredSearch.Text = "Amount";
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            window.GetVisualDescendants().OfType<Border>()
                .Count(row => AutomationProperties.GetAutomationId(row)?.StartsWith("PivotField_Available_") == true)
                .Should().Be(1);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task FieldSettingsOpensTheSelectedValueField() => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.Workbook.AddSheet("Pivot source");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Amount"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(10));
            var pivot = new PivotTableModel
            {
                Name = "Pivot1",
                SourceRange = GridRange.Parse("A1:A2", sheet.Id),
                TargetRange = GridRange.Parse("E1:G4", sheet.Id)
            };
            pivot.DataFields.Add(new PivotDataFieldModel(0, "Sum of Amount", "sum"));
            pivot.DataFields.Add(new PivotDataFieldModel(0, "Average of Amount", "average"));
            sheet.PivotTables.Add(pivot);
            window.Session.SelectSheet(sheet.Id);
            window.Session.SelectCell(new CellAddress(sheet.Id, 2, 6));
            window.Show();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);

            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(MainWindow).GetMethod("SelectPivotPaneField", flags)!.Invoke(window,
                [pivot, new PivotFieldListItemModel(0, "Average of Amount", PivotFieldBucket.Values, 1)]);
            typeof(MainWindow).GetMethod("OpenActivePivotFieldSettings", flags)!.Invoke(window, null);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "PivotValueFieldSettingsDialog");
            var name = dialog.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == "PivotValueFieldSettingsNameBox");
            name.Text.Should().Be("Average of Amount");
            dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetAutomationId(button) == "PivotValueFieldSettingsCancelButton")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
                dialog.Close();
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
