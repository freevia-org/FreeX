using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class FieldThemeColorRoundTripTests
{
    [Fact]
    public void AuthoredFieldThemeColorAndOpacitySurviveSaveAndReopen()
    {
        var deck = new Presentation();
        var slide = new Slide();
        var body = new TextBody();
        body.Paragraphs.Add(new Paragraph
        {
            Runs = { new Run { Text = "1", Field = new FieldRun
            {
                FieldType = "slidenum",
                ThemeColor = new ThemeAwareColor(new SrgbColor(68, 114, 196),
                    new SchemeColorRef { Slot = ThemeColorSlot.Accent1, RoleName = "accent1" }, 128)
            } } }
        });
        slide.Shapes.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000, TextBody = body
        });
        deck.Slides.Add(slide);

        using var authored = new MemoryStream();
        PptxPackageWriter.Write(deck, authored);
        authored.Position = 0;
        var imported = PptxPackageReader.Read(authored);
        var field = imported.Slides[0].Shapes[0].TextBody!.Paragraphs[0].Runs[0].Field!;
        Assert.Equal(ThemeColorSlot.Accent1, field.ThemeColor!.SchemeColor!.Slot);
        Assert.Equal((byte)128, field.Clone().ThemeColor!.Alpha);

        using var saved = new MemoryStream();
        PptxPackageWriter.Write(imported, saved);
        using var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read);
        using var xml = zip.GetEntry("ppt/slides/slide1.xml")!.Open();
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var color = XDocument.Load(xml).Descendants(a + "fld").Single()
            .Descendants(a + "schemeClr").Single();
        Assert.Equal("accent1", (string?)color.Attribute("val"));
        Assert.NotNull(color.Element(a + "alpha"));

        var reopened = PptxPackageReader.Read(new MemoryStream(saved.ToArray()));
        var restored = reopened.Slides[0].Shapes[0].TextBody!.Paragraphs[0].Runs[0].Field!;
        Assert.Equal((byte)128, restored.ThemeColor!.Alpha);
        Assert.Equal(ThemeColorSlot.Accent1, restored.ThemeColor.SchemeColor!.Slot);
    }
}
