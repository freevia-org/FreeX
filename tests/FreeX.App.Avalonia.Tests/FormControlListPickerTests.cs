using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using FreeX.App.Avalonia;
using FreeX.App.Presentation.Drawing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormControlListPickerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task PickerSelectsTheChosenIndexEvenWhenLabelsRepeat() => Session.Dispatch(() =>
    {
        var control = new FormControlModel { Kind = FormControlKind.DropDown, SelectedIndex = 1 };
        var chosen = 0;
        var items = new FormControlListItems(3, index => index == 2 ? "Other" : "Same");
        var visual = new FormControlVisual(control, 1, (_, interaction) => chosen = interaction.ListItemIndex, items);
        var flyout = visual.CreateListPicker();
        var list = Assert.IsType<ListBox>(flyout.Content);
        Assert.Equal(0, list.SelectedIndex);
        list.SelectedIndex = 2;
        Assert.Equal(3, chosen);
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ListBoxClicksUseScaledRowsAndIgnoreEmptySpace() => Session.Dispatch(() =>
    {
        var control = new FormControlModel { Kind = FormControlKind.ListBox };
        var chosen = 0;
        var visual = new FormControlVisual(control, 2, (_, interaction) => chosen = interaction.ListItemIndex,
            new FormControlListItems(2, index => index.ToString()))
        {
            Width = 100, Height = 100
        };
        var canvas = new Canvas();
        canvas.Children.Add(visual);
        var window = new Window { Width = 120, Height = 120, Content = canvas };
        window.Show();
        try
        {
            window.MouseDown(new Point(10, 40), MouseButton.Left);
            window.MouseUp(new Point(10, 40), MouseButton.Left);
            chosen.Should().Be(2);
            window.MouseDown(new Point(10, 80), MouseButton.Left);
            window.MouseUp(new Point(10, 80), MouseButton.Left);
            chosen.Should().Be(2);
        }
        finally
        {
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public void ItemsResolveAcrossSheetsAndUnlinkedSelectionUpdatesTheControl()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var source = workbook.AddSheet("Source Data");
        source.SetCell(new CellAddress(source.Id, 1, 1), new TextValue("First"));
        source.SetCell(new CellAddress(source.Id, 2, 1), new TextValue("Second"));
        var control = new FormControlModel
        {
            Kind = FormControlKind.DropDown, ListFillRange = "'Source Data'!A1:B2", SelectedIndex = 1
        };
        Assert.Equal(2, FormControlListResolver.EstimateItemCount(control, sheet, workbook));
        Assert.Equal("Second", FormControlListResolver.ResolveItemText(control, sheet, workbook, 2));
        Assert.Null(FormControlListResolver.ResolveItemText(control, sheet, workbook, 3));
        Assert.Null(FormControlInteractionService.CreateSelectListItemCommand(control, 2, sheet.Id, workbook));
        Assert.Equal(2, control.SelectedIndex);
    }
}
