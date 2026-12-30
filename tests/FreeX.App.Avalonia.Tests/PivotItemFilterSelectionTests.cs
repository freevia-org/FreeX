using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PivotItemFilterSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task SelectAllClickClearsAndSelectsOnlyVisibleItems() => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        try
        {
            var sheet = window.Session.Workbook.AddSheet("Pivot filter");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("South"));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("West"));
            var pivot = new PivotTableModel
            {
                Name = "Pivot1",
                SourceRange = GridRange.Parse("A1:A4", sheet.Id),
                TargetRange = GridRange.Parse("E1:G4", sheet.Id)
            };
            pivot.RowFields.Add(new PivotFieldModel(0));
            sheet.PivotTables.Add(pivot);
            window.Session.SelectSheet(sheet.Id);
            window.Show();
            var target = new PivotHeaderDropdownTargetModel("Pivot1", "Region", 0, PivotHeaderArea.Row, false, 0);
            var open = typeof(MainWindow).GetMethod("OpenPivotItemFilterDialogAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var task = (Task)open.Invoke(window, [pivot, new[] { "Region" }, target, true])!;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "PivotItemFilterDialog");
            var all = dialog.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == "PivotItemFilterSelectAll");
            var items = dialog.GetVisualDescendants().OfType<CheckBox>().Where(box => box != all).ToArray();
            items.Should().HaveCount(3);
            all.IsChecked.Should().BeTrue();
            all.Focus().Should().BeTrue();
            dialog.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            dialog.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            all.IsChecked.Should().BeFalse();
            items.Should().OnlyContain(box => box.IsChecked == false);

            var search = dialog.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetAutomationId(box) == "PivotItemFilterSearchBox");
            search.Text = "North";
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            all.Focus().Should().BeTrue();
            dialog.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            dialog.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            search.Text = "";
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
            all.IsChecked.Should().BeNull();
            items.Where(box => box.IsChecked == true).Select(box => box.Content).Should().Equal("North");

            dialog.Close();
            await task;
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
