using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using FreeX.Core.Calc;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class LinkedPictureRefreshTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task RefreshLoadsLocalImageIntoViewportWithoutChangingLink() =>
        Session.Dispatch(async () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"freex-linked-ui-{Guid.NewGuid():N}.png");
            var window = new MainWindow([]);
            try
            {
                var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII=");
                File.WriteAllBytes(path, png);
                var sheet = window.Session.Workbook.AddSheet("LinkedPicture");
                window.Session.SelectSheet(sheet.Id);
                var picture = new PictureModel
                {
                    Anchor = new CellAddress(sheet.Id, 1, 1),
                    Kind = PictureKind.Image,
                    LinkedImageTarget = new Uri(path).AbsoluteUri
                };
                sheet.Pictures.Add(picture);
                var refresh = typeof(MainWindow).GetMethod("RefreshLinkedPictureAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)refresh.Invoke(window, [picture.Id])!;
                Assert.NotNull(picture.LinkedPreview);
                Assert.Null(picture.ImageBytes);
                var viewport = new ViewportService().GetViewport(window.Session.Workbook, sheet.Id, new ViewportRequest(1, 1, 400, 600));
                var projected = Assert.Single(viewport.DrawingObjects!, item => item.Id == picture.Id);
                Assert.Equal(png, projected.ImageBytes);
                Assert.Equal(new Uri(path).AbsoluteUri, picture.LinkedImageTarget);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                File.Delete(path);
            }
            return true;
        }, CancellationToken.None);
}
