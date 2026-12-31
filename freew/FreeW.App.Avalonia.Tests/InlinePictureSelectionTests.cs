using System.Reflection;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class InlinePictureSelectionTests
{
    [Fact]
    public async Task Inline_WordArt_resize_uses_authored_bounds_and_undoes()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var art = new WordArt("Title") { WidthPt = 160, HeightPt = 40 };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { Run.FromWordArt(art) } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == "WordArt");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object?[] hit = [view.AutomationNodeBounds(node).Center, null];
            ((bool)typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!.Invoke(view, hit)!).Should().BeTrue();
            typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [hit[1]]);
            var rect = view.SelectedDrawingObjectInfo!.Value.Rect;
            rect.Width.Should().BeApproximately(160 * 4.0 / 3, 0.01);
            rect.Height.Should().BeApproximately(40 * 4.0 / 3, 0.01);
            var corner = rect.TopRight;
            var handle = (FloatHandle)typeof(DocumentView).GetMethod("HitTestHandle", flags)!.Invoke(view, [corner])!;
            handle.Should().NotBe(FloatHandle.None);
            typeof(DocumentView).GetMethod("BeginFloatingDrag", flags)!.Invoke(view, [corner, rect, handle]);
            var end = corner + new Vector(20, 40);
            typeof(DocumentView).GetMethod("UpdateFloatDrag", flags)!.Invoke(view, [end, false]);
            typeof(DocumentView).GetMethod("CommitFloatDrag", flags)!.Invoke(view, [end, false]);
            art.WidthPt.Should().NotBe(160);
            art.HeightPt.Should().NotBe(40);
            art.IsFloating.Should().BeFalse();
            view.Undo();
            (art.WidthPt, art.HeightPt).Should().Be((160, 40));
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData("Shape")]
    [InlineData("Chart")]
    [InlineData("SmartArt")]
    public async Task Inline_drawing_handles_resize_without_floating_and_undo(string kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var shape = new Shape(ShapeKind.Rectangle, 160, 40);
            var chart = Chart.Create(ChartKind.Column, ["A"], [1]);
            chart.WidthPt = 160;
            chart.HeightPt = 40;
            var smartArt = SmartArt.Create(SmartArtKind.List, ["A"]);
            smartArt.WidthPt = 160;
            smartArt.HeightPt = 40;
            var run = kind switch
            {
                "Shape" => Run.FromShape(shape),
                "Chart" => Run.FromChart(chart),
                _ => Run.FromSmartArt(smartArt)
            };
            (double, double) Size() => kind switch
            {
                "Shape" => (shape.WidthPt, shape.HeightPt),
                "Chart" => (chart.WidthPt, chart.HeightPt),
                _ => (smartArt.WidthPt, smartArt.HeightPt)
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { run } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == kind);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object?[] hit = [view.AutomationNodeBounds(node).Center, null];
            ((bool)typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!.Invoke(view, hit)!).Should().BeTrue();
            typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [hit[1]]);
            var rect = view.SelectedDrawingObjectInfo!.Value.Rect;
            var corner = rect.BottomRight;
            var handle = (FloatHandle)typeof(DocumentView).GetMethod("HitTestHandle", flags)!.Invoke(view, [corner])!;
            handle.Should().Be(FloatHandle.BottomRight);
            typeof(DocumentView).GetMethod("BeginFloatingDrag", flags)!.Invoke(view, [corner, rect, handle]);
            var end = corner + new Vector(40, 20);
            typeof(DocumentView).GetMethod("UpdateFloatDrag", flags)!.Invoke(view, [end, false]);
            typeof(DocumentView).GetMethod("CommitFloatDrag", flags)!.Invoke(view, [end, false]);
            Size().Item1.Should().BeApproximately(190, 0.01);
            Size().Item2.Should().BeApproximately(55, 0.01);
            view.SelectedFloatingInfo.Should().BeNull();
            view.SelectedDrawingObjectInfo!.Value.Kind.Should().Be(kind);
            view.Undo();
            Size().Should().Be((160, 40));
            if (kind == "Shape")
            {
                view.SelectedFloatingShape().Should().BeSameAs(shape);
                view.SetSelectedShapeSize(180, 50);
                Size().Should().Be((180, 50));
                view.Undo();
                Size().Should().Be((160, 40));
            }
        });
        ran.Should().BeTrue();
    }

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

    [Theory]
    [InlineData(ImageWrapping.Inline)]
    [InlineData(ImageWrapping.Square)]
    public async Task Picture_alignment_formats_the_containing_paragraph_and_undoes(ImageWrapping wrapping)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            using var bitmap = new SKBitmap(4, 4);
            bitmap.Erase(SKColors.Coral);
            using var imageData = SKImage.FromBitmap(bitmap);
            using var png = imageData.Encode(SKEncodedImageFormat.Png, 90);
            var image = new InlineImage(png.ToArray(), 160, 40) { Wrapping = wrapping };
            var paragraph = new Paragraph { Runs = { new Run("Before"), Run.FromImage(image) } };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            if (wrapping == ImageWrapping.Inline)
            {
                var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == "Image");
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                object?[] hit = [view.AutomationNodeBounds(node).Center, null];
                ((bool)typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!.Invoke(view, hit)!).Should().BeTrue();
                typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [hit[1]]);
                view.SelectedFloatingInfo.Should().BeNull();
            }
            else
            {
                view.SelectFloating(0, 1);
            }

            view.SelectedFloatingImage().Should().BeSameAs(image);
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Left);
            view.SetSelectedImageAlignment(TextAlignment.Center);
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
            view.SetSelectedImageAlignment(TextAlignment.Right);
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Right);
            view.Undo();
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
            view.Undo();
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Left);
            view.Redo();
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
            view.SetSelectedImageAlignment(TextAlignment.Left);
            paragraph.Formatting.Alignment.Should().Be(TextAlignment.Left);
            image.Wrapping.Should().Be(wrapping);
        });
        ran.Should().BeTrue();
    }

}
