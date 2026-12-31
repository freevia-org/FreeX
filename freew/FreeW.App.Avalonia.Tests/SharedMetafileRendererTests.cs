using Avalonia;
using Avalonia.Media;
using Free.Shared.Metafiles;
using Free.Shared.Metafiles.Avalonia;

namespace FreeW.App.Avalonia.Tests;

public sealed class SharedMetafileRendererTests
{
    [Fact]
    public async Task Draw_ReplaysGeometryAndTextIntoAnAvaloniaDrawing()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var drawing = new MetafileDrawing(new MetafileRect(0, 0, 100, 100),
            [
                new MetafilePathCommand(
                    [new MetafileFigure([new(0, 0), new(50, 0), new(50, 50)], true)],
                    new MetafileColor(255, 0, 0), null, 0, false),
                new MetafileTextCommand("Hello", 10, 20, 12, "Arial", 400, false, false,
                    new MetafileColor(0, 0, 0), MetafileTextAnchor.Left, MetafileTextBaseline.Top, 0, 0)
            ]);
            var group = new DrawingGroup();
            using (var context = group.Open())
                AvaloniaMetafileRenderer.Draw(context, drawing, new Rect(0, 0, 200, 200));
            Assert.NotEmpty(group.Children);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Draw_RejectsEmptyBounds()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var group = new DrawingGroup();
            using (var context = group.Open())
                AvaloniaMetafileRenderer.Draw(context,
                    new MetafileDrawing(new MetafileRect(0, 0, 0, 10), []), new Rect(0, 0, 10, 10));
            Assert.Empty(group.Children);
        });
        Assert.True(ran);
    }
}
