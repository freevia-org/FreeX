using Free.Shared.Metafiles;
using Free.Shared.Pdf;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class MetafilePdfReplayTests
{
    [Fact]
    public void Paths_MapDeviceBoundsPreservingFillRuleAndIndependentAlpha()
    {
        var path = new MetafilePathCommand(
            [new MetafileFigure([new(10, 20), new(30, 20), new(30, 40)], true)],
            new MetafileColor(255, 0, 0, 128), new MetafileColor(0, 0, 255), 2, true);
        var group = Assert.IsType<PdfClipGroup>(MetafilePdfReplay.TryCreate(
            new MetafileDrawing(new(10, 20, 20, 20), [path]), 100, 200, 80, 40));
        Assert.Equal((100d, 200d, 80d, 40d), (group.X, group.Y, group.Width, group.Height));
        var opacity = Assert.IsType<PdfOpacityGroup>(group.Ops[0]);
        Assert.Equal(128 / 255d, opacity.Opacity, 8);
        var fill = Assert.IsType<PdfPath>(Assert.Single(opacity.Ops));
        Assert.True(fill.EvenOddFill);
        Assert.Equal(new PdfColor(255, 0, 0), fill.FillColor);
        Assert.Null(fill.StrokeColor);
        Assert.Equal(new PdfPathPoint(100, 240), fill.Contours[0].Start);
        Assert.Equal(new PdfPathPoint(180, 200), fill.Contours[0].Segments[1].End);
        var stroke = Assert.IsType<PdfPath>(group.Ops[1]);
        Assert.Equal(new PdfColor(0, 0, 255), stroke.StrokeColor);
        Assert.Equal(6d, stroke.StrokeWidth);
        Assert.True(stroke.Contours[0].Closed);
    }

    [Fact]
    public void Text_PreservesAnchorFaceRotationUnderlineAndOpacity()
    {
        var text = new MetafileTextCommand("Hello", 20, 30, 10, "Example", 700, true, true,
            new(20, 40, 60, 128), MetafileTextAnchor.Center, MetafileTextBaseline.Baseline, 90, 12);
        var group = Assert.IsType<PdfClipGroup>(MetafilePdfReplay.TryCreate(
            new MetafileDrawing(new(10, 20, 20, 20), [text]), 100, 200, 80, 40));
        var opacity = Assert.IsType<PdfOpacityGroup>(Assert.Single(group.Ops));
        var rotation = Assert.IsType<PdfRotationGroup>(Assert.Single(opacity.Ops));
        Assert.Equal(140d, rotation.CenterX);
        Assert.Equal(220d, rotation.CenterY);
        Assert.Equal(90d, rotation.RotationDegrees, 8);
        var run = Assert.IsType<PdfText>(rotation.Ops[0]);
        Assert.Equal(PdfFontFace.BoldItalic, run.Face);
        Assert.Equal(116d, run.X);
        Assert.Equal(220d, run.Y);
        Assert.Equal(20d, run.FontSize);
        Assert.Equal(2d, run.HorizontalScale);
        Assert.IsType<PdfPath>(rotation.Ops[1]);
    }

    [Fact]
    public void RawImage_EncodesStraightBgraWithoutLosingAlpha()
    {
        var image = new MetafileImageCommand(new(10, 20, 20, 20), 1, 1, [30, 20, 10, 128], null);
        var group = Assert.IsType<PdfClipGroup>(MetafilePdfReplay.TryCreate(
            new MetafileDrawing(new(10, 20, 20, 20), [image]), 100, 200, 80, 40));
        var pdf = Assert.IsType<PdfImage>(Assert.Single(group.Ops));
        Assert.Equal((100d, 200d, 80d, 40d), (pdf.X, pdf.Y, pdf.Width, pdf.Height));
        Assert.Equal("image/png", pdf.ContentType);
        using var bitmap = SKBitmap.Decode(pdf.ImageBytes);
        Assert.NotNull(bitmap);
        var color = bitmap.GetPixel(0, 0);
        Assert.Equal((byte)128, color.Alpha);
        Assert.InRange(color.Red, (byte)9, (byte)11);
        Assert.InRange(color.Green, (byte)19, (byte)21);
        Assert.InRange(color.Blue, (byte)29, (byte)31);
    }

    [Fact]
    public void InvalidOrUnknownCommands_RejectTheEntireReplay()
    {
        var valid = new MetafilePathCommand([new([new(0, 0), new(1, 1)], false)], null, new(0, 0, 0), 1, false);
        var invalid = new MetafileImageCommand(new(0, 0, 1, 1), 2, 2, [1, 2, 3], null);
        Assert.Null(MetafilePdfReplay.TryCreate(new(new(0, 0, 10, 10), [valid, invalid]), 0, 0, 10, 10));
        Assert.Null(MetafilePdfReplay.TryCreate(new(new(0, 0, 10, 10), [valid, new UnknownCommand()]), 0, 0, 10, 10));
        Assert.Null(MetafilePdfReplay.TryCreate(new(new(0, 0, 0, 10), [valid]), 0, 0, 10, 10));
        Assert.Null(MetafilePdfReplay.TryCreate(new(new(0, 0, 10, 10), [valid]), double.NaN, 0, 10, 10));
    }

    private sealed record UnknownCommand : MetafileCommand;
}
