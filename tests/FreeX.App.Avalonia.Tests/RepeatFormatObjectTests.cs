using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RepeatFormatObjectTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(SelectionPaneObjectKind.Picture)]
    [InlineData(SelectionPaneObjectKind.Shape)]
    [InlineData(SelectionPaneObjectKind.TextBox)]
    public Task FormatDialogAppliesAtomicallyToGroupedObjectsAndRepeats(SelectionPaneObjectKind kind) =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var first = window.Session.ActiveSheet;
                var second = window.Session.Workbook.AddSheet("Second");
                Guid Add(Sheet sheet, uint row, uint col)
                {
                    var anchor = new CellAddress(sheet.Id, row, col);
                    if (kind == SelectionPaneObjectKind.Picture)
                    {
                        var picture = new PictureModel { Anchor = anchor, Kind = PictureKind.Image, Width = 200, Height = 100 };
                        sheet.Pictures.Add(picture);
                        return picture.Id;
                    }
                    if (kind == SelectionPaneObjectKind.Shape)
                    {
                        var shape = new DrawingShapeModel { Anchor = anchor, Width = 200, Height = 100 };
                        sheet.DrawingShapes.Add(shape);
                        return shape.Id;
                    }
                    var textBox = new TextBoxModel { Anchor = anchor, Width = 200, Height = 100 };
                    sheet.TextBoxes.Add(textBox);
                    return textBox.Id;
                }

                var firstTarget = Add(first, 5, 6);
                Add(second, 5, 6);
                var firstRepeat = Add(first, 2, 2);
                Add(second, 2, 2);
                var unrelated = Add(second, 9, 9);
                window.Session.SelectAllVisibleSheets();
                void Select(Guid id, uint row, uint col)
                {
                    window.Session.SelectCell(new CellAddress(first.Id, row, col));
                    typeof(MainWindow).GetField("_selectedDrawingObjectKind", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, kind);
                    typeof(MainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, id);
                }

                Select(firstTarget, 5, 6);
                var pending = (Task)typeof(MainWindow).GetMethod(
                    "OpenFormatPictureDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                var tabs = Find<TabControl>("FormatObjectTabs");
                if (kind == SelectionPaneObjectKind.Picture)
                    Find<CheckBox>("FormatObjectLockAspectBox").IsChecked = false;
                Find<TextBox>("FormatObjectWidthBox").Text = "180";
                Find<TextBox>("FormatObjectHeightBox").Text = "90";
                Find<TextBox>("FormatObjectRotationBox").Text = "45";
                if (kind == SelectionPaneObjectKind.Picture)
                {
                    tabs.SelectedIndex = 1;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    Find<TextBox>("FormatObjectCropLeftBox").Text = "20";
                }
                tabs.SelectedIndex = kind == SelectionPaneObjectKind.Picture ? 2 : 1;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Find<TextBox>("FormatObjectAltTextBox").Text = "Formatted object";
                Find<Button>("FormatObjectOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending.WaitAsync(TimeSpan.FromSeconds(10));

                (double Width, double Height, double Rotation, string? Alt, double Crop) Read(Sheet sheet, uint row, uint col)
                {
                    if (kind == SelectionPaneObjectKind.Picture)
                    {
                        var item = sheet.Pictures.Single(x => x.Anchor.Row == row && x.Anchor.Col == col);
                        return (item.Width, item.Height, item.RotationDegrees, item.AltText, item.CropLeft);
                    }
                    if (kind == SelectionPaneObjectKind.Shape)
                    {
                        var item = sheet.DrawingShapes.Single(x => x.Anchor.Row == row && x.Anchor.Col == col);
                        return (item.Width, item.Height, item.RotationDegrees, item.AltText, 0);
                    }
                    else
                    {
                        var item = sheet.TextBoxes.Single(x => x.Anchor.Row == row && x.Anchor.Col == col);
                        return (item.Width, item.Height, item.RotationDegrees, item.AltText, 0);
                    }
                }
                void Check(Sheet sheet, uint row, uint col)
                {
                    var value = Read(sheet, row, col);
                    value.Width.Should().Be(180);
                    value.Height.Should().Be(90);
                    value.Rotation.Should().Be(45);
                    value.Alt.Should().Be("Formatted object");
                    value.Crop.Should().Be(kind == SelectionPaneObjectKind.Picture ? 0.2 : 0);
                }

                Check(first, 5, 6);
                Check(second, 5, 6);
                if (kind == SelectionPaneObjectKind.Picture)
                {
                    var snapshot = new PictureModel
                    {
                        Anchor = new CellAddress(first.Id, 8, 8), Kind = PictureKind.CellRangeSnapshot,
                        Width = 200, Height = 100
                    };
                    var groupedSnapshot = new PictureModel
                    {
                        Anchor = new CellAddress(second.Id, 8, 8), Kind = PictureKind.CellRangeSnapshot,
                        Width = 200, Height = 100
                    };
                    first.Pictures.Add(snapshot);
                    second.Pictures.Add(groupedSnapshot);
                    Select(snapshot.Id, 8, 8);
                    window.Session.RepeatLastAction().Success.Should().BeTrue();
                    snapshot.Width.Should().Be(180);
                    groupedSnapshot.Width.Should().Be(180);
                    snapshot.AltText.Should().Be("Formatted object");
                    snapshot.CropLeft.Should().Be(0);
                    groupedSnapshot.CropLeft.Should().Be(0);
                }
                Select(firstRepeat, 2, 2);
                window.Session.RepeatLastAction().Success.Should().BeTrue();
                Check(first, 2, 2);
                Check(second, 2, 2);
                Read(second, 9, 9).Width.Should().Be(200);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                Read(first, 2, 2).Width.Should().Be(200);
                Read(second, 2, 2).Width.Should().Be(200);
                window.Session.RedoLastEdit().Success.Should().BeTrue();
                Check(first, 2, 2);
                Check(second, 2, 2);

            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task MissingGroupedObjectLeavesEverySheetUnchanged() => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            var selected = new DrawingShapeModel { Anchor = new CellAddress(first.Id, 5, 6), Width = 120, Height = 70 };
            var unrelated = new DrawingShapeModel { Anchor = new CellAddress(second.Id, 9, 9), Width = 120, Height = 70 };
            first.DrawingShapes.Add(selected);
            second.DrawingShapes.Add(unrelated);
            window.Session.SelectAllVisibleSheets();
            window.Session.SelectCell(selected.Anchor);
            typeof(MainWindow).GetField("_selectedDrawingObjectKind", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, SelectionPaneObjectKind.Shape);
            typeof(MainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, selected.Id);
            var pending = (Task)typeof(MainWindow).GetMethod(
                "OpenFormatPictureDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = window.OwnedWindows.Single();
            T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                .Single(control => AutomationProperties.GetAutomationId(control) == id);
            Find<TextBox>("FormatObjectWidthBox").Text = "180";
            Find<Button>("FormatObjectOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
            selected.Width.Should().Be(120);
            unrelated.Width.Should().Be(120);
            window.Session.CanUndo.Should().BeFalse();
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

}
