using FreeX.App.Services;
using Xunit;

namespace FreeX.App.Services.Tests;

public sealed class LinkedPicturePreviewLoaderTests
{
    [Fact]
    public void ResolvesRelativeAndFilePathsAgainstWorkbook()
    {
        var workbook = Path.Combine(Path.GetTempPath(), "book.xlsx");
        Assert.True(LinkedPicturePreviewLoader.TryResolveLocalPath("images/a%20b.png", workbook, out var relative));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(workbook)!, "images", "a b.png"), relative);
        var absolute = Path.Combine(Path.GetTempPath(), "picture.png");
        Assert.True(LinkedPicturePreviewLoader.TryResolveLocalPath(new Uri(absolute).AbsoluteUri, workbook, out var resolved));
        Assert.Equal(absolute, resolved);
    }

    [Theory]
    [InlineData("https://example.com/image.png")]
    [InlineData("file://server/share/image.png")]
    [InlineData("//server/share/image.png")]
    [InlineData("relative.png")]
    public void RejectsRemoteOrUnresolvableTargets(string target)
    {
        Assert.False(LinkedPicturePreviewLoader.TryResolveLocalPath(target, null, out _));
    }

    [Fact]
    public async Task ReadsSupportedLocalImageAndRejectsUnsupportedFiles()
    {
        var path = Path.Combine(Path.GetTempPath(), $"freex-linked-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            var preview = await LinkedPicturePreviewLoader.ReadAsync(path);
            Assert.NotNull(preview);
            Assert.Equal(new byte[] { 1, 2, 3 }, preview.Bytes);
            Assert.Equal("image/png", preview.ContentType);
            Assert.Null(await LinkedPicturePreviewLoader.ReadAsync(path + ".txt"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
