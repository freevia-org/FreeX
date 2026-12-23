using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class AnimationTriggerCompatibilityTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    [Theory]
    [InlineData("withEffect", "indefinite", AnimationTrigger.OnClick, 0)]
    // The old writer used this same representation for After Previous with delay.
    // It cannot be distinguished from a genuine With Previous with delay.
    [InlineData("withEffect", "250", AnimationTrigger.WithPrevious, 250)]
    public void LegacyFreePEncoding_UsesUnambiguousInformationOnly(
        string nodeType, string delay, AnimationTrigger expected, int expectedDelay)
    {
        var animation = ReadFixture(nodeType, delay);
        animation.Trigger.Should().Be(expected);
        animation.DelayMs.Should().Be(expectedDelay);
    }

    [Theory]
    [InlineData("clickEffect", "250", AnimationTrigger.OnClick, 250)]
    [InlineData("withEffect", "250", AnimationTrigger.WithPrevious, 250)]
    [InlineData("afterEffect", "0", AnimationTrigger.AfterPrevious, 0)]
    [InlineData("afterEffect", "250", AnimationTrigger.AfterPrevious, 250)]
    public void IndependentlyAuthoredOoxml_UsesNodeTypeNotDelay(
        string nodeType, string delay, AnimationTrigger expected, int expectedDelay)
    {
        var animation = ReadFixture(nodeType, delay);
        animation.Trigger.Should().Be(expected);
        animation.DelayMs.Should().Be(expectedDelay);
    }

    private static ShapeAnimation ReadFixture(string nodeType, string delay)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides[0].Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            AutoShapeKind = DrawingShapeKind.Rectangle, ExtentCxEmu = 1000000, ExtentCyEmu = 1000000 });
        deck.Slides[0].Animations.Add(new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade });
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(deck, stream);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("ppt/slides/slide1.xml")!;
            XDocument slide;
            using (var input = entry.Open()) slide = XDocument.Load(input);
            var effect = slide.Descendants(P + "cTn").Single(e => e.Attribute("presetID") is not null);
            // Hand-authored timing fragment, independent of the writer's trigger encoding.
            effect.ReplaceWith(XElement.Parse($"""
                <p:cTn xmlns:p="{P}" id="42" presetClass="entr" presetID="10" presetSubtype="0"
                       fill="hold" nodeType="{nodeType}">
                  <p:stCondLst><p:cond delay="{delay}" /></p:stCondLst>
                  <p:childTnLst><p:animEffect transition="in" filter="fade">
                    <p:cBhvr><p:cTn id="43" dur="500" />
                      <p:tgtEl><p:spTgt spid="7" /></p:tgtEl>
                    </p:cBhvr>
                  </p:animEffect></p:childTnLst>
                </p:cTn>
                """));
            entry.Delete();
            using var output = zip.CreateEntry("ppt/slides/slide1.xml").Open();
            slide.Save(output);
        }
        return PptxPackageReader.Read(new MemoryStream(stream.ToArray())).Slides[0].Animations.Single();
    }
}
