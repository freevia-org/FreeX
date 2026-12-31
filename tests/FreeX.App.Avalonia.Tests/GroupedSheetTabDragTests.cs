using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GroupedSheetTabDragTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DropMovesAllGroupedSheets(bool moveRight)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                window.Session.AddSheet();
                window.Session.AddSheet();
                window.Session.AddSheet();
                var ids = window.Session.SheetTabs.Select(tab => tab.Id).ToArray();
                window.Session.SelectSheet(ids[0]);
                window.Session.SelectSheetFromTab(ids[2], selectRange: false, toggle: true);
                var dragged = moveRight ? ids[0] : ids[2];
                window.Session.SelectSheetPreservingGroup(dragged);
                window.Session.IsSheetInActiveGroupSelection(dragged).Should().BeTrue();

                SetField(window, "_sheetTabDragId", (SheetId?)dragged);
                SetField(window, "_sheetTabDragPendingToIndex", (int?)(moveRight ? ids.Length - 1 : 0));
                Invoke(window, "CompleteSheetTabPointerRelease");

                var expected = moveRight
                    ? ids.Where(id => id != ids[0] && id != ids[2]).Concat([ids[0], ids[2]])
                    : new[] { ids[0], ids[2] }.Concat(ids.Where(id => id != ids[0] && id != ids[2]));
                window.Session.SheetTabs.Select(tab => tab.Id).Should().Equal(expected);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DragReturningToOriginalTabDoesNotApplyPreviousTarget()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Width = 1120;
            window.Height = 720;
            window.Show();
            try
            {
                window.Session.AddSheet();
                window.Session.AddSheet();
                var ids = window.Session.SheetTabs.Select(tab => tab.Id).ToArray();
                window.Session.SelectSheet(ids[0]);
                window.Session.SelectSheetFromTab(ids[2], selectRange: false, toggle: true);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                Point TabPoint(SheetId id, double fraction)
                {
                    var tab = window.GetVisualDescendants().OfType<Button>()
                        .Single(button => button.Tag is SheetId tag && tag == id);
                    return tab.TranslatePoint(new Point(tab.Bounds.Width * fraction, tab.Bounds.Height / 2), window)!.Value;
                }

                var start = TabPoint(ids[0], 0.5);
                var target = TabPoint(ids[1], 0.8);
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(target, RawInputModifiers.LeftMouseButton);
                ((int?)typeof(MainWindow).GetField("_sheetTabDragPendingToIndex", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)).Should().NotBeNull();
                window.MouseMove(start, RawInputModifiers.LeftMouseButton);
                window.MouseUp(start, MouseButton.Left, RawInputModifiers.None);
                window.Session.SheetTabs.Select(tab => tab.Id).Should().Equal(ids);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PointerPressPreservesGroupUntilPlainClickCompletes()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                window.Session.AddSheet();
                window.Session.AddSheet();
                var ids = window.Session.SheetTabs.Select(tab => tab.Id).ToArray();
                window.Session.SelectSheet(ids[0]);
                window.Session.SelectSheetFromTab(ids[2], selectRange: false, toggle: true);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                var tab = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Tag is SheetId id && id == ids[0]);
                var point = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), window)!.Value;

                window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.Session.IsSheetInActiveGroupSelection(ids[0]).Should().BeTrue();
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                window.Session.ActiveSheet.Id.Should().Be(ids[0]);
                window.Session.IsSheetInActiveGroupSelection(ids[0]).Should().BeFalse();
                window.Session.SheetTabs.Select(item => item.Id).Should().Equal(ids);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OrdinaryClickCollapsesGroupWithoutReordering()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                window.Session.AddSheet();
                window.Session.AddSheet();
                var ids = window.Session.SheetTabs.Select(tab => tab.Id).ToArray();
                window.Session.SelectSheet(ids[0]);
                window.Session.SelectSheetFromTab(ids[2], selectRange: false, toggle: true);
                window.Session.IsSheetInActiveGroupSelection(ids[0]).Should().BeTrue();
                typeof(MainWindow).GetMethod("CompleteSheetTabClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [ids[0]]);
                window.Session.ActiveSheet.Id.Should().Be(ids[0]);
                window.Session.IsSheetInActiveGroupSelection(ids[0]).Should().BeFalse();
                window.Session.SheetTabs.Select(tab => tab.Id).Should().Equal(ids);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static void SetField<T>(MainWindow window, string name, T value) =>
        typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);

    private static void Invoke(MainWindow window, string name) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, []);
}
