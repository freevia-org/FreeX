using System.Reflection;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class InlinePicturePositionTests
{
    [Fact]
    public async Task Inline_position_is_preserved_for_later_wrapping_and_history()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Coral);
            using var imageData = SKImage.FromBitmap(bitmap);
            using var png = imageData.Encode(SKEncodedImageFormat.Png, 90);
            var image = new InlineImage(png.ToArray(), 160, 40)
            {
                HorizontalOffsetPt = 12,
                VerticalOffsetPt = 24,
                HorizontalAnchor = HorizontalAnchor.Column,
                VerticalAnchor = VerticalAnchor.Paragraph
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { new Run("Before"), Run.FromImage(image) } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            view.SetFloatingPosition(72, 144, HorizontalAnchor.Margin, VerticalAnchor.Page);
            Position().Should().Be((12, 24, HorizontalAnchor.Column, VerticalAnchor.Paragraph));

            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == "Image");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object?[] hit = [view.AutomationNodeBounds(node).Center, null];
            ((bool)typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!.Invoke(view, hit)!).Should().BeTrue();
            typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [hit[1]]);
            view.SelectedFloatingInfo.Should().BeNull();
            view.SelectedFloatingImage().Should().BeSameAs(image);

            view.SetFloatingPosition(72, 144, HorizontalAnchor.Margin, VerticalAnchor.Page);
            Position().Should().Be((72, 144, HorizontalAnchor.Margin, VerticalAnchor.Page));
            image.Wrapping.Should().Be(ImageWrapping.Inline);
            view.Undo();
            Position().Should().Be((12, 24, HorizontalAnchor.Column, VerticalAnchor.Paragraph));
            view.Redo();
            Position().Should().Be((72, 144, HorizontalAnchor.Margin, VerticalAnchor.Page));
            view.SetFloatingWrap(ImageWrapping.Square);
            image.Wrapping.Should().Be(ImageWrapping.Square);
            Position().Should().Be((72, 144, HorizontalAnchor.Margin, VerticalAnchor.Page));
            view.SetFloatingPosition(30, 60, HorizontalAnchor.Page, VerticalAnchor.Margin);
            Position().Should().Be((30, 60, HorizontalAnchor.Page, VerticalAnchor.Margin));
            view.Undo();
            Position().Should().Be((72, 144, HorizontalAnchor.Margin, VerticalAnchor.Page));

            (double, double, HorizontalAnchor, VerticalAnchor) Position() =>
                (image.HorizontalOffsetPt, image.VerticalOffsetPt, image.HorizontalAnchor, image.VerticalAnchor);
        });
        ran.Should().BeTrue();
    }
}
