using FreeX.Core.Calc;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Calc.Tests;

public sealed class LinkedPictureViewportTests
{
    [Fact]
    public void RefreshedLinkedPictureProjectsPreviewWithoutEmbeddingIt()
    {
        var workbook = new Workbook("Linked");
        var sheet = workbook.AddSheet("Sheet1");
        var picture = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Kind = PictureKind.Image,
            LinkedImageTarget = "photo.png"
        };
        sheet.Pictures.Add(picture);
        var viewport = new ViewportService();
        var request = new ViewportRequest(1, 1, 400, 600);
        var before = Assert.Single(viewport.GetViewport(workbook, sheet.Id, request).DrawingObjects!);
        Assert.Null(before.ImageBytes);

        picture.LinkedPreview = new LinkedPicturePreview([1, 2, 3], "image/png");
        var after = Assert.Single(viewport.GetViewport(workbook, sheet.Id, request).DrawingObjects!);
        Assert.Equal(new byte[] { 1, 2, 3 }, after.ImageBytes);
        Assert.Equal("image/png", after.ImageContentType);
        Assert.Null(picture.ImageBytes);
        Assert.Equal("photo.png", picture.LinkedImageTarget);
    }
}
