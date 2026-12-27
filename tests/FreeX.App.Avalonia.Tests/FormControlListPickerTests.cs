using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.VisualTree;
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

    [Theory]
    [InlineData(FormControlKind.CheckBox, Key.Space, FormControlGesture.Body)]
    [InlineData(FormControlKind.OptionButton, Key.Enter, FormControlGesture.Body)]
    [InlineData(FormControlKind.Spinner, Key.Up, FormControlGesture.StepUp)]
    [InlineData(FormControlKind.Spinner, Key.Down, FormControlGesture.StepDown)]
    [InlineData(FormControlKind.ScrollBar, Key.Left, FormControlGesture.StepUp)]
    [InlineData(FormControlKind.ScrollBar, Key.Right, FormControlGesture.StepDown)]
    public Task KeyboardControlsSendTheSameGesturesAsPointer(
        FormControlKind kind, Key key, FormControlGesture expected) => Session.Dispatch(() =>
    {
        FormControlInteractionPlan? received = null;
        var visual = new FormControlVisual(new FormControlModel { Kind = kind, Caption = "Control" }, 1,
            (_, plan) => received = plan);
        Assert.True(visual.Focusable);
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        visual.RaiseEvent(args);
        Assert.True(args.Handled);
        Assert.Equal(expected, received?.Gesture);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(0.5, 5, 10, FormControlGesture.StepUp)]
    [InlineData(0.5, 5, 40, FormControlGesture.StepDown)]
    [InlineData(0.5, 12, 10, FormControlGesture.StepDown)]
    [InlineData(2.0, 25, 10, FormControlGesture.StepUp)]
    [InlineData(2.0, 25, 40, FormControlGesture.StepDown)]
    [InlineData(2.0, 40, 10, FormControlGesture.StepDown)]
    public Task SpinnerClicksUseTheRenderedButtonWidth(double zoom, double x, double y, FormControlGesture expected) => Session.Dispatch(() =>
    {
        FormControlGesture? gesture = null;
        var visual = new FormControlVisual(new FormControlModel { Kind = FormControlKind.Spinner }, zoom,
            (_, interaction) => gesture = interaction.Gesture) { Width = 100, Height = 60 };
        var canvas = new Canvas();
        canvas.Children.Add(visual);
        var window = new Window { Width = 120, Height = 80, Content = canvas };
        window.Show();
        try
        {
            window.MouseDown(new Point(x, y), MouseButton.Left);
            window.MouseUp(new Point(x, y), MouseButton.Left);
            Assert.Equal(expected, gesture);
            return true;
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(0, Key.Down, 1)]
    [InlineData(2, Key.Down, 3)]
    [InlineData(3, Key.Down, 3)]
    [InlineData(2, Key.Up, 1)]
    public Task ListBoxKeyboardSelectionStaysWithinItems(int selected, Key key, int expected) => Session.Dispatch(() =>
    {
        var chosen = 0;
        var visual = new FormControlVisual(new FormControlModel { Kind = FormControlKind.ListBox, SelectedIndex = selected },
            1, (_, plan) => chosen = plan.ListItemIndex, new FormControlListItems(3, i => i.ToString()));
        visual.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        Assert.Equal(expected, chosen);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ScrollBar_TrackClickPagesAndThumbDragCommitsOnce(bool horizontal) => Session.Dispatch(() =>
    {
        var control = new FormControlModel
        {
            Kind = FormControlKind.ScrollBar, Min = 0, Max = 100, Value = 50, PageChange = 15
        };
        var targets = new List<int>();
        var visual = new FormControlVisual(control, 1, (model, plan) =>
        {
            if (plan.TargetValue is { } target) { targets.Add(target); model.Value = target; }
        }) { Width = horizontal ? 200 : 20, Height = horizontal ? 20 : 200 };
        var canvas = new Canvas();
        canvas.Children.Add(visual);
        var window = new Window { Width = 220, Height = 220, Content = canvas };
        window.Show();
        try
        {
            Point At(double axis) => horizontal ? new Point(axis, 10) : new Point(10, axis);
            window.MouseDown(At(40), MouseButton.Left);
            window.MouseUp(At(40), MouseButton.Left);
            Assert.Equal(new[] { 35 }, targets);

            // The thumb begins at 20 + 0.35 * 140 and is 20 units long.
            window.MouseDown(At(79), MouseButton.Left);
            window.MouseMove(At(149), RawInputModifiers.LeftMouseButton);
            Assert.Single(targets);
            window.MouseUp(At(149), MouseButton.Left);
            Assert.Equal(new[] { 35, 85 }, targets);
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task KeyboardToggleRetainsFocusAfterWorksheetRefresh() => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            window.InsertFormControlAtActiveCell(FormControlKind.CheckBox);
            var model = window.Session.ActiveSheet.FormControls.Single();
            var visual = window.GetVisualDescendants().OfType<FormControlVisual>().First(v => ReferenceEquals(v.Model, model));
            Assert.True(visual.Focus());
            visual.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
            Assert.True(model.IsChecked);
            var focused = window.FocusManager?.GetFocusedElement() as FormControlVisual;
            Assert.NotNull(focused);
            Assert.Same(model, focused.Model);
            return true;
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
    }, CancellationToken.None);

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
        Assert.Equal(0, chosen);
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal(3, chosen);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(Key.Enter, 1)]
    [InlineData(Key.Escape, 0)]
    public Task PickerCanAcceptTheCurrentItemOrCancel(Key key, int expected) => Session.Dispatch(() =>
    {
        var control = new FormControlModel { Kind = FormControlKind.DropDown, SelectedIndex = 1 };
        var chosen = 0;
        var visual = new FormControlVisual(control, 1, (_, interaction) => chosen = interaction.ListItemIndex,
            new FormControlListItems(3, index => index.ToString()));
        var list = Assert.IsType<ListBox>(visual.CreateListPicker().Content);
        if (key == Key.Escape)
            list.SelectedIndex = 1;
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        Assert.Equal(expected, chosen);
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task PickerAcceptsAClickOnTheAlreadySelectedItem() => Session.Dispatch(() =>
    {
        var control = new FormControlModel { Kind = FormControlKind.DropDown, SelectedIndex = 1 };
        var chosen = 0;
        var visual = new FormControlVisual(control, 1, (_, interaction) => chosen = interaction.ListItemIndex,
            new FormControlListItems(3, index => index.ToString()));
        var list = Assert.IsType<ListBox>(visual.CreateListPicker().Content);
        var window = new Window { Width = 200, Height = 160, Content = list };
        window.Show();
        try
        {
            window.MouseDown(new Point(20, 12), MouseButton.Left);
            window.MouseUp(new Point(20, 12), MouseButton.Left);
            Assert.Equal(1, chosen);
        }
        finally
        {
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ListBoxPageAndBoundaryKeysUseVisibleRowsAtCurrentZoom() => Session.Dispatch(() =>
    {
        var control = new FormControlModel { Kind = FormControlKind.ListBox, SelectedIndex = 5 };
        var items = new FormControlListItems(12, index => index.ToString());
        var visual = new FormControlVisual(control, 2, (model, plan) => model.SelectedIndex = plan.ListItemIndex, items)
        {
            Width = 100, Height = 90
        };
        var canvas = new Canvas();
        canvas.Children.Add(visual);
        var window = new Window { Width = 120, Height = 110, Content = canvas };
        window.Show();
        try
        {
            void Press(Key key, int expected)
            {
                var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
                visual.RaiseEvent(args);
                Assert.True(args.Handled);
                Assert.Equal(expected, control.SelectedIndex);
            }

            Press(Key.PageDown, 8);
            Press(Key.PageUp, 5);
            Press(Key.End, 12);
            window.MouseDown(new Point(10, 5), MouseButton.Left);
            window.MouseUp(new Point(10, 5), MouseButton.Left);
            Assert.Equal(10, control.SelectedIndex);
            Press(Key.Home, 1);
            window.MouseDown(new Point(10, 5), MouseButton.Left);
            window.MouseUp(new Point(10, 5), MouseButton.Left);
            Assert.Equal(1, control.SelectedIndex);
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task ListBoxKeyboardSelectionScrollsAndViewportSurvivesRebuild() => Session.Dispatch(() =>
    {
        var control = new FormControlModel { Kind = FormControlKind.ListBox, SelectedIndex = 3 };
        var items = new FormControlListItems(12, index => index.ToString());
        void Select(FormControlModel model, FormControlInteractionPlan plan) => model.SelectedIndex = plan.ListItemIndex;
        var visual = new FormControlVisual(control, 1, Select, items) { Width = 100, Height = 45 };
        var canvas = new Canvas();
        canvas.Children.Add(visual);
        var window = new Window { Width = 120, Height = 100, Content = canvas };
        window.Show();
        try
        {
            visual.Focus();
            visual.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Assert.Equal(4, control.SelectedIndex);

            var replacement = new FormControlVisual(control, 1, Select, items) { Width = 100, Height = 45 };
            replacement.RestoreListViewport(visual);
            canvas.Children.Clear();
            canvas.Children.Add(replacement);
            window.MouseDown(new Point(10, 5), MouseButton.Left);
            window.MouseUp(new Point(10, 5), MouseButton.Left);
            Assert.Equal(2, control.SelectedIndex);

            replacement.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up });
            Assert.Equal(1, control.SelectedIndex);
            window.MouseDown(new Point(10, 5), MouseButton.Left);
            window.MouseUp(new Point(10, 5), MouseButton.Left);
            Assert.Equal(1, control.SelectedIndex);
        }
        finally { window.Close(); }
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
