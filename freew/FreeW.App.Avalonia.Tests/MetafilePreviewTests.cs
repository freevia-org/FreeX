using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

// Pixel assertions need the real Skia backend. The ordinary FreeW test application
// uses the headless drawing stub, which cannot encode or sample rendered pixels.
public sealed class MetafileSkiaApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<MetafileSkiaApp>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class MetafilePreviewTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.StartNew(typeof(MetafileSkiaApp));

    [Fact]
    public Task EmfPreviewIsCachedAndExportedWithoutChangingTheOriginal() => Session.Dispatch(() =>
    {
        var bytes = RectangleEmf();
        var original = bytes.ToArray();
        var image = new InlineImage(bytes, 144, 72, ImageFormat.Emf);
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph { Runs = { new Run("Before"), Run.FromImage(image), new Run("After") } });
        var view = new DocumentView();
        view.LoadDocument(document);

        var bitmap = view.DecodeBitmap(image);
        Assert.NotNull(bitmap);
        Assert.Same(bitmap, view.DecodeBitmap(image));
        using var encoded = new MemoryStream();
        bitmap!.Save(encoded);
        using var pixels = SKBitmap.Decode(encoded.ToArray());
        Assert.NotNull(pixels);
        var center = pixels!.GetPixel(pixels.Width / 2, pixels.Height / 2);
        Assert.True(center.Red > 180 && center.Green < 70 && center.Blue < 70 && center.Alpha > 200,
            $"Expected a red rectangle, got {center}.");

        var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
        Assert.Contains(ops.OfType<PdfClipGroup>(), group => group.Ops.OfType<PdfPath>().Any());
        Assert.Empty(ops.OfType<PdfImage>());

        // Effects must use the adjusted bitmap, not the unmodified vector source.
        image.BrightnessPct = 10;
        view.LoadDocument(document);
        var pdfImage = Assert.Single(view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfImage>());
        Assert.Equal("image/png", pdfImage.ContentType);
        using var exported = SKBitmap.Decode(pdfImage.ImageBytes);
        Assert.NotNull(exported);
        Assert.Equal(original, image.Bytes);
        Assert.Equal(ImageFormat.Emf, image.Format);
    }, CancellationToken.None);

    [Fact]
    public Task WmfPreviewRendersAndRetainsOriginalBytes() => Session.Dispatch(() =>
    {
        var bytes = RectangleWmf();
        var original = bytes.ToArray();
        var image = new InlineImage(bytes, 144, 72, ImageFormat.Wmf);
        var view = new DocumentView();
        view.LoadDocument(TextDocument.CreateEmpty());
        var bitmap = view.DecodeBitmap(image);
        Assert.NotNull(bitmap);
        using var encoded = new MemoryStream();
        bitmap!.Save(encoded);
        using var pixels = SKBitmap.Decode(encoded.ToArray());
        Assert.NotNull(pixels);
        var center = pixels!.GetPixel(pixels.Width / 2, pixels.Height / 2);
        Assert.True(center.Red > 180 && center.Green < 70 && center.Blue < 70 && center.Alpha > 200,
            $"Expected a red rectangle, got {center}.");
        Assert.Equal(original, image.Bytes);
    }, CancellationToken.None);

    private static byte[] RectangleWmf()
    {
        static byte[] Words(params short[] words) => words.SelectMany(BitConverter.GetBytes).ToArray();
        static byte[] Record(ushort function, byte[] payload) =>
            BitConverter.GetBytes((uint)((6 + payload.Length) / 2))
                .Concat(BitConverter.GetBytes(function)).Concat(payload).ToArray();

        var records = new[]
        {
            Record(0x02FC, [.. Words(0), 255, 0, 0, 0, .. Words(0)]),
            Record(0x012D, Words(0)),
            Record(0x041B, Words(100, 100, 0, 0)),
            Record(0, [])
        };
        var bytes = new byte[40 + records.Sum(r => r.Length)];
        BitConverter.GetBytes(0x9AC6CDD7u).CopyTo(bytes, 0);
        Words(0, 0, 100, 100, 100).CopyTo(bytes, 6);
        ushort checksum = 0;
        for (var i = 0; i < 20; i += 2)
            checksum ^= BitConverter.ToUInt16(bytes, i);
        BitConverter.GetBytes(checksum).CopyTo(bytes, 20);
        Words(1, 9, 0x300).CopyTo(bytes, 22);
        BitConverter.GetBytes((uint)((bytes.Length - 22) / 2)).CopyTo(bytes, 28);
        BitConverter.GetBytes((ushort)8).CopyTo(bytes, 32);
        var offset = 40;
        foreach (var record in records)
        {
            record.CopyTo(bytes, offset);
            offset += record.Length;
        }
        return bytes;
    }

    [Fact]
    public Task MalformedMetafileUsesPlaceholderWithoutChangingSource() => Session.Dispatch(() =>
    {
        byte[] bytes = [1, 0, 0, 0, 88, 0, 0, 0];
        var image = new InlineImage(bytes, 144, 72, ImageFormat.Emf);
        var view = new DocumentView();
        view.LoadDocument(TextDocument.CreateEmpty());
        Assert.Null(view.DecodeBitmap(image));
        Assert.Equal(bytes, image.Bytes);
    }, CancellationToken.None);

    [Fact]
    public Task PreviewRejectsNonFiniteGeometryAndBoundsLargeImages() => Session.Dispatch(() =>
    {
        var bytes = RectangleEmf();
        Assert.Null(AvaloniaMetafilePreview.TryRender(new InlineImage(bytes, double.NaN, 10, ImageFormat.Emf)));
        Assert.Null(AvaloniaMetafilePreview.TryRender(new InlineImage(bytes, 10, double.PositiveInfinity, ImageFormat.Emf)));
        Assert.Null(AvaloniaMetafilePreview.TryRender(new InlineImage(bytes, 0, 10, ImageFormat.Emf)));
        using var bitmap = AvaloniaMetafilePreview.TryRender(new InlineImage(bytes, 1_000_000, 10, ImageFormat.Emf));
        Assert.NotNull(bitmap);
        Assert.InRange(bitmap!.PixelSize.Width, 1, 4096);
        Assert.InRange(bitmap.PixelSize.Height, 1, 4096);
    }, CancellationToken.None);

    // EMR_HEADER, a solid red brush, a null pen, a rectangle and EMR_EOF.
    private static byte[] RectangleEmf()
    {
        static void Put(byte[] bytes, int offset, int value) =>
            BitConverter.GetBytes(value).CopyTo(bytes, offset);
        static byte[] Record(int type, params int[] values)
        {
            var bytes = new byte[8 + 4 * values.Length];
            Put(bytes, 0, type);
            Put(bytes, 4, bytes.Length);
            for (var i = 0; i < values.Length; i++) Put(bytes, 8 + 4 * i, values[i]);
            return bytes;
        }

        var header = new byte[88];
        Put(header, 0, 1);
        Put(header, 4, 88);
        Put(header, 16, 99);
        Put(header, 20, 49);
        Put(header, 32, 2500);
        Put(header, 36, 1250);
        Put(header, 40, 0x464D4520);
        Put(header, 44, 0x10000);
        Put(header, 72, 1000);
        Put(header, 76, 1000);
        Put(header, 80, 250);
        Put(header, 84, 250);
        var records = new[]
        {
            Record(39, 1, 0, 0x000000FF, 0),
            Record(37, 1),
            Record(37, unchecked((int)0x80000008)),
            Record(43, 0, 0, 100, 50),
            Record(14, 0, 0, 20)
        };
        var length = header.Length + records.Sum(record => record.Length);
        Put(header, 48, length);
        Put(header, 52, records.Length + 1);
        header[56] = 2; // handle table size
        return header.Concat(records.SelectMany(record => record)).ToArray();
    }
}
