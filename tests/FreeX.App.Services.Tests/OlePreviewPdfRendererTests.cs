using FluentAssertions;
using System.Buffers.Binary;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeX.App.Presentation.Drawing;
using FreeX.App.Presentation.Drawing.Metafile;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Services.Tests;

public sealed class OlePreviewPdfRendererTests
{
    [Fact]
    public void WorkbookExportIncludesCachedObjectImage()
    {
        using var source = new SKBitmap(2, 2);
        source.Erase(new SKColor(20, 180, 40));
        using var png = source.Encode(SKEncodedImageFormat.Png, 100);
        var workbook = new Workbook("Objects");
        var sheet = workbook.AddSheet("Sheet");
        sheet.PrintArea = GridRange.Parse("A1:F8", sheet.Id);
        sheet.OleObjects.Add(new OleObjectModel
        {
            ProgId = "Word.Document.12", PreviewImageBytes = png.ToArray(),
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(1, 0, 1, 0),
                new DrawingAnchorPoint(3, 0, 4, 0))
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(printPlan, workbook));
        var images = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(group => group.Ops.OfType<PdfImage>()).ToArray();
        images.Should().ContainSingle(image => image.ImageBytes.SequenceEqual(png.ToArray()));
        PortablePdfWriter.WriteToBytes(document).Length.Should().BeGreaterThan(100);
    }

