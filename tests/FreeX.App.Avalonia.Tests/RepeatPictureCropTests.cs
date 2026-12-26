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
public sealed class RepeatPictureCropTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CropAndResetApplyToGroupedPicturesAndRepeat(bool reset) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            PictureModel AddPicture(Sheet sheet, uint row, uint col)
            {
                var picture = new PictureModel
                {
                    Anchor = new CellAddress(sheet.Id, row, col),
                    Kind = PictureKind.Image,
                    Width = 200,
                    Height = 100,
                    CropLeft = 0.1,
                    ImageBytes = [1, 2, 3],
                    ContentType = "image/png"
                };
                sheet.Pictures.Add(picture);
                return picture;
            }

            var firstTarget = AddPicture(first, 5, 6);
            var secondTarget = AddPicture(second, 5, 6);
            var firstRepeat = AddPicture(first, 2, 2);
            var secondRepeat = AddPicture(second, 2, 2);
            var unrelated = AddPicture(second, 9, 9);
            window.Session.SelectAllVisibleSheets();
            void Select(PictureModel picture)
            {
                window.Session.SelectCell(picture.Anchor);
                typeof(MainWindow).GetField("_selectedDrawingObjectKind", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, SelectionPaneObjectKind.Picture);
                typeof(MainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, picture.Id);
            }

            Select(firstTarget);
            if (reset)
                typeof(MainWindow).GetMethod("ResetSelectedPictureCrop", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);
            else
            {
                var pending = (Task)typeof(MainWindow).GetMethod(
                    "OpenPictureCropDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single();
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                Find<TextBox>("PictureCropLeftBox").Text = "20";
                Find<TextBox>("PictureCropTopBox").Text = "5";
                Find<Button>("PictureCropOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
            }

            var left = reset ? 0 : 0.2;
            var top = reset ? 0 : 0.05;
            void Check(PictureModel picture)
            {
                picture.CropLeft.Should().Be(left);
                picture.CropTop.Should().Be(top);
            }

            Check(firstTarget);
            Check(secondTarget);
            Select(firstRepeat);
            window.Session.RepeatLastAction().Success.Should().BeTrue();
            Check(firstRepeat);
            Check(secondRepeat);
            unrelated.CropLeft.Should().Be(0.1);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
            firstRepeat.CropLeft.Should().Be(0.1);
            secondRepeat.CropLeft.Should().Be(0.1);
            window.Session.RedoLastEdit().Success.Should().BeTrue();
            Check(firstRepeat);
            Check(secondRepeat);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
