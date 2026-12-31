using FreeW.App.Presentation.DocumentFragments;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentFragmentLinkedImagePreviewTests
{
    private static readonly byte[] PngSignature =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
    ];

    [Fact]
    public void Fragment_resolves_relative_local_image_against_selected_document()
    {
        using var temp = new TestTemporaryDirectory("FreeW.FragmentPreview-");
        var imagePath = Path.Combine(temp.Path, "picture.png");
        File.WriteAllBytes(imagePath, PngSignature);
        var (document, image) = WithLinkedImage("picture.png");
        var path = Path.Combine(temp.Path, "fragment.docx");

        new AvaloniaDocumentFragmentSourceReaderPort().ResolveLinkedImagePreviews(
            new FreeWDocumentFragmentImportSelection("fragment.docx", path, path), document);

        Assert.Equal(PngSignature, image.ResolvedLinkedImageBytes);
        Assert.Empty(image.Bytes);
        Assert.Equal("picture.png", image.LinkedImageTarget);
    }

    [Theory]
    [InlineData("private.txt")]
    [InlineData("missing.png")]
    [InlineData("https://example.invalid/picture.png")]
    public void Fragment_leaves_non_image_missing_and_network_targets_unresolved(string target)
    {
        using var temp = new TestTemporaryDirectory("FreeW.FragmentPreview-");
        File.WriteAllText(Path.Combine(temp.Path, "private.txt"), "not an image");
        var (document, image) = WithLinkedImage(target);
        var path = Path.Combine(temp.Path, "fragment.docx");

        new AvaloniaDocumentFragmentSourceReaderPort().ResolveLinkedImagePreviews(
            new FreeWDocumentFragmentImportSelection("fragment.docx", path, path), document);

        Assert.Null(image.ResolvedLinkedImageBytes);
        Assert.Equal(target, image.LinkedImageTarget);
    }

    private static (TextDocument Document, InlineImage Image) WithLinkedImage(string target)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var image = new InlineImage([], 96, 96, ImageFormat.Png) { LinkedImageTarget = target };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(string.Empty) { Image = image });
        document.Blocks.Add(paragraph);
        return (document, image);
    }
}
