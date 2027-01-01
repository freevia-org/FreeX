using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class ParagraphDecorationOverrideRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decoration_overrides_and_previous_formatting_survive_reject_after_round_trip(bool previouslyOff)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var decorated = ParagraphFormatting.Default with
        {
            Border = new ParagraphBorder("#123456", 1.5),
            ShadingColorHex = "#ABCDEF",
            ShadingPattern = ShadingPattern.Pct50
        };
        var off = ParagraphFormatting.Default with { BorderIsSet = true, ShadingIsSet = true };
        var previous = previouslyOff ? off : decorated;
        var paragraph = new Paragraph("Text")
        {
            Formatting = previouslyOff ? decorated : off,
            ParagraphFormatRevision = new ParagraphFormatRevision(previous, "Reviewer", null)
        };
        document.Blocks.Add(paragraph);
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        using (var xml = zip.GetEntry("word/document.xml")!.Open())
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var previousProperties = XDocument.Load(xml).Descendants(w + "pPrChange").Single().Element(w + "pPr")!;
            Assert.NotNull(previousProperties.Element(w + "pBdr"));
            Assert.NotNull(previousProperties.Element(w + "shd"));
            var names = previousProperties.Elements().Select(e => e.Name.LocalName).ToList();
            Assert.True(names.IndexOf("pBdr") < names.IndexOf("shd"));
        }
        stream.Position = 0;
        var reopened = DocxReader.Read(stream);
        var actual = (Paragraph)reopened.Blocks[0];
        Assert.NotNull(actual.ParagraphFormatRevision);
        Assert.Equal(previouslyOff, actual.ParagraphFormatRevision!.PreviousParagraphFormatting.BorderIsSet);
        Assert.Equal(previouslyOff, actual.ParagraphFormatRevision.PreviousParagraphFormatting.ShadingIsSet);
        TrackChanges.RejectAll(reopened);
        Assert.Null(actual.ParagraphFormatRevision);
        Assert.Equal(previouslyOff, actual.Formatting.BorderIsSet);
        Assert.Equal(previouslyOff, actual.Formatting.ShadingIsSet);
        if (!previouslyOff)
        {
            Assert.Equal(decorated.Border, actual.Formatting.Border);
            Assert.Equal(decorated.ShadingColorHex, actual.Formatting.ShadingColorHex);
            Assert.Equal(decorated.ShadingPattern, actual.Formatting.ShadingPattern);
        }
    }
}
