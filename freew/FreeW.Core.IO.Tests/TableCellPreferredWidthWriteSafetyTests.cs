using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class TableCellPreferredWidthWriteSafetyTests
{
    private static readonly string[] Stories =
    ["body", "nested-body", "header", "footer", "first-header", "first-footer", "even-header", "even-footer", "section-header", "footnote", "endnote", "nested-note"];

    public static IEnumerable<object[]> InvalidCases()
    {
        foreach (var story in Stories)
            foreach (var invalid in new[] { "negative-percent", "nan-percent", "infinite-percent", "unknown-kind" })
                yield return [story, invalid];
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void InvalidTypedWidthLeavesAnExistingDestinationFileUnchanged(string story, string invalid)
    {
        var document = Create(story, Invalid(invalid));
        var directory = Directory.CreateTempSubdirectory("freew-cell-width-save-").FullName;
        try
        {
            var path = Path.Combine(directory, "existing.docx");
            byte[] original = Encoding.UTF8.GetBytes("ORIGINAL_DESTINATION_BYTES"); File.WriteAllBytes(path, original);
            Action write = () => DocxWriter.Write(document, path);
            write.Should().Throw<InvalidDataException>();
            File.ReadAllBytes(path).Should().Equal(original, "the typed-width refusal must precede File.Create");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void InvalidTypedWidthLeavesPreloadedStreamBytesLengthAndPositionUnchanged(string story, string invalid)
    {
        var document = Create(story, Invalid(invalid));
        var original = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
        using var stream = new MemoryStream(); stream.Write(original); stream.Position = 11;
        var position = stream.Position; var length = stream.Length;
        Action write = () => DocxWriter.Write(document, stream);
        write.Should().Throw<InvalidDataException>();
        stream.CanRead.Should().BeTrue(); stream.CanWrite.Should().BeTrue();
        stream.ToArray().Should().Equal(original, "a validation refusal must not publish even a partial ZIP");
        stream.Length.Should().Be(length); stream.Position.Should().Be(position);
    }

    [Theory]
    [InlineData(TableCellWidthKind.Points, 72, "dxa")]
    [InlineData(TableCellWidthKind.Percent, 33.3, "pct")]
    [InlineData(TableCellWidthKind.Auto, 0, "auto")]
    [InlineData(TableCellWidthKind.Nil, 0, "nil")]
    public void ValidTypedUnitsStillWriteForEveryModeledCellStory(TableCellWidthKind kind, double value, string xmlType)
    {
        foreach (var story in Stories)
        {
            var document = Create(story, new(kind, value));
            using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var widths = zip.Entries.Where(entry => entry.FullName.StartsWith("word/", StringComparison.Ordinal)
                && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).SelectMany(entry =>
            {
                using var input = entry.Open(); return XDocument.Load(input).Descendants(w + "tcW").ToArray();
            }).ToArray();
            widths.Should().Contain(width => (string?)width.Attribute(w + "type") == xmlType);
        }
    }

    private static TableCellPreferredWidth Invalid(string invalid) => invalid switch
    {
        "negative-percent" => new(TableCellWidthKind.Percent, -1),
        "nan-percent" => new(TableCellWidthKind.Percent, double.NaN),
        "infinite-percent" => new(TableCellWidthKind.Percent, double.PositiveInfinity),
        "unknown-kind" => new((TableCellWidthKind)123, 10),
        _ => throw new ArgumentOutOfRangeException(nameof(invalid)),
    };

    private static TextDocument Create(string story, TableCellPreferredWidth width)
    {
        var document = new TextDocument();
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].PreferredWidth = width;
        if (story is "nested-body" or "nested-note")
        {
            var outer = Table.Create(1, 1); outer.Rows[0].Cells[0].NestedTables.Add(table);
            outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0); table = outer;
        }
        if (story is "body" or "nested-body") document.Blocks.Add(table);
        else if (story is "footnote" or "nested-note")
        {
            var body = new Paragraph(); body.Runs.Add(Run.FootnoteReference(47)); document.Blocks.Add(body);
            document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        }
        else if (story == "endnote")
        {
            var body = new Paragraph(); body.Runs.Add(Run.EndnoteReference(47)); document.Blocks.Add(body);
            document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [table]);
        }
        else
        {
            var slots = document.FinalSectionHeadersFooters;
            if (story == "section-header")
            {
                var section = new Section(new PageSettings()); document.Blocks.Add(new Paragraph { SectionBreak = section });
                slots = section.HeadersFooters;
            }
            var header = HeaderFooter.FromOrderedBlocks([table]);
            switch (story)
            {
                case "header" or "section-header": slots.Header = header; break;
                case "footer": slots.Footer = header; break;
                case "first-header": slots.FirstHeader = header; break;
                case "first-footer": slots.FirstFooter = header; break;
                case "even-header": slots.EvenHeader = header; break;
                case "even-footer": slots.EvenFooter = header; break;
                default: throw new ArgumentOutOfRangeException(nameof(story));
            }
        }
        return document;
    }
}
