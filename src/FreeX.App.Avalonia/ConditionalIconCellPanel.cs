using Free.Shared.Drawing.ConditionalFormatting;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeX.App.Presentation.ConditionalFormatting;

namespace FreeX.App.Avalonia;

/// <summary>Places the conditional-format glyph inside the actual arranged cell bounds.</summary>
internal sealed class ConditionalIconCellPanel : Panel
{
    private readonly Viewbox _glyph;
    private readonly double _scale;
    private readonly bool _rightToLeft;

    public ConditionalIconCellPanel(CfIconRenderInstruction icon, double zoomFactor, bool rightToLeft)
    {
        _scale = double.IsFinite(zoomFactor) && zoomFactor > 0 ? zoomFactor : 1;
        _rightToLeft = rightToLeft;
        _glyph = new Viewbox
        {
            Stretch = Stretch.Fill,
            Child = ConditionalFormatIconGlyphFactory.Create(icon, ConditionalIconCellLayoutPlanner.IconSize * _scale),
            IsHitTestVisible = false
        };
        IsHitTestVisible = false;
        Children.Add(_glyph);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _glyph.Measure(new Size(ConditionalIconCellLayoutPlanner.IconSize * _scale,
            ConditionalIconCellLayoutPlanner.IconSize * _scale));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var layout = ConditionalIconCellLayoutPlanner.CalculateCellLayout(
            0, 0, Math.Max(0, finalSize.Width / _scale), Math.Max(0, finalSize.Height / _scale),
            showValue: false, isRightToLeft: _rightToLeft);
        _glyph.Arrange(new Rect(layout.IconLeft * _scale, layout.IconTop * _scale,
            layout.IconSize * _scale, layout.IconSize * _scale));
        return finalSize;
    }
}
