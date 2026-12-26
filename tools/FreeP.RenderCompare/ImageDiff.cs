using System;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeX.ToolsShared.Wpf;

namespace FreeP.RenderCompare;

/// <summary>
/// Pixel-level image comparison between two PNG files.
///
/// Algorithm (adapted from FreeX.SheetImageCompare / FreeX.ChartFileCompare):
///   Both images are decoded to Bgra32, alpha-composited over white, then compared
///   channel-by-channel (R, G, B only — 3 channels per pixel).
///
/// Metrics reported:
///   MeanChannelDiffPercent — mean absolute channel diff across all pixels, expressed
///     as a percentage of the maximum possible diff (255 × 3 × pixelCount × 100).
///     0.0 = identical; 100.0 = maximally different everywhere.
///   MaxChannelDiff — maximum single-channel absolute difference (0..255).
///
/// Heatmap (optional):
///   Each pixel's mean channel diff (0..255) is mapped to a false-colour scale
///   (blue=0, green=moderate, red=255) for visual inspection.
///
/// The comparison uses the larger of the two image sizes as the canvas.  Pixels
/// that exist in one image but not the other are compared against white (0xFF).
/// </summary>
internal static class ImageDiff
{
    private const int FreePNeutralCaptionRed = 243;
    private const int FreePNeutralCaptionGreen = 244;
    private const int FreePNeutralCaptionBlue = 246;
    private const int FreePNeutralCaptionChannelTolerance = 2;
    private const double FreePNeutralCaptionMinimumRatio = 0.80;

    internal const int DefaultChangedChannelThreshold = 24;

