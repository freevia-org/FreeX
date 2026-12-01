using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OxyPlot;
using OxyPlot.Wpf;
using OxyHorizontalAlignment = OxyPlot.HorizontalAlignment;
using OxyVerticalAlignment = OxyPlot.VerticalAlignment;

namespace FreeX.App.UI;

/// <summary>Renders rich chart text with WPF typeface styles that OxyPlot's IRenderContext omits.</summary>
internal sealed class WpfChartRenderContext(Canvas canvas) : CanvasRenderContext(canvas)
{
    public OxySize MeasureStyledText(string text, string? fontFamily, double fontSize, double fontWeight, bool italic)
    {
        if (!italic)
            return MeasureText(text, fontFamily, fontSize, fontWeight);

        if (string.IsNullOrEmpty(text))
            return OxySize.Empty;

        var textBlock = CreateTextBlock(text, fontFamily, fontSize, fontWeight, italic);
        textBlock.Measure(new Size(1000, 1000));
        return new OxySize(textBlock.DesiredSize.Width, textBlock.DesiredSize.Height);
    }

    public void DrawStyledText(
        ScreenPoint point,
        string text,
        OxyColor fill,
        string? fontFamily,
        double fontSize,
        double fontWeight,
        double rotate,
        OxyHorizontalAlignment horizontalAlignment,
        OxyVerticalAlignment verticalAlignment,
        OxySize? maxSize,
        bool italic)
    {
        if (!italic)
        {
            DrawText(point, text, fill, fontFamily, fontSize, fontWeight, rotate, horizontalAlignment, verticalAlignment, maxSize);
            return;
        }

        var textBlock = CreateTextBlock(text, fontFamily, fontSize, fontWeight, italic: true);
        textBlock.Foreground = GetCachedBrush(fill);

        var dx = 0d;
        var dy = 0d;
        if (maxSize is not null || horizontalAlignment != OxyHorizontalAlignment.Left || verticalAlignment != OxyVerticalAlignment.Top)
        {
            textBlock.Measure(new Size(1000, 1000));
            var size = textBlock.DesiredSize;
            if (maxSize is { } constraint)
            {
                if (size.Width > constraint.Width + 1e-3)
                    size.Width = Math.Max(constraint.Width, 0);
                if (size.Height > constraint.Height + 1e-3)
                    size.Height = Math.Max(constraint.Height, 0);
                textBlock.Width = size.Width;
                textBlock.Height = size.Height;
            }

            if (horizontalAlignment == OxyHorizontalAlignment.Center)
                dx = -size.Width / 2;
            else if (horizontalAlignment == OxyHorizontalAlignment.Right)
                dx = -size.Width;

            if (verticalAlignment == OxyVerticalAlignment.Middle)
                dy = -size.Height / 2;
            else if (verticalAlignment == OxyVerticalAlignment.Bottom)
                dy = -size.Height;
        }

        var transform = new TransformGroup();
        transform.Children.Add(new TranslateTransform(dx, dy));
        if (Math.Abs(rotate) > double.Epsilon)
            transform.Children.Add(new RotateTransform(rotate));
        transform.Children.Add(new TranslateTransform(point.X, point.Y));
        textBlock.RenderTransform = transform;
        if (textBlock.Clip is not null)
            textBlock.Clip.Transform = textBlock.RenderTransform.Inverse as Transform;
        textBlock.SetValue(RenderOptions.ClearTypeHintProperty, ClearTypeHint.Enabled);
    }

    private TextBlock CreateTextBlock(string text, string? fontFamily, double fontSize, double fontWeight, bool italic)
    {
        var textBlock = CreateAndAdd<TextBlock>();
        textBlock.Text = text;
        if (!string.IsNullOrWhiteSpace(fontFamily))
            textBlock.FontFamily = new FontFamily(fontFamily);
        if (fontSize > 0)
            textBlock.FontSize = fontSize;
        if (fontWeight > 0)
            textBlock.FontWeight = fontWeight > 400 ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal;
        textBlock.FontStyle = italic ? FontStyles.Italic : FontStyles.Normal;
        TextOptions.SetTextFormattingMode(textBlock, TextFormattingMode);
        return textBlock;
    }
}

/// <summary>WPF PNG exporter that supplies the chart renderer's rich-text-aware OxyPlot context.</summary>
internal sealed class WpfChartPngExporter : IExporter
{
    public int Width { get; init; }
    public int Height { get; init; }
    public double Resolution { get; init; }

    public void Export(IPlotModel model, Stream stream)
    {
        var bitmap = ExportToBitmap(model);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    private BitmapSource ExportToBitmap(IPlotModel model)
    {
        var scale = 96d / Resolution;
        var canvas = new Canvas
        {
            Width = Width * scale,
            Height = Height * scale,
            Background = model.Background.ToBrush(),
        };
        canvas.Measure(new Size(canvas.Width, canvas.Height));
        canvas.Arrange(new Rect(0, 0, canvas.Width, canvas.Height));

        var renderContext = new WpfChartRenderContext(canvas) { RendersToScreen = false };
        renderContext.TextFormattingMode = TextFormattingMode.Ideal;
        renderContext.DpiScale = Resolution / 96;
        model.Update(true);
        model.Render(renderContext, new OxyRect(0, 0, canvas.Width, canvas.Height));

        canvas.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Width, Height, Resolution, Resolution, PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        return bitmap;
    }
}
