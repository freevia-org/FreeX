using System.IO.Compression;

namespace FreeW.Core.IO.Tests;

public sealed class DocxChartRunMetadataTests
{
    public static IEnumerable<object[]> Metadata() =>
        from story in new[] { "body", "footnote", "endnote" }
        from property in new[] { "formatting", "style", "insertion", "formatRevision", "control" }
        select new object[] { story, property };

    [Theory]
    [MemberData(nameof(Metadata))]
    public void IndependentChartRunKeepsItsOwnRawMetadataOnRead(string story, string property)
    {
        var bytes = DocxNoteChartTestPackage.Author(story, metadata: true);
        var partName = story == "body" ? "word/document.xml" : DocxNoteChartTestPackage.NotePart(story == "endnote");
        using (var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            var part = DocxNoteChartTestPackage.Part(archive, partName);
            var run = part.Descendants(DocxNoteChartTestPackage.W + "r").Single(item => item.Element(DocxNoteChartTestPackage.W + "drawing") is not null);
            var properties = run.Element(DocxNoteChartTestPackage.W + "rPr");
            properties.Should().NotBeNull();
            properties!.Element(DocxNoteChartTestPackage.W + "rStyle")!.Attribute(DocxNoteChartTestPackage.W + "val")!.Value.Should().Be("ChartCharacter");
            properties.Element(DocxNoteChartTestPackage.W + "sz")!.Attribute(DocxNoteChartTestPackage.W + "val")!.Value.Should().Be("26");
            properties.Element(DocxNoteChartTestPackage.W + "rPrChange").Should().NotBeNull();
            run.Ancestors(DocxNoteChartTestPackage.W + "ins").Should().ContainSingle();
            run.Ancestors(DocxNoteChartTestPackage.W + "sdt").Should().ContainSingle();
        }
        var document = DocxNoteChartTestPackage.Read(bytes); // Relationship/parser setup must succeed first.
        IEnumerable<Paragraph> paragraphs = story switch
        {
            "body" => document.Paragraphs,
            "footnote" => document.Footnotes[47].Content,
            _ => document.Endnotes[47].Content,
        };
        var chartRun = paragraphs.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(run => run.Chart != null && run.Chart.Title == "OBJECT_LABEL").Which;
        chartRun.Chart!.WidthPt.Should().Be(90); chartRun.Chart.HeightPt.Should().Be(45);
        switch (property)
        {
            case "formatting":
                chartRun.Formatting.Bold.Should().BeTrue(); chartRun.Formatting.FontSizePt.Should().Be(13);
                chartRun.Formatting.ColorHex.Should().Be("#462A7E"); break;
            case "style": chartRun.StyleId.Should().Be("ChartCharacter"); break;
            case "insertion":
                chartRun.Revision.Should().Be(RevisionKind.Inserted); chartRun.RevisionAuthor.Should().Be("Reviewer");
                chartRun.RevisionDateXml.Should().Be(DocxNoteChartTestPackage.Stamp); break;
            case "formatRevision":
                chartRun.FormatRevision.Should().NotBeNull();
                chartRun.FormatRevision!.PreviousFormatting.Bold.Should().BeFalse();
                chartRun.FormatRevision.PreviousFormatting.FontSizePt.Should().Be(11);
                chartRun.FormatRevision.Author.Should().Be("Reviewer"); chartRun.FormatRevision.DateXml.Should().Be(DocxNoteChartTestPackage.Stamp); break;
            case "control":
                chartRun.Control.Should().NotBeNull(); chartRun.Control!.Kind.Should().Be(ContentControlKind.RichText);
                chartRun.Control.Tag.Should().Be("ChartControl"); break;
            default: throw new ArgumentOutOfRangeException(nameof(property));
        }
    }
}
