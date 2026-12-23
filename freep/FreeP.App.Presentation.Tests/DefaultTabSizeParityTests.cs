using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class DefaultTabSizeParityTests
{
    [Fact]
    public void TabPlannerUsesAuthoredIntervalAfterExplicitStops()
    {
        var paragraph = new ResolvedParagraph
        {
            DefaultTabSizeDip = 48,
            Runs = new[] { new ResolvedRun { Text = "A\tB\tC\tD" } },
            TabStops = new[] { new ResolvedTabStop { PositionDip = 60 } }
        };

        var plan = TextLayoutPlanner.PlanTabStops(paragraph, 100, (_, text) => text.Length * 10);

        plan.Segments.Should().Equal(
            new TextTabSegmentPlacement(0, "A", 100),
            new TextTabSegmentPlacement(0, "B", 160),
            new TextTabSegmentPlacement(0, "C", 196),
            new TextTabSegmentPlacement(0, "D", 244));
    }

    [Fact]
    public void ParagraphAndListStyleIntervalsSurvivePptxAndCloning()
    {
        var body = new TextBody { LstStyle = new TextStyleLevels() };
        body.LstStyle[0] = new TextStyleLevel { DefaultTabSizeEmu = 685800 };
        var paragraph = new Paragraph { DefaultTabSizeEmu = 457200 };
        paragraph.Runs.Add(new Run { Text = "A\tB" });
        body.Paragraphs.Add(paragraph);
        var presentation = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.AutoShape, TextBody = body,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000
        });
        presentation.Slides.Add(slide);

        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var xml = zip.GetEntry("ppt/slides/slide1.xml")!.Open();
            var doc = XDocument.Load(xml);
            XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
            doc.Descendants(a + "pPr").Single().Attribute("defTabSz")!.Value.Should().Be("457200");
            doc.Descendants(a + "lvl1pPr").Single().Attribute("defTabSz")!.Value.Should().Be("685800");
        }

        output.Position = 0;
        var loaded = PptxPackageReader.Read(output).Slides[0].Shapes[0].TextBody!;
        loaded.Paragraphs[0].DefaultTabSizeEmu.Should().Be(457200);
        loaded.LstStyle![0]!.DefaultTabSizeEmu.Should().Be(685800);
        var clone = TextBodyModelCloner.CloneTextBody(loaded)!;
        clone.Paragraphs[0].DefaultTabSizeEmu.Should().Be(457200);
        clone.LstStyle![0]!.DefaultTabSizeEmu.Should().Be(685800);
    }
}
