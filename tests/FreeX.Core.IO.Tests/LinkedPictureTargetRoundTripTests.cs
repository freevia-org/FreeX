using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class LinkedPictureTargetRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkedPictureRetainsTargetWithoutEmbeddingSessionPreview(bool xlsx)
    {
        var workbook = new Workbook("Linked");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Pictures.Add(new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Kind = PictureKind.Image,
            LinkedImageTarget = "file:///data/photo.png",
            LinkedPreview = new LinkedPicturePreview([1, 2, 3], "image/png")
        });
        IFileAdapter adapter = xlsx ? new XlsxFileAdapter() : new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var picture = Assert.Single(adapter.Load(stream).Sheets[0].Pictures);
        Assert.Equal("file:///data/photo.png", picture.LinkedImageTarget);
        Assert.Null(picture.LinkedPreview);
        Assert.Empty(picture.ImageBytes ?? []);
    }
}
