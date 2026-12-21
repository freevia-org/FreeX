using FreeP.App.Rendering.Wpf;

namespace FreeP.App.Host.Tests;

public sealed class CharacterRangeWpfTests
{
    [StaFact]
    public void NativeMeasurementReturnsWrappedBidiRectangles()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        var shape = new SlideShape
        {
            Id = 7, ExtentCxEmu = 80 * DrawingMlCoordinateUnits.EmuPerPixel,
            ExtentCyEmu = 180 * DrawingMlCoordinateUnits.EmuPerPixel,
            TextBody = new TextBody { Paragraphs = { new Paragraph
            {
                RightToLeft = true,
                Runs = { new Run { Text = "אבגדה abc אבגדה abc אבגדה", FontSizePt = 16 } }
            } } }
        };
        slide.Shapes.Add(shape);
        using var measure = SlideCanvas.CreateCharacterRangeMeasure(presentation, slide);
        var rects = measure.Measure(shape, 0, (uint)shape.PlainText.Length - 1);
        rects.Should().NotBeNull();
        rects!.Select(r => r.Y).Distinct().Count().Should().BeGreaterThan(1);
    }
}
