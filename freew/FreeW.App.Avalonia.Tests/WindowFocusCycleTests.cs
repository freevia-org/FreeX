using Avalonia.Input;

namespace FreeW.App.Avalonia.Tests;

public sealed class WindowFocusCycleTests
{
    [Theory]
    [InlineData(0, false, 1, new[] { 1 })]
    [InlineData(1, true, 0, new[] { 0 })]
    [InlineData(2, false, 1, new[] { 0, 1 })]
    [InlineData(0, true, 1, new[] { 2, 1 })]
    [InlineData(-1, false, 1, new[] { 0, 1 })]
    [InlineData(-1, true, 1, new[] { 2, 1 })]
    public void Focus_cycle_visits_regions_in_order_and_skips_unavailable_targets(
        int current, bool reverse, int available, int[] expected)
    {
        var visited = new List<int>();
        Assert.True(MainWindow.TryFocusNextWindowRegion(3, current, reverse, index =>
        {
            visited.Add(index);
            return index == available;
        }));
        Assert.Equal(expected, visited);
    }

    [Fact]
    public void Focus_cycle_does_not_handle_when_no_region_accepts_focus()
    {
        var visited = new List<int>();
        Assert.False(MainWindow.TryFocusNextWindowRegion(3, 0, false, index =>
        {
            visited.Add(index);
            return false;
        }));
        Assert.Equal(new[] { 1, 2, 0 }, visited);
        Assert.False(MainWindow.TryFocusNextWindowRegion(0, -1, false, _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(KeyModifiers.None)]
    [InlineData(KeyModifiers.Shift)]
    public void F6_and_shift_F6_start_focus_cycling(KeyModifiers modifiers) =>
        Assert.True(MainWindow.IsWindowFocusCycleKey(Key.F6, modifiers));

    [Theory]
    [InlineData(Key.F6, KeyModifiers.Control)]
    [InlineData(Key.F6, KeyModifiers.Alt)]
    [InlineData(Key.F6, KeyModifiers.Meta)]
    [InlineData(Key.F6, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(Key.F5, KeyModifiers.None)]
    public void Other_keys_and_modifiers_do_not_start_focus_cycling(Key key, KeyModifiers modifiers) =>
        Assert.False(MainWindow.IsWindowFocusCycleKey(key, modifiers));
}
