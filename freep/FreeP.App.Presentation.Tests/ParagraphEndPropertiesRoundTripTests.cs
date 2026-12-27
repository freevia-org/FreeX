using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class ParagraphEndPropertiesRoundTripTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    [Fact]
    public void NativeParagraphEndsSurviveCloneSaveAndReopen()
    {
        var deck = new Presentation();
        var slide = new Slide();
        var body = new TextBody();
        body.Paragraphs.Add(new Paragraph());
        body.Paragraphs.Add(new Paragraph { Runs = { new Run
        {
            Text = "linked", Hyperlink = new Hyperlink { Url = "https://example.test/end" }
        } } });
        slide.Shapes.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 2000000, ExtentCyEmu = 1000000, TextBody = body
        });
        deck.Slides.Add(slide);

        using var original = new MemoryStream();
        PptxPackageWriter.Write(deck, original);
        using var fixture = WithNativeParagraphEnds(original.ToArray());
        var imported = PptxPackageReader.Read(fixture);
        var paragraphs = imported.Slides[0].Shapes[0].TextBody!.Paragraphs;
        Assert.Equal(32, paragraphs[0].EndParagraphProperties!.FontSizePt);
        Assert.True(paragraphs[0].EndParagraphProperties!.BoldSet);
        Assert.False(paragraphs[0].EndParagraphProperties!.Bold);
        Assert.Equal("https://example.test/end", paragraphs[1].EndParagraphProperties!.Hyperlink!.Url);

        var clone = TextBodyModelCloner.CloneTextBody(imported.Slides[0].Shapes[0].TextBody)!;
        Assert.NotSame(paragraphs[0].EndParagraphProperties, clone.Paragraphs[0].EndParagraphProperties);
        imported.Slides[0].Shapes[0].TextBody = clone;
        using var saved = new MemoryStream();
        PptxPackageWriter.Write(imported, saved);
        using (var zip = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read))
        using (var xml = zip.GetEntry("ppt/slides/slide1.xml")!.Open())
        {
            var ends = XDocument.Load(xml).Descendants(A + "endParaRPr").ToArray();
            Assert.Equal(2, ends.Length);
            Assert.Equal("3200", (string?)ends[0].Attribute("sz"));
            Assert.Equal("0", (string?)ends[0].Attribute("b"));
            Assert.NotNull(ends[1].Element(A + "hlinkClick")?.Attribute(R + "id"));
        }
        var reopened = PptxPackageReader.Read(new MemoryStream(saved.ToArray()));
        var endsAgain = reopened.Slides[0].Shapes[0].TextBody!.Paragraphs;
        Assert.Equal("Aptos", endsAgain[0].EndParagraphProperties!.FontFamily);
        Assert.Equal("https://example.test/end", endsAgain[1].EndParagraphProperties!.Hyperlink!.Url);
    }

    [Fact]
    public void TableCellParagraphEndRetainsHyperlink()
    {
        var deck = new Presentation();
        var slide = new Slide();
        var body = new TextBody();
        body.Paragraphs.Add(new Paragraph { EndParagraphProperties = new Run
        {
            FontSizePt = 18, Hyperlink = new Hyperlink { Url = "https://example.test/cell" }
        } });
        var table = new TableShape();
        table.ColumnWidthsEmu.Add(1000000);
        var row = new TableRow { HeightEmu = 500000 };
        row.Cells.Add(new TableCell { TextBody = body });
        table.Rows.Add(row);
        slide.Shapes.Add(new SlideShape { Id = 2, Kind = SlideShapeKind.Table, Table = table,
            ExtentCxEmu = 1000000, ExtentCyEmu = 500000 });
        deck.Slides.Add(slide);
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(deck, stream);
        var reopened = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        var end = reopened.Slides[0].Shapes[0].Table!.Rows[0].Cells[0].TextBody!.Paragraphs[0].EndParagraphProperties!;
        Assert.Equal(18, end.FontSizePt);
        Assert.Equal("https://example.test/cell", end.Hyperlink!.Url);
    }

    private static MemoryStream WithNativeParagraphEnds(byte[] package)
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
                var paragraphs = xml.Descendants(A + "p").ToArray();
                paragraphs[0].Add(new XElement(A + "endParaRPr", new XAttribute("sz", "3200"),
                    new XAttribute("b", "0"), new XElement(A + "latin", new XAttribute("typeface", "Aptos"))));
                var hyperlink = paragraphs[1].Descendants(A + "hlinkClick").Single();
                paragraphs[1].Add(new XElement(A + "endParaRPr", new XAttribute("i", "1"), new XElement(hyperlink)));
                xml.Save(output);
            }
        }
        result.Position = 0;
        return result;
    }
}