    [Fact]
    public void MetafileReplaysPathsTextAndAlphaBitmapWithinObjectClip()
    {
        var meta = new MetafileDrawing(new MetafileRect(10, 20, 100, 50),
        [
            new MetafilePathCommand([new MetafileFigure(
                [new(10, 20), new(110, 20), new(110, 70)], true)], new(255, 0, 0), null, 0, false),
            new MetafileTextCommand("Hello", 20, 30, 10, "Arial", 700, false, false,
                new(0, 0, 0), MetafileTextAnchor.Left, MetafileTextBaseline.Baseline, 0, 25),
            new MetafileImageCommand(new(30, 40, 10, 10), 1, 1, [0, 255, 0, 128], null)
        ]);
        var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(20, 30, 200, 100), default, [], "")
        {
            OlePreview = new OleObjectPreviewPlan(OleObjectPreviewKind.Metafile, null, meta, "Object")
        };
        var ops = new List<PdfDrawOp>();
        OlePreviewPdfRenderer.Add(ops, picture, 300, 1, 1);
        var clip = ops.Should().ContainSingle().Which.Should().BeOfType<PdfClipGroup>().Subject;
        clip.Ops.OfType<PdfPath>().Should().ContainSingle();
        clip.Ops.OfType<PdfText>().Should().ContainSingle(t => t.Text == "Hello" && t.Face == PdfFontFace.Bold);
        var image = clip.Ops.OfType<PdfImage>().Should().ContainSingle().Which;
        image.ContentType.Should().Be("image/png");
        using var bitmap = SKBitmap.Decode(image.ImageBytes);
        bitmap.GetPixel(0, 0).Green.Should().Be(255);
        bitmap.GetPixel(0, 0).Alpha.Should().Be(128);
        PortablePdfWriter.WriteToBytes(new PdfContentDocument([new PdfContentPage(300, 300, ops)]))
            .Length.Should().BeGreaterThan(100);
    }

    [Fact]
    public void MissingPreviewProducesFramedLabel()
    {
        var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(0, 0, 100, 50), default, [], "")
        {
            OlePreview = new OleObjectPreviewPlan(OleObjectPreviewKind.Placeholder, null, null, "Package")
        };
        var ops = new List<PdfDrawOp>();
        OlePreviewPdfRenderer.Add(ops, picture, 100, 1, 1);
        var clip = ops.Should().ContainSingle().Which.Should().BeOfType<PdfClipGroup>().Subject;
        clip.Ops.OfType<PdfText>().Should().ContainSingle(t => t.Text == "Package");
        clip.Ops.OfType<PdfStrokeRect>().Should().ContainSingle();
    }

    [Fact]
    public void UnsupportedRasterUsesLabelInsteadOfInvalidPdfImage()
    {
        var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(0, 0, 100, 50), default, [], "")
        {
            OlePreview = new OleObjectPreviewPlan(OleObjectPreviewKind.Raster, [71, 73, 70, 56, 57, 97], null, "Package")
        };
        var ops = new List<PdfDrawOp>();
        OlePreviewPdfRenderer.Add(ops, picture, 100, 1, 1);
        var clip = ops.Should().ContainSingle().Which.Should().BeOfType<PdfClipGroup>().Subject;
        clip.Ops.OfType<PdfImage>().Should().BeEmpty();
        clip.Ops.OfType<PdfText>().Should().ContainSingle(t => t.Text == "Package");
    }

    [Fact]
    public void BitmapAndGifPreviewsExportAsPngWithCorrectPixels()
    {
        var bmp = new byte[70];
        "BM"u8.CopyTo(bmp);
        void Write32(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(offset), value);
        void Write16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(offset), value);
        Write32(2, bmp.Length); Write32(10, 54); Write32(14, 40);
        Write32(18, 2); Write32(22, 2); Write16(26, 1); Write16(28, 24);
        // Bottom-up rows, padded to four-byte boundaries.
        bmp[54] = 255; bmp[57] = 255;
        bmp[62] = 255; bmp[64] = 255; bmp[66] = 255;

        // Four pixels encoded with a dictionary reference (0, 1, 01).
        var codes = new (int Code, int Bits)[] { (4, 3), (0, 3), (1, 3), (6, 3), (5, 4) };
        var packed = new List<byte>();
        var bit = 0;
        foreach (var (code, bits) in codes)
            for (var i = 0; i < bits; i++, bit++)
            {
                if (bit % 8 == 0) packed.Add(0);
                packed[bit / 8] |= (byte)(((code >> i) & 1) << (bit % 8));
            }
        byte[] gif = [.. "GIF89a"u8.ToArray(), 4, 0, 1, 0, 128, 0, 0,
            255, 0, 0, 0, 255, 0, 0x2c, 0, 0, 0, 0, 4, 0, 1, 0, 0, 2,
            (byte)packed.Count, .. packed, 0, 0x3b];

        static SKBitmap Render(byte[] bytes)
        {
            var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(0, 0, 100, 50), default, [], "")
            {
                OlePreview = new OleObjectPreviewPlan(OleObjectPreviewKind.Raster, bytes, null, "Object")
            };
            var ops = new List<PdfDrawOp>();
            OlePreviewPdfRenderer.Add(ops, picture, 100, 1, 1);
            var image = ((PdfClipGroup)ops.Single()).Ops.OfType<PdfImage>().Single();
            image.ContentType.Should().Be("image/png");
            return SKBitmap.Decode(image.ImageBytes);
        }
        using var bitmap = Render(bmp);
        bitmap.GetPixel(0, 0).Should().Be(new SKColor(255, 0, 255));
        bitmap.GetPixel(0, 1).Should().Be(new SKColor(0, 0, 255));
        using var gifBitmap = Render(gif);
        gifBitmap.GetPixel(0, 0).Should().Be(new SKColor(255, 0, 0));
        gifBitmap.GetPixel(1, 0).Should().Be(new SKColor(0, 255, 0));
        gifBitmap.GetPixel(2, 0).Should().Be(new SKColor(255, 0, 0));
        gifBitmap.GetPixel(3, 0).Should().Be(new SKColor(0, 255, 0));
    }

    [Fact]
    public void TruncatedAndOversizedRasterInputsAreRejected()
    {
        OleRasterDecoder.TryDecode("GIF89a"u8.ToArray()).Should().BeNull();
        OleRasterDecoder.TryDecode([.. "GIF89a"u8.ToArray(), 255, 255, 255, 255, 0, 0, 0]).Should().BeNull();
        OleRasterDecoder.TryDecode("BM"u8.ToArray()).Should().BeNull();
    }

    [Fact]
    public void InterlacedGifRetainsTransparentPixels()
    {
        // Four rows in GIF interlace order 0, 2, 1, 3. Each row has one pixel.
        var codes = new[] { 4, 0, 4, 1, 4, 2, 4, 0, 5 };
        var data = new byte[(codes.Length * 3 + 7) / 8];
        var bit = 0;
        foreach (var code in codes)
            for (var i = 0; i < 3; i++, bit++)
                data[bit / 8] |= (byte)(((code >> i) & 1) << (bit % 8));
        byte[] gif = [.. "GIF89a"u8.ToArray(), 1, 0, 4, 0, 129, 0, 0,
            255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0,
            0x21, 0xf9, 4, 1, 0, 0, 2, 0,
            0x2c, 0, 0, 0, 0, 1, 0, 4, 0, 64, 2, (byte)data.Length, .. data, 0, 0x3b];
        var pixels = OleRasterDecoder.TryDecode(gif)!;
        pixels.Bgra.AsSpan(0, 4).ToArray().Should().Equal(0, 0, 255, 255);
        pixels.Bgra[7].Should().Be(0);
        pixels.Bgra.AsSpan(8, 4).ToArray().Should().Equal(0, 255, 0, 255);
        pixels.Bgra.AsSpan(12, 4).ToArray().Should().Equal(0, 0, 255, 255);
    }

    [Fact]
    public void TopDownIndexedBitmapUsesItsPalette()
    {
        var bmp = new byte[66];
        "BM"u8.CopyTo(bmp);
        void Write32(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(offset), value);
        void Write16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(offset), value);
        Write32(10, 62); Write32(14, 40); Write32(18, 2); Write32(22, -1);
        Write16(26, 1); Write16(28, 1);
        bmp[56] = 255; bmp[59] = 255;
        bmp[62] = 0x40;
        var pixels = OleRasterDecoder.TryDecode(bmp)!;
        pixels.Bgra.Should().Equal(0, 0, 255, 255, 0, 255, 0, 255);
    }

    [Fact]
    public void BitmapBitfieldsUseDeclaredChannelMasks()
    {
        var bmp = new byte[70];
        "BM"u8.CopyTo(bmp);
        void Write32(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(offset), value);
        void Write16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(bmp.AsSpan(offset), value);
        Write32(10, 66); Write32(14, 40); Write32(18, 2); Write32(22, 1);
        Write16(26, 1); Write16(28, 16); Write32(30, 3);
        Write32(54, 0xf800); Write32(58, 0x07e0); Write32(62, 0x001f);
        Write16(66, 0xf800); Write16(68, 0x07e0);
        OleRasterDecoder.TryDecode(bmp)!.Bgra.Should().Equal(0, 0, 255, 255, 0, 255, 0, 255);
    }
}
