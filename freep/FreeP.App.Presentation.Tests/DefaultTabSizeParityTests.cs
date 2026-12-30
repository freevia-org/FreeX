using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class DefaultTabSizeParityTests
{
    [Fact]
    public void StyleTabStopsSurviveRoundTripAndParagraphOverrides()
    {
        var presentation = new Presentation();
        var slide = new Slide();
        presentation.Slides.Add(slide);
        var body = new TextBody { LstStyle = new TextStyleLevels() };
        body.LstStyle[0] = new TextStyleLevel
        {
            TabStops = [new TabStop { PositionEmu = 685800, Alignment = TabStopAlignment.Decimal }]
        };
        var inherited = new Paragraph();
        inherited.Runs.Add(new Run { Text = "A\t1.2" });
        body.Paragraphs.Add(inherited);
        var overridden = new Paragraph();
        overridden.Runs.Add(new Run { Text = "B\tC" });
        overridden.TabStops.Add(new TabStop { PositionEmu = 914400, Alignment = TabStopAlignment.Right });
        body.Paragraphs.Add(overridden);
        var table = new TableShape();
        table.ColumnWidthsEmu.Add(2000000);
        var row = new TableRow { HeightEmu = 1000000 };
        row.Cells.Add(new TableCell { TextBody = body });
        table.Rows.Add(row);
        slide.Shapes.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.Table, Table = table,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000
        });

        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        var loaded = PptxPackageReader.Read(output);
        var paragraphs = SlideCompositor.Compose(loaded, loaded.Slides[0])
            .OfType<DrawOp.Table>().Single().Cells.Single().Text!.Paragraphs;
        paragraphs[0].TabStops.Should().ContainSingle()
            .Which.Should().Match<ResolvedTabStop>(t => t.PositionDip == 72 && t.Alignment == TabStopAlignment.Decimal);
        paragraphs[1].TabStops.Should().ContainSingle()
            .Which.Should().Match<ResolvedTabStop>(t => t.PositionDip == 96 && t.Alignment == TabStopAlignment.Right);

        using var saved = new MemoryStream();
        PptxPackageWriter.Write(loaded, saved);
        saved.Position = 0;
        var reopened = PptxPackageReader.Read(saved);
        SlideCompositor.Compose(reopened, reopened.Slides[0]).OfType<DrawOp.Table>()
            .Single().Cells.Single().Text!.Paragraphs[0].TabStops[0].Alignment.Should().Be(TabStopAlignment.Decimal);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, 300)]
    public void RtlLeadingTabLeaderStartsAtTheParagraphEdge(double width, double expectedEdge)
    {
        var paragraph = new ResolvedParagraph
        {
            RightToLeft = true,
            Runs = new[] { new ResolvedRun { Text = "\tA" } },
            TabStops = new[] { new ResolvedTabStop { PositionDip = 48,
                Alignment = TabStopAlignment.Right, Leader = TabStopLeader.Dots } }
        };
        double start = 100;
        double edge = width == 0 ? 158 : expectedEdge;
        var placements = TextLayoutPlanner.PlanEffectRunPlacements(
            paragraph, start, (_, value, _) => value.Length * 10, width);
        placements.Select(p => (p.Text, p.X)).Should().Equal(
            ("....", edge - 48), ("A", edge - 58));

        var draws = new List<(string Text, double X)>();
        TextNativeRenderSequence.RenderTabs(paragraph, start, 0, paragraph.TabStops,
            (_, value, _) => new TextNativeArtifact<string>(value, value.Length * 10, 8, 10),
            (value, x, _) => draws.Add((value, x)), width);
        draws.Should().Equal(("....", edge - 48), ("A", edge - 58));
    }

    [Fact]
    public void TabIntervalWalksPastLevelsWithUnrelatedProperties()
    {
        var style = new TextStyleLevels { DefaultTabSizeEmu = 914400 };
        style[0] = new TextStyleLevel { DefaultTabSizeEmu = 457200 };
        style[1] = new TextStyleLevel { MarginLeftEmu = 1000 };
        style.ResolveDefaultTabSizeEmu(2).Should().Be(457200);
        style[1]!.DefaultTabSizeEmu = 228600;
        style.ResolveDefaultTabSizeEmu(2).Should().Be(228600);
        style[0]!.DefaultTabSizeEmu = null;
        style[1]!.DefaultTabSizeEmu = null;
        style.ResolveDefaultTabSizeEmu(2).Should().Be(914400);
    }

    [Fact]
    public void RtlEffectTabsAdvanceFromTheRightEdgeInLogicalOrder()
    {
        var paragraph = new ResolvedParagraph
        {
            RightToLeft = true,
            DefaultTabSizeDip = 48,
            Runs = new[] { new ResolvedRun { Text = "A\tB\tC" } }
        };
        var segments = TextLayoutPlanner.PlanEffectRunPlacements(
            paragraph, 100, (_, value, _) => value.Length * 10, availableWidth: 200);
        segments.Select(s => (s.Text, s.X)).Should().Equal(("A", 290d), ("B", 242d), ("C", 194d));
    }

    [Fact]
    public void DefaultParagraphTabSizeSurvivesAndInheritsAcrossStyleLayers()
    {
        var body = new TextBody { LstStyle = new TextStyleLevels { DefaultTabSizeEmu = 457200 } };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "A\tB" });
        body.Paragraphs.Add(paragraph);
        var deck = new Presentation();
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 2, Kind = SlideShapeKind.AutoShape, TextBody = body,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000 });
        deck.Slides.Add(slide);
        using var output = new MemoryStream();
        PptxPackageWriter.Write(deck, output);
        output.Position = 0;
        var loaded = PptxPackageReader.Read(output);
        var loadedBody = loaded.Slides[0].Shapes[0].TextBody!;
        loadedBody.LstStyle!.DefaultTabSizeEmu.Should().Be(457200);
        TextBodyModelCloner.CloneTextBody(loadedBody)!.LstStyle!.DefaultTabSizeEmu.Should().Be(457200);
        var resolved = SlideCompositor.Compose(loaded, loaded.Slides[0])
            .OfType<DrawOp.Shape>().Single().Text!.Paragraphs.Single();
        resolved.DefaultTabSizeDip.Should().Be(48);

        var master = new MasterTextStyles();
        master.BodyStyle.DefaultTabSizeEmu = 228600;
        var layout = new TextBody { LstStyle = new TextStyleLevels { DefaultTabSizeEmu = 685800 } };
        var shapeStyle = new TextStyleLevels();
        SlideCompositor.ResolveTextStyleInheritance(0, SlideCompositor.TextStyleCategory.Body, shapeStyle, layout, master)!
            .DefaultTabSizeEmu.Should().Be(685800);
        shapeStyle.DefaultTabSizeEmu = 457200;
        SlideCompositor.ResolveTextStyleInheritance(0, SlideCompositor.TextStyleCategory.Body, shapeStyle, layout, master)!
            .DefaultTabSizeEmu.Should().Be(457200);
        SlideCompositor.ResolveTextStyleInheritance(0, SlideCompositor.TextStyleCategory.Body, null, null, master)!
            .DefaultTabSizeEmu.Should().Be(228600);
    }

    [Fact]
    public void EffectAndWordArtSegmentsUseTheSameTabGeometry()
    {
        var paragraph = new ResolvedParagraph
        {
            DefaultTabSizeDip = 48,
            Runs = new[] { new ResolvedRun { Text = "A\tB\tC" } },
            TabStops = new[] { new ResolvedTabStop { PositionDip = 60 } }
        };
        var segments = TextLayoutPlanner.PlanEffectRunPlacements(
            paragraph, 100, (_, value, _) => value.Length * 10);
        segments.Should().Equal(
            new TextEffectRunPlacement(0, "A", 100, false),
            new TextEffectRunPlacement(0, "B", 160, false),
            new TextEffectRunPlacement(0, "C", 196, false));
    }

    [Fact]
    public void PresentationDefaultsAndTableStopsResolveAfterPptxReload()
    {
        var presentation = new Presentation { DefaultTabSizeEmu = 457200 };
        presentation.DefaultTabSizeByLevelEmu[1] = 228600;
        var slide = new Slide();
        presentation.Slides.Add(slide);
        var body = new TextBody();
        var paragraph = new Paragraph { Level = 1 };
        paragraph.Runs.Add(new Run { Text = "A\tB" });
        paragraph.TabStops.Add(new TabStop { PositionEmu = 685800, Alignment = TabStopAlignment.Right });
        body.Paragraphs.Add(paragraph);
        var table = new TableShape();
        table.ColumnWidthsEmu.Add(2000000);
        var row = new TableRow { HeightEmu = 1000000 };
        row.Cells.Add(new TableCell { TextBody = body });
        table.Rows.Add(row);
        slide.Shapes.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.Table, Table = table,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000
        });

        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        var loaded = PptxPackageReader.Read(output);
        loaded.ResolveDefaultTabSizeEmu(0).Should().Be(457200);
        loaded.ResolveDefaultTabSizeEmu(1).Should().Be(228600);
        var cell = SlideCompositor.Compose(loaded, loaded.Slides[0])
            .OfType<DrawOp.Table>().Single().Cells.Single().Text!.Paragraphs.Single();
        cell.DefaultTabSizeDip.Should().Be(24);
        cell.TabStops.Should().ContainSingle();
        cell.TabStops[0].PositionDip.Should().Be(72);
        cell.TabStops[0].Alignment.Should().Be(TabStopAlignment.Right);

        using var saved = new MemoryStream();
        PptxPackageWriter.Write(loaded, saved);
        saved.Position = 0;
        var reopened = PptxPackageReader.Read(saved);
        reopened.ResolveDefaultTabSizeEmu(0).Should().Be(457200);
        reopened.ResolveDefaultTabSizeEmu(1).Should().Be(228600);
    }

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
