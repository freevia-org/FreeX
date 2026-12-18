using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PictureInsertionPlacementPlannerTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    [Fact]
    public void InsertObjectPicture_AppliesMetadataToGroupedSheetsAndUndoesTogether()
    {
        var workbook = new Workbook("Grouped objects");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var context = new TestCommandContext(workbook);
        var command = PictureInsertionPlacementPlanner.CreateInsertObjectPictureCommand(
            new CellAddress(second.Id, 4, 3), [first.Id, second.Id, first.Id],
            [1, 2, 3], "image/png", new PictureInsertionSize(50, 30), "report.pdf", "Linked report.pdf");

        command.Apply(context).Success.Should().BeTrue();
        foreach (var sheet in new[] { first, second })
        {
            var picture = sheet.Pictures.Should().ContainSingle().Subject;
            picture.Anchor.Should().Be(new CellAddress(sheet.Id, 4, 3));
            picture.Name.Should().Be("report.pdf");
            picture.Title.Should().Be("report.pdf");
            picture.AltText.Should().Be("Linked report.pdf");
            picture.Width.Should().Be(50);
        }

        command.Revert(context);
        first.Pictures.Should().BeEmpty();
        second.Pictures.Should().BeEmpty();
        command.Apply(context).Success.Should().BeTrue();
        second.Pictures.Should().ContainSingle().Subject.AltText.Should().Be("Linked report.pdf");
    }

    [Fact]
    public void EmbeddedObjectPicture_StoresFileOnGroupedSheetsAndUndoes()
    {
        var workbook = new Workbook("Embedded object");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var file = new PictureEmbeddedFile("report.pdf", [1, 2, 3]);
        var command = PictureInsertionPlacementPlanner.CreateInsertObjectPictureCommand(
            new CellAddress(first.Id, 1, 1), [first.Id, second.Id], [1, 2, 3], "image/png",
            null, "report.pdf", "Embedded report.pdf", embeddedFile: file);
        var context = new TestCommandContext(workbook);
        command.Apply(context).Success.Should().BeTrue();
        foreach (var sheet in new[] { first, second })
            sheet.Pictures.Single().EmbeddedFile.Should().BeEquivalentTo(file);
        command.Revert(context);
        first.Pictures.Should().BeEmpty();
        second.Pictures.Should().BeEmpty();
        command.Apply(context).Success.Should().BeTrue();
        second.Pictures.Single().EmbeddedFile!.Bytes.Should().Equal(file.Bytes);
    }

    [Fact]
    public void LinkedObjectPicture_OpensSourceAndRetainsLinkAcrossUndo()
    {
        var workbook = new Workbook("Linked object");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var context = new TestCommandContext(workbook);
        var path = Path.Combine(Path.GetTempPath(), "report.pdf");
        var command = PictureInsertionPlacementPlanner.CreateInsertObjectPictureCommand(
            new CellAddress(first.Id, 1, 1), [first.Id, second.Id], [1, 2, 3], "image/png",
            null, "report.pdf", "Linked report.pdf", path);

        command.Apply(context).Success.Should().BeTrue();
        foreach (var sheet in new[] { first, second })
        {
            var link = sheet.Pictures.Should().ContainSingle().Subject.Hyperlink;
            link.Should().Be(new DrawingObjectHyperlink(path, "External"));
            HyperlinkNavigationPlanner.TryCreateDrawingObjectPlan(link, null, out var plan).Should().BeTrue();
            plan!.Kind.Should().Be(HyperlinkNavigationKind.LocalFile);
            plan.LocalPath.Should().Be(path);
        }
        command.Revert(context);
        first.Pictures.Should().BeEmpty();
        command.Apply(context).Success.Should().BeTrue();
        first.Pictures.Single().Hyperlink!.Target.Should().Be(path);
    }

    [Fact]
    public void LinkedImage_PreservesExternalTargetAndUsesSessionPreviewAcrossUndoRedo()
    {
        var workbook = new Workbook("Linked image");
        var sheet = workbook.AddSheet("Sheet1");
        var path = Path.Combine(Path.GetTempPath(), "photo.png");
        var command = PictureInsertionPlacementPlanner.CreateInsertObjectPictureCommand(
            new CellAddress(sheet.Id, 1, 1), [sheet.Id], [1, 2, 3], "image/png",
            null, "photo.png", "Linked photo", path, linkImage: true);
        var context = new TestCommandContext(workbook);
        command.Apply(context).Success.Should().BeTrue();
        var picture = sheet.Pictures.Single();
        picture.LinkedImageTarget.Should().Be(new Uri(path).AbsoluteUri);
        picture.ImageBytes.Should().BeNull();
        picture.DisplayImageBytes.Should().Equal(1, 2, 3);
        picture.Hyperlink.Should().BeNull();
        command.Revert(context);
        sheet.Pictures.Should().BeEmpty();
        command.Apply(context).Success.Should().BeTrue();
        sheet.Pictures.Single().LinkedImageTarget.Should().Be(new Uri(path).AbsoluteUri);
        var original = sheet.Pictures.Single();
        var anchor = original.Anchor;
        var paste = new PastePicturesCommand(sheet.Id, new GridRange(anchor, anchor),
            new CellAddress(sheet.Id, 3, 3), [original], transpose: false);
        paste.Apply(context).Success.Should().BeTrue();
        var copy = sheet.Pictures.Last();
        copy.LinkedImageTarget.Should().Be(original.LinkedImageTarget);
        copy.DisplayImageBytes.Should().Equal(1, 2, 3);
        copy.LinkedPreview.Should().NotBeSameAs(original.LinkedPreview);
        copy.LinkedPreview!.Bytes.Should().NotBeSameAs(original.LinkedPreview!.Bytes);
        paste.Revert(context);
    }

    [Fact]
    public void InsertObjectPicture_RollsBackWhenAnotherGroupedSheetBlocksObjects()
    {
        var workbook = new Workbook("Protected objects");
        var active = workbook.AddSheet("Active");
        var protectedSheet = workbook.AddSheet("Protected");
        protectedSheet.IsProtected = true;
        var command = PictureInsertionPlacementPlanner.CreateInsertObjectPictureCommand(
            new CellAddress(active.Id, 1, 1), [active.Id, protectedSheet.Id],
            [1, 2, 3], "image/png", null, "image.png", "Embedded image.png");

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();
        active.Pictures.Should().BeEmpty();
        protectedSheet.Pictures.Should().BeEmpty();
    }

    [Fact]
    public void CreateInsertPictureCommand_UsesDecodedNativeImageSize()
    {
        var workbook = new Workbook("Picture sizing");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 3, 2);
        var command = PictureInsertionPlacementPlanner.CreateInsertPictureCommand(
            sheet.Id,
            anchor,
            [1, 2, 3, 4],
            "image/png",
            new PictureInsertionSize(41, 29));

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var picture = sheet.Pictures.Should().ContainSingle().Subject;
        picture.Anchor.Should().Be(anchor);
        picture.Width.Should().BeApproximately(41, 0.01);
        picture.Height.Should().BeApproximately(29, 0.01);
    }

    [Theory]
    [InlineData(double.NaN, 29)]
    [InlineData(41, double.PositiveInfinity)]
    [InlineData(0, 29)]
    [InlineData(41, -1)]
    public void NormalizeSize_RejectsInvalidDimensions(double width, double height)
    {
        PictureInsertionPlacementPlanner.NormalizeSize(width, height).Should().BeNull();
    }

    [Fact]
    public void CreateInsertPictureCommand_FallsBackToDefaultSizeWhenDecodeFails()
    {
        var workbook = new Workbook("Picture fallback sizing");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 3, 2);
        var command = PictureInsertionPlacementPlanner.CreateInsertPictureCommand(
            sheet.Id,
            anchor,
            [1, 2, 3, 4],
            "image/png");

        command.Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var picture = sheet.Pictures.Should().ContainSingle().Subject;
        picture.Width.Should().Be(PictureInsertionPlacementPlanner.DefaultPictureWidth);
        picture.Height.Should().Be(PictureInsertionPlacementPlanner.DefaultPictureHeight);
    }
}
