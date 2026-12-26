using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RotatedPictureWordArtAccessibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Picture_bounds_follow_rotation(bool floating)
    {
        var image = new InlineImage([], 160, 60) { AltText = "Rotated picture", RotationAngle = 90 };
        if (floating)
            image.Wrapping = ImageWrapping.Square;

        var bounds = await BoundsFor(Run.FromImage(image), DocumentAccessibilityNodeKind.Image);
        bounds.Width.Should().BeGreaterThan(0);
        bounds.Height.Should().BeGreaterThan(bounds.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WordArt_bounds_follow_rendered_rotation(bool floating)
    {
        var wordArt = new WordArt("Rotated decorative text", WordArtStyle.FillBlue, 24)
        {
            RotationAngle = 90,
            FlipH = true,
            FlipV = true
        };
        if (floating)
            wordArt.Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square };

        var bounds = await BoundsFor(Run.FromWordArt(wordArt), DocumentAccessibilityNodeKind.WordArt);
        bounds.Width.Should().BeGreaterThan(0);
        bounds.Height.Should().BeGreaterThan(bounds.Width);
    }

    private static async Task<Rect> BoundsFor(Run run, DocumentAccessibilityNodeKind kind)
    {
        Rect bounds = default;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { run } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 600));
            view.Arrange(new Rect(0, 0, 800, 600));
            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind == kind);
            bounds = view.AutomationNodeBounds(node);
        });
        ran.Should().BeTrue();
        return bounds;
    }
}
