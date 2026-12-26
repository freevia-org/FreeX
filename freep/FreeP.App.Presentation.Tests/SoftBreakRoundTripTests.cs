using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class SoftBreakRoundTripTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Fact]
    public void NativeBreakCharacterPropertiesSurviveSaveAndReopen()
    {
        var deck = new Presentation();
        var slide = new Slide();
        var body = new TextBody();
        body.Paragraphs.Add(new Paragraph
        {
            Runs = { new Run { Text = "before" }, new Run { Text = "\n" },
                new Run { Text = "between" }, new Run { Text = "\n" }, new Run { Text = "after" } }
        });
        slide.Shapes.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000, TextBody = body
        });
        deck.Slides.Add(slide);

        using var original = new MemoryStream();
        PptxPackageWriter.Write(deck, original);
        using var fixture = WithAuthoredBreakProperties(original.ToArray());
        var imported = PptxPackageReader.Read(fixture);
        var importedBreak = imported.Slides[0].Shapes[0].TextBody!.Paragraphs[0].Runs[1];
        Assert.Equal("\n", importedBreak.Text);
        Assert.Equal(24, importedBreak.FontSizePt);
        Assert.True(importedBreak.BoldSet);
        Assert.False(importedBreak.Bold);
        Assert.True(importedBreak.Italic);
        Assert.Equal("Aptos", importedBreak.FontFamily);

        using var saved = new MemoryStream();
        PptxPackageWriter.Write(imported, saved);
        using (var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read))
        using (var xml = zip.GetEntry("ppt/slides/slide1.xml")!.Open())
        {
            var breaks = XDocument.Load(xml).Descendants(A + "br").ToArray();
            Assert.Equal(2, breaks.Length);
            Assert.Equal("2400", (string?)breaks[0].Element(A + "rPr")?.Attribute("sz"));
            Assert.Equal("0", (string?)breaks[0].Element(A + "rPr")?.Attribute("b"));
            Assert.Null(breaks[1].Element(A + "rPr"));
        }

        var reopened = PptxPackageReader.Read(new MemoryStream(saved.ToArray()));
        var runs = reopened.Slides[0].Shapes[0].TextBody!.Paragraphs[0].Runs;
        Assert.Equal(new[] { "before", "\n", "between", "\n", "after" }, runs.Select(r => r.Text));
        Assert.Equal(24, runs[1].FontSizePt);
        Assert.True(runs[1].BoldSet);
        Assert.False(runs[1].Bold);
        Assert.True(runs[1].Italic);
    }

    private static MemoryStream WithAuthoredBreakProperties(byte[] package)
    {
        var result = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read))
        using (var destination = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var input = entry.Open();
                using var output = destination.CreateEntry(entry.FullName).Open();
                if (entry.FullName != "ppt/slides/slide1.xml")
                {
                    input.CopyTo(output);
                    continue;
                }

                var xml = XDocument.Load(input);
                var firstBreak = xml.Descendants(A + "br").First();
                firstBreak.Add(new XElement(A + "rPr", new XAttribute("sz", "2400"),
                    new XAttribute("b", "0"), new XAttribute("i", "1"), new XAttribute("lang", "en-US"),
                    new XElement(A + "latin", new XAttribute("typeface", "Aptos"))));
                xml.Save(output);
            }
        }
        result.Position = 0;
        return result;
    }
}
