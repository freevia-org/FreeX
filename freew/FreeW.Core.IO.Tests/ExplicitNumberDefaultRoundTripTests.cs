using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class ExplicitNumberDefaultRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultPresenceSurvivesDocumentDefaultsStyleChainRunAndMarkWithoutMaterializingOmission(bool spacing)
    {
        var reset = spacing ? RunFormatting.Default with { NumberSpacing = NumberSpacing.DefaultExplicit }
            : RunFormatting.Default with { NumberForm = NumberForm.DefaultExplicit };
        var nondefault = spacing ? RunFormatting.Default with { NumberSpacing = NumberSpacing.Proportional }
            : RunFormatting.Default with { NumberForm = NumberForm.OldStyle };
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.DefaultRun = reset;
        document.Styles["Ancestor"] = new DocumentStyle { Id = "Ancestor", Name = "Ancestor", Run = nondefault };
        document.Styles["Reset"] = new DocumentStyle
        { Id = "Reset", Name = "Reset", BasedOnStyleId = "Ancestor", Run = reset };
        document.Styles["Leaf"] = new DocumentStyle { Id = "Leaf", Name = "Leaf", BasedOnStyleId = "Reset" };
        var paragraph = new Paragraph { StyleId = "Leaf", MarkFormatting = reset };
        paragraph.Runs.Add(new Run("omitted", RunFormatting.Default));
        paragraph.Runs.Add(new Run("authored", reset)); document.Blocks.Add(paragraph);
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
            var element = w14 + (spacing ? "numSpacing" : "numForm");
            using var bodyPart = zip.GetEntry("word/document.xml")!.Open();
            var body = XDocument.Load(bodyPart); var runs = body.Descendants(w + "r").ToArray();
            runs.Should().HaveCount(2);
            (runs[0].Element(w + "rPr")?.Element(element)).Should().BeNull();
            runs[1].Element(w + "rPr")!.Element(element)!.Attribute(w14 + "val")!.Value.Should().Be("default");
            using var stylePart = zip.GetEntry("word/styles.xml")!.Open();
            var styles = XDocument.Load(stylePart);
            styles.Descendants(w + "docDefaults").Single().Descendants(element).Single()
                .Attribute(w14 + "val")!.Value.Should().Be("default");
            styles.Descendants(w + "style").Single(style => style.Attribute(w + "styleId")?.Value == "Reset")
                .Element(w + "rPr")!.Element(element)!.Attribute(w14 + "val")!.Value.Should().Be("default");
        }
        stream.Position = 0; var reopened = DocxReader.Read(stream);
        var restored = reopened.Blocks.OfType<Paragraph>().Single();
        IsReset(reopened.DefaultRun, spacing).Should().BeTrue();
        IsReset(reopened.Styles["Reset"].Run, spacing).Should().BeTrue();
        reopened.Styles["Leaf"].BasedOnStyleId.Should().Be("Reset");
        IsReset(restored.Runs[0].Formatting, spacing).Should().BeFalse();
        IsReset(restored.Runs[1].Formatting, spacing).Should().BeTrue();
        IsReset(restored.MarkFormatting!, spacing).Should().BeTrue();
        restored.Runs.Select(run => run.Text).Should().Equal("omitted", "authored");
    }

    private static bool IsReset(RunFormatting formatting, bool spacing) => spacing
        ? formatting.NumberSpacing == NumberSpacing.DefaultExplicit : formatting.NumberForm == NumberForm.DefaultExplicit;
}
