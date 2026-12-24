using System.Reflection;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class InlinePictureSelectionTests
{
    [Fact]
    public async Task Inline_picture_handle_resize_is_anchored_and_undoable()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Coral);
            using var imageData = SKImage.FromBitmap(bitmap);
            using var png = imageData.Encode(SKEncodedImageFormat.Png, 90);
            var image = new InlineImage(png.ToArray(), 160, 40);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { Run.FromImage(image) } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == "Image");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object?[] hit = [view.AutomationNodeBounds(node).Center, null];
            ((bool)typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!.Invoke(view, hit)!).Should().BeTrue();
            typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [hit[1]]);
            var selection = ((int, int, string, Rect))typeof(DocumentView)
                .GetField("_selectedInlineObject", flags)!.GetValue(view)!;
            var rect = selection.Item4;
            var corner = rect.BottomRight;
            var handle = (FloatHandle)typeof(DocumentView).GetMethod("HitTestHandle", flags)!.Invoke(view, [corner])!;
            handle.Should().Be(FloatHandle.BottomRight);
            typeof(DocumentView).GetMethod("BeginFloatingDrag", flags)!.Invoke(view, [corner, rect, handle]);
            var end = corner + new Vector(40, 20);
            typeof(DocumentView).GetMethod("UpdateFloatDrag", flags)!.Invoke(view, [end, false]);
            typeof(DocumentView).GetMethod("CommitFloatDrag", flags)!.Invoke(view, [end, false]);
            image.WidthPt.Should().BeApproximately(190, 0.01);
            image.HeightPt.Should().BeApproximately(55, 0.01);
            image.Wrapping.Should().Be(ImageWrapping.Inline);
            view.Undo();
            (image.WidthPt, image.HeightPt).Should().Be((160, 40));
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Rotated_inline_picture_can_be_selected_edited_and_undone()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Coral);
            using var imageData = SKImage.FromBitmap(bitmap);
            using var png = imageData.Encode(SKEncodedImageFormat.Png, 90);
            var image = new InlineImage(png.ToArray(), 160, 40) { RotationAngle = 90, FlipH = true };
            var paragraph = new Paragraph { Runs = { new Run("Before"), Run.FromImage(image) } };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == "Image");
            var center = view.AutomationNodeBounds(node).Center;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var hit = typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!;
            object?[] outside = [new Point(center.X + 60, center.Y), null];
            ((bool)hit.Invoke(view, outside)!).Should().BeFalse();
            object?[] args = [new Point(center.X, center.Y + 60), null];
            ((bool)hit.Invoke(view, args)!).Should().BeTrue();
            typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [args[1]]);
            view.SelectedFloatingImage().Should().BeSameAs(image);
            view.SelectedDrawingObjectInfo!.Value.RunIndex.Should().Be(1);

            view.SetSelectedImageSize(180, 50);
            (image.WidthPt, image.HeightPt).Should().Be((180, 50));
            view.RotateSelectedFloating(45);
            image.RotationAngle.Should().Be(135);
            view.SetSelectedImageBorder("AABBCC", 2);
            image.BorderColorHex.Should().Be("AABBCC");
            view.Undo();
            view.Undo();
            view.Undo();
            (image.WidthPt, image.HeightPt, image.RotationAngle).Should().Be((160, 40, 90));

            view.SetFloatingWrap(ImageWrapping.Square);
            image.Wrapping.Should().Be(ImageWrapping.Square);
            view.SelectedFloatingInfo!.Value.Kind.Should().Be("Image");
            view.SetFloatingWrap(ImageWrapping.Inline);
            image.Wrapping.Should().Be(ImageWrapping.Inline);
            view.SelectedDrawingObjectInfo!.Value.Kind.Should().Be("Image");
            view.SelectedFloatingInfo.Should().BeNull();
            view.Undo();
            image.Wrapping.Should().Be(ImageWrapping.Square);
            view.SelectedFloatingInfo!.Value.Kind.Should().Be("Image");
            view.Redo();
            image.Wrapping.Should().Be(ImageWrapping.Inline);
            view.SelectedDrawingObjectInfo!.Value.Kind.Should().Be("Image");
        });
        ran.Should().BeTrue();
    }
}