    internal static bool TryWriteCrop(
        string sourcePath,
        WholeWindowVisualEvidenceBounds bounds,
        string destinationPath)
    {
        if (!File.Exists(sourcePath) || !bounds.IsVisible)
            return false;

        var source = WpfImageDiff.LoadBitmap(sourcePath);
        int x = Math.Clamp((int)Math.Floor(bounds.X), 0, source.PixelWidth - 1);
        int y = Math.Clamp((int)Math.Floor(bounds.Y), 0, source.PixelHeight - 1);
        int right = Math.Clamp((int)Math.Ceiling(bounds.X + bounds.Width), x + 1, source.PixelWidth);
        int bottom = Math.Clamp((int)Math.Ceiling(bounds.Y + bounds.Height), y + 1, source.PixelHeight);
        var crop = new CroppedBitmap(source, new Int32Rect(x, y, right - x, bottom - y));
        crop.Freeze();

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(crop));
        using var stream = File.Create(destinationPath);
        encoder.Save(stream);
        return true;
    }

    /// <summary>Compare two PNG files and return metrics. Writes a heatmap if <paramref name="heatmapPath"/> is non-null.</summary>
    internal static DiffResult Compare(string pathA, string pathB, string? heatmapPath = null, Int32Rect? region = null)
    {
        var bmpA = WpfImageDiff.LoadBitmap(pathA);
        var bmpB = WpfImageDiff.LoadBitmap(pathB);

        var widthA  = bmpA.PixelWidth;
        var heightA = bmpA.PixelHeight;
        var widthB  = bmpB.PixelWidth;
        var heightB = bmpB.PixelHeight;

        // Use maximum of the two dimensions as comparison canvas
        var w = Math.Max(widthA, widthB);
        var h = Math.Max(heightA, heightB);
        int originX = 0, originY = 0;
        if (region is { } bounds)
        {
            if (widthA != widthB || heightA != heightB || bounds.X < 0 || bounds.Y < 0 ||
                bounds.Width <= 0 || bounds.Height <= 0 || (long)bounds.X + bounds.Width > widthA ||
                (long)bounds.Y + bounds.Height > heightA)
                throw new ArgumentException("Region requires equal image dimensions and must lie wholly inside both images.", nameof(region));
            originX = bounds.X;
            originY = bounds.Y;
            w = bounds.Width;
            h = bounds.Height;
        }

        var pixA = WpfImageDiff.GetBgra32Pixels(bmpA, widthA, heightA);
        var pixB = WpfImageDiff.GetBgra32Pixels(bmpB, widthB, heightB);

        long totalDiff  = 0;
        int  maxDiff    = 0;
        long pixelCount = (long)w * h;

        // Heatmap data: one byte per pixel = mean channel diff (0..255)
        byte[]? heatPixels = heatmapPath != null ? new byte[pixelCount] : null;

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                // Sample A (white if outside bounds)
                double aR, aG, aB;
                if (x + originX < widthA && y + originY < heightA)
                {
                    var off = ((y + originY) * widthA + x + originX) * 4;
                    var alpha = pixA[off + 3] / 255.0;
                    // Bgra32: B=off+0, G=off+1, R=off+2, A=off+3
                    aB = pixA[off + 0] * alpha + 255.0 * (1.0 - alpha);
                    aG = pixA[off + 1] * alpha + 255.0 * (1.0 - alpha);
                    aR = pixA[off + 2] * alpha + 255.0 * (1.0 - alpha);
                }
                else
                {
                    aR = aG = aB = 255.0;
                }

                // Sample B (white if outside bounds)
                double bR, bG, bB;
                if (x + originX < widthB && y + originY < heightB)
                {
                    var off = ((y + originY) * widthB + x + originX) * 4;
                    var alpha = pixB[off + 3] / 255.0;
                    bB = pixB[off + 0] * alpha + 255.0 * (1.0 - alpha);
                    bG = pixB[off + 1] * alpha + 255.0 * (1.0 - alpha);
                    bR = pixB[off + 2] * alpha + 255.0 * (1.0 - alpha);
                }
                else
                {
                    bR = bG = bB = 255.0;
                }

                var dR = (int)Math.Abs(aR - bR);
                var dG = (int)Math.Abs(aG - bG);
                var dB = (int)Math.Abs(aB - bB);

                totalDiff += dR + dG + dB;

                var channelMax = Math.Max(dR, Math.Max(dG, dB));
                if (channelMax > maxDiff)
                    maxDiff = channelMax;

                if (heatPixels != null)
                    heatPixels[y * w + x] = (byte)Math.Min(255, (dR + dG + dB) / 3);
            }
        }

        double maxPossible = pixelCount * 3.0 * 255.0;
        double meanPct     = maxPossible > 0 ? totalDiff / maxPossible * 100.0 : 0.0;

        if (heatmapPath != null && heatPixels != null)
            WriteHeatmap(heatPixels, w, h, heatmapPath);

        return new DiffResult(widthA, heightA, widthB, heightB, meanPct, maxDiff);
    }

    internal static NormalizedDiffResult CompareNormalized(
        string pathA,
        string pathB,
        int normalizedWidth,
        int normalizedHeight,
        string? heatmapPath = null,
        int changedChannelThreshold = DefaultChangedChannelThreshold)
    {
        var bitmapA = WpfImageDiff.LoadBitmap(pathA);
        var bitmapB = WpfImageDiff.LoadBitmap(pathB);
        var pixelsA = NormalizeOverWhite(bitmapA, normalizedWidth, normalizedHeight);
        var pixelsB = NormalizeOverWhite(bitmapB, normalizedWidth, normalizedHeight);
        var backgroundA = EstimateCornerBackground(pixelsA, normalizedWidth, normalizedHeight);
        var backgroundB = EstimateCornerBackground(pixelsB, normalizedWidth, normalizedHeight);

        long totalDelta = 0;
        var maxDelta = 0;
        long changedPixels = 0;
        long foregroundUnionPixels = 0;
        long foregroundChangedPixels = 0;
        var pixelCount = checked((long)normalizedWidth * normalizedHeight);
        var heatPixels = heatmapPath is null ? null : new byte[checked((int)pixelCount)];

        for (var pixel = 0; pixel < pixelCount; pixel++)
        {
            var offset = checked((int)pixel * 4);
            var dB = Math.Abs(pixelsA[offset] - pixelsB[offset]);
            var dG = Math.Abs(pixelsA[offset + 1] - pixelsB[offset + 1]);
            var dR = Math.Abs(pixelsA[offset + 2] - pixelsB[offset + 2]);
            var pixelMax = Math.Max(dR, Math.Max(dG, dB));
            var changed = pixelMax >= changedChannelThreshold;
            var foreground = IsForeground(pixelsA, offset, backgroundA) ||
                IsForeground(pixelsB, offset, backgroundB);

            totalDelta += dR + dG + dB;
            maxDelta = Math.Max(maxDelta, pixelMax);
            if (changed)
                changedPixels++;
            if (foreground)
            {
                foregroundUnionPixels++;
                if (changed)
                    foregroundChangedPixels++;
            }
            if (heatPixels is not null)
                heatPixels[pixel] = (byte)Math.Min(255, (dR + dG + dB) / 3);
        }

        if (heatmapPath is not null && heatPixels is not null)
            WriteHeatmap(heatPixels, normalizedWidth, normalizedHeight, heatmapPath);

        var meanChannelDelta = pixelCount == 0 ? 0 : totalDelta / (pixelCount * 3d);
        return new NormalizedDiffResult(
            bitmapA.PixelWidth,
            bitmapA.PixelHeight,
            bitmapB.PixelWidth,
            bitmapB.PixelHeight,
            normalizedWidth,
            normalizedHeight,
            pixelCount,
            foregroundUnionPixels,
            changedPixels,
            foregroundChangedPixels,
            pixelCount == 0 ? 0 : changedPixels / (double)pixelCount,
            foregroundUnionPixels == 0 ? 0 : foregroundChangedPixels / (double)foregroundUnionPixels,
            meanChannelDelta,
            maxDelta,
            changedChannelThreshold,
            "alpha-composited-over-white; corner-background-estimate; high-quality-scale-to-logical-96-dpi");
    }

    internal static PerceptualDiffResult CompareDifferenceHash(string pathA, string pathB)
    {
        var hashA = DifferenceHash(WpfImageDiff.LoadBitmap(pathA));
        var hashB = DifferenceHash(WpfImageDiff.LoadBitmap(pathB));
        return new PerceptualDiffResult(
            hashA.ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
            hashB.ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
            BitOperations.PopCount(hashA ^ hashB));
    }

    internal static ImageContentValidation ValidateContent(string path)
    {
        var bitmap = WpfImageDiff.LoadBitmap(path);
        var width = bitmap.PixelWidth;
        var height = bitmap.PixelHeight;
        var pixels = WpfImageDiff.GetBgra32Pixels(bitmap, width, height);
        var pixelCount = checked((long)width * height);
        if (pixelCount == 0)
            return new(width, height, 0, 0, 0, 0, 0, 0, 0, 0, false, ["decoded image has no pixels"]);

        long alphaTotal = 0;
        long opaquePixels = 0;
        long nearTransparentPixels = 0;
        long nearBlackPixels = 0;
        double luminanceTotal = 0;
        double luminanceSquaredTotal = 0;
        var minimumLuminance = 255d;
        var maximumLuminance = 0d;
        var buckets = new bool[32];
        long edgePixels = 0;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                var alpha = pixels[offset + 3];
                var luminance = Luminance(pixels, offset);
                alphaTotal += alpha;
                if (alpha >= 224)
                    opaquePixels++;
                if (alpha <= 16)
                    nearTransparentPixels++;
                if (luminance <= 12 && alpha >= 224)
                    nearBlackPixels++;
                luminanceTotal += luminance;
                luminanceSquaredTotal += luminance * luminance;
                minimumLuminance = Math.Min(minimumLuminance, luminance);
                maximumLuminance = Math.Max(maximumLuminance, luminance);
                buckets[Math.Min(buckets.Length - 1, (int)luminance / 8)] = true;

                if (x > 0 && Math.Abs(luminance - Luminance(pixels, offset - 4)) >= 12)
                    edgePixels++;
                else if (y > 0 && Math.Abs(luminance - Luminance(pixels, offset - width * 4)) >= 12)
                    edgePixels++;
            }
        }

        var meanLuminance = luminanceTotal / pixelCount;
        var variance = Math.Max(0, luminanceSquaredTotal / pixelCount - meanLuminance * meanLuminance);
        var standardDeviation = Math.Sqrt(variance);
        var meanAlpha = alphaTotal / (pixelCount * 255d);
        var opaqueRatio = opaquePixels / (double)pixelCount;
        var nearTransparentRatio = nearTransparentPixels / (double)pixelCount;
        var nearBlackRatio = nearBlackPixels / (double)pixelCount;
        var edgeRatio = edgePixels / (double)pixelCount;
        var populatedBucketCount = buckets.Count(populated => populated);
        var failures = new List<string>();
        if (nearTransparentRatio >= 0.95 || meanAlpha < 0.10)
            failures.Add("capture is near-transparent/blank");
        if (nearBlackRatio >= 0.98)
            failures.Add("capture is uniformly or nearly uniformly black");
        if (maximumLuminance - minimumLuminance < 12 || standardDeviation < 3)
            failures.Add("capture has insufficient luminance variation");
        if (populatedBucketCount < 6)
            failures.Add("capture has insufficient tonal diversity");
        if (edgeRatio < 0.0005)
            failures.Add("capture has insufficient visual edge content");

        return new(
            width,
            height,
            meanAlpha,
            opaqueRatio,
            nearTransparentRatio,
            nearBlackRatio,
            meanLuminance,
            maximumLuminance - minimumLuminance,
            standardDeviation,
            edgeRatio,
            failures.Count == 0,
            failures);
    }

    internal static TitleBarRasterValidation ValidateFreePTitleBarRegion(
        string path,
        WholeWindowVisualEvidenceBounds bounds)
    {
        var bitmap = WpfImageDiff.LoadBitmap(path);
        var pixels = WpfImageDiff.GetBgra32Pixels(bitmap, bitmap.PixelWidth, bitmap.PixelHeight);
        var left = Math.Clamp((int)Math.Floor(bounds.X), 0, bitmap.PixelWidth);
        var top = Math.Clamp((int)Math.Floor(bounds.Y), 0, bitmap.PixelHeight);
        var right = Math.Clamp((int)Math.Ceiling(bounds.X + bounds.Width), left, bitmap.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(bounds.Y + bounds.Height), top, bitmap.PixelHeight);
        long sampledPixels = 0;
        long accentPixels = 0;
        long neutralCaptionPixels = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var offset = (y * bitmap.PixelWidth + x) * 4;
                var blue = pixels[offset];
                var green = pixels[offset + 1];
                var red = pixels[offset + 2];
                var alpha = pixels[offset + 3];
                sampledPixels++;
                if (alpha >= 224 && red >= 130 && red >= green + 40 && red >= blue + 40 && green <= 135 && blue <= 125)
                    accentPixels++;
                // FreeP deliberately uses the Office-like neutral #F3F4F6 caption surface.
                // Keep this path specific enough that a generic light-gray occlusion cannot pass.
                if (alpha >= 224 &&
                    Math.Abs(red - FreePNeutralCaptionRed) <= FreePNeutralCaptionChannelTolerance &&
                    Math.Abs(green - FreePNeutralCaptionGreen) <= FreePNeutralCaptionChannelTolerance &&
                    Math.Abs(blue - FreePNeutralCaptionBlue) <= FreePNeutralCaptionChannelTolerance)
                {
                    neutralCaptionPixels++;
                }
            }
        }

        var accentRatio = sampledPixels == 0 ? 0 : accentPixels / (double)sampledPixels;
        var neutralCaptionRatio = sampledPixels == 0 ? 0 : neutralCaptionPixels / (double)sampledPixels;
        return new(sampledPixels, accentPixels, accentRatio, neutralCaptionPixels, neutralCaptionRatio,
            sampledPixels > 0 && (accentRatio >= 0.40 || neutralCaptionRatio >= FreePNeutralCaptionMinimumRatio));
    }

    private static ulong DifferenceHash(BitmapSource source)
    {
        const int width = 9;
        const int height = 8;
        var pixels = NormalizeOverWhite(source, width, height);
        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width - 1; x++)
            {
                var left = Luminance(pixels, (y * width + x) * 4);
                var right = Luminance(pixels, (y * width + x + 1) * 4);
                if (left > right)
                    hash |= 1UL << bit;
                bit++;
            }
        }
        return hash;
    }

    private static double Luminance(byte[] pixels, int offset) =>
        pixels[offset + 2] * 0.299 + pixels[offset + 1] * 0.587 + pixels[offset] * 0.114;

    private static byte[] NormalizeOverWhite(BitmapSource source, int width, int height)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            drawing.DrawImage(source, new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[checked(width * height * 4)];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static (byte B, byte G, byte R) EstimateCornerBackground(byte[] pixels, int width, int height)
    {
        long b = 0;
        long g = 0;
        long r = 0;
        var count = 0;
        var sampleSize = Math.Min(4, Math.Min(width, height));
        foreach (var origin in new[] { (0, 0), (width - sampleSize, 0), (0, height - sampleSize), (width - sampleSize, height - sampleSize) })
        {
            for (var y = origin.Item2; y < origin.Item2 + sampleSize; y++)
            {
                for (var x = origin.Item1; x < origin.Item1 + sampleSize; x++)
                {
                    var offset = (y * width + x) * 4;
                    b += pixels[offset];
                    g += pixels[offset + 1];
                    r += pixels[offset + 2];
                    count++;
                }
            }
        }
        return ((byte)(b / count), (byte)(g / count), (byte)(r / count));
    }

    private static bool IsForeground(byte[] pixels, int offset, (byte B, byte G, byte R) background) =>
        Math.Max(
            Math.Abs(pixels[offset] - background.B),
            Math.Max(
                Math.Abs(pixels[offset + 1] - background.G),
                Math.Abs(pixels[offset + 2] - background.R))) >= 12;

    // -----------------------------------------------------------------------
    // Heatmap writer — false-colour: blue (diff=0) -> green -> red (diff=255)
    // -----------------------------------------------------------------------
    private static void WriteHeatmap(byte[] heatPixels, int w, int h, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        // Build a Bgra32 buffer
        var buf = new byte[(long)w * h * 4];
        for (var i = 0; i < heatPixels.Length; i++)
        {
            var v = heatPixels[i]; // 0=same .. 255=max diff
            byte r, g, b;
            if (v < 128)
            {
                // blue -> green
                b = (byte)(255 - v * 2);
                g = (byte)(v * 2);
                r = 0;
            }
            else
            {
                // green -> red
                b = 0;
                g = (byte)(255 - (v - 128) * 2);
                r = (byte)((v - 128) * 2);
            }

            var off = i * 4;
            buf[off + 0] = b;
            buf[off + 1] = g;
            buf[off + 2] = r;
            buf[off + 3] = 255;
        }

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, buf, w * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

}

/// <summary>Result of <see cref="ImageDiff.Compare"/>.</summary>
internal sealed record DiffResult(
    int    WidthA,
    int    HeightA,
    int    WidthB,
    int    HeightB,
    double MeanChannelDiffPercent,
    int    MaxChannelDiff);

internal sealed record NormalizedDiffResult(
    int WidthA,
    int HeightA,
    int WidthB,
    int HeightB,
    int NormalizedWidth,
    int NormalizedHeight,
    long ComparedPixelCount,
    long ForegroundUnionPixelCount,
    long ChangedPixelCount,
    long ForegroundChangedPixelCount,
    double ChangedPixelRatio,
    double ForegroundChangedPixelRatio,
    double MeanChannelDelta,
    int MaxChannelDelta,
    int ChangedChannelThreshold,
    string BackgroundHandling);

internal sealed record PerceptualDiffResult(
    string HashA,
    string HashB,
    int HammingDistance);

internal sealed record ImageContentValidation(
    int Width,
    int Height,
    double MeanAlpha,
    double OpaquePixelRatio,
    double NearTransparentPixelRatio,
    double NearBlackPixelRatio,
    double MeanLuminance,
    double LuminanceRange,
    double LuminanceStandardDeviation,
    double EdgePixelRatio,
    bool IsValid,
    IReadOnlyList<string> Failures);

internal sealed record TitleBarRasterValidation(
    long SampledPixelCount,
    long AccentPixelCount,
    double AccentPixelRatio,
    long NeutralCaptionPixelCount,
    double NeutralCaptionPixelRatio,
    bool IsValid);
