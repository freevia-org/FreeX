using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SlicerInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SlicerVisual_ScrollsToLastItemAndRetainsMultiSelectMode()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var slicer = new SlicerModel { Name = "S", Caption = "Region", ColumnCount = 2 };
                string[] items = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J"];
                var layout = SlicerLayoutBuilder.BuildFull(slicer, items, new LayoutRect(0, 0, 180, 65), showScrollBar: true);
                var create = typeof(MainWindow).GetMethod("CreateSlicerVisual", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Canvas Visual() => (Canvas)create.Invoke(window, [slicer, layout, items, 180d, 65d, 1d, true])!;

                var canvas = Visual();
                var toggle = canvas.Children.OfType<ToggleButton>().Single();
                toggle.IsChecked = true;
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var scroll = canvas.Children.OfType<ScrollBar>().Single();
                scroll.Value = scroll.Maximum;
                var tiles = canvas.Children.OfType<Canvas>().Single();
                tiles.Children.OfType<Border>().Select(tile => ((TextBlock)tile.Child!).Text)
                    .Should().Contain("J");

                var rebuilt = Visual();
                rebuilt.Children.OfType<ToggleButton>().Single().IsChecked.Should().BeTrue();
                var rebuiltScroll = rebuilt.Children.OfType<ScrollBar>().Single();
                rebuiltScroll.Value.Should().Be(0);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
    [Fact]
    public async Task SlicerTiles_KeyboardNavigationScrollsSelectsAndClears()
    {
        await Session.Dispatch(() =>
        {
            var owner = new MainWindow([]);
            Window? host = null;
            try
            {
                var sheet = owner.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
                for (uint row = 2; row <= 11; row++)
                {
                    sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(((char)('A' + row - 2)).ToString()));
                    sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
                }
                var pivot = new PivotTableModel
                {
                    Name = "PivotTable1", CacheId = 1,
                    SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 11, 2)),
                    TargetRange = new GridRange(new CellAddress(sheet.Id, 3, 4), new CellAddress(sheet.Id, 15, 6))
                };
                pivot.RowFields.Add(new PivotFieldModel(0));
                pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
                sheet.PivotTables.Add(pivot);
                var slicer = new SlicerModel
                {
                    Name = "S", Caption = "Region", ColumnCount = 2,
                    SourcePivotTableName = pivot.Name, SourceFieldName = "Region"
                };
                slicer.SelectedItems.Add("A");
                owner.Session.Workbook.Slicers.Add(slicer);
                string[] items = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J"];
                var layout = SlicerLayoutBuilder.BuildFull(slicer, items, new LayoutRect(0, 0, 180, 65), showScrollBar: true);
                var create = typeof(MainWindow).GetMethod("CreateSlicerVisual", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var canvas = (Canvas)create.Invoke(owner, [slicer, layout, items, 180d, 65d, 1d, true])!;
                host = new Window { Width = 220, Height = 110, Content = canvas };
                host.Show();
                host.UpdateLayout();
                var tiles = canvas.Children.OfType<Canvas>().Single();
                var secondTile = tiles.Children.OfType<Border>().Skip(1).First();
                var tilePoint = secondTile.TranslatePoint(
                    new Point(secondTile.Bounds.Width / 2, secondTile.Bounds.Height / 2), host)!.Value;
                host.MouseMove(tilePoint, RawInputModifiers.None);
                host.MouseDown(tilePoint, MouseButton.Right, RawInputModifiers.RightMouseButton);
                host.MouseUp(tilePoint, MouseButton.Right, RawInputModifiers.None);
                slicer.SelectedItems.Should().Equal("A");
                tiles.Children.OfType<Border>().First().Focus().Should().BeTrue();

                void Press(Key key, PhysicalKey physical)
                {
                    host.KeyPress(key, RawInputModifiers.None, physical, null);
                    host.KeyRelease(key, RawInputModifiers.None, physical, null);
                }

                Press(Key.End, PhysicalKey.End);
                tiles.Children.OfType<Border>().Single(border => border.IsFocused)
                    .GetValue(AutomationProperties.NameProperty).Should().Be("J");
                Press(Key.Home, PhysicalKey.Home);
                Press(Key.Right, PhysicalKey.ArrowRight);
                Press(Key.Space, PhysicalKey.Space);
                slicer.SelectedItems.Should().Equal("B");

                var clear = canvas.Children.OfType<Button>().Single(button => button.GetType() == typeof(Button));
                var clearPoint = clear.TranslatePoint(
                    new Point(clear.Bounds.Width / 2, clear.Bounds.Height / 2), host)!.Value;
                host.MouseMove(clearPoint, RawInputModifiers.None);
                host.MouseDown(clearPoint, MouseButton.Right, RawInputModifiers.RightMouseButton);
                host.MouseUp(clearPoint, MouseButton.Right, RawInputModifiers.None);
                slicer.SelectedItems.Should().Equal("B");
                clear.Focus().Should().BeTrue();
                Press(Key.Enter, PhysicalKey.Enter);
                slicer.SelectedItems.Should().BeEmpty();
            }
            finally
            {
                host?.Close();
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }

}
