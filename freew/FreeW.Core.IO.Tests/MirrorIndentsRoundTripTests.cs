using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class MirrorIndentsRoundTripTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void CompatibilitySettingSurvivesFreshAndImportedSaves(bool? value)
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = value;
        using var first = new MemoryStream();
        DocxWriter.Write(doc, first);
        first.Position = 0;
        var imported = DocxReader.Read(first);
        Assert.Equal(value, imported.DoNotFlipMirrorIndents);

        imported.DoNotFlipMirrorIndents = value is null ? true : null;
        using var second = new MemoryStream();
        DocxWriter.Write(imported, second);
        second.Position = 0;
        Assert.Equal(imported.DoNotFlipMirrorIndents, DocxReader.Read(second).DoNotFlipMirrorIndents);
    }

    [Fact]
    public void ParagraphAndStylePreserveAbsentOnAndOff()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Styles["Mirrored"] = new DocumentStyle
        {
            Id = "Mirrored", Name = "Mirrored",
            Paragraph = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 40 }
        };
        foreach (var value in new bool?[] { null, true, false })
        {
            doc.Blocks.Add(new Paragraph(value?.ToString() ?? "inherit")
            {
                StyleId = "Mirrored",
                Formatting = new ParagraphFormatting { MirrorIndents = value }
            });
        }
        using var stream = new MemoryStream();
        DocxWriter.Write(doc, stream);
        stream.Position = 0;
        var result = DocxReader.Read(stream);
        var paragraphs = result.Blocks.OfType<Paragraph>().ToArray();
        Assert.Equal(new bool?[] { null, true, false }, paragraphs.Select(p => p.Formatting.MirrorIndents));
        Assert.True(result.Styles["Mirrored"].Paragraph.MirrorIndents);
    }
}
