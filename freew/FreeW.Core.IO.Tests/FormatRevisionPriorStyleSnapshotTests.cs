using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class FormatRevisionPriorStyleSnapshotTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SnapshotAndOrdinarySaveKeepCurrentAndPriorStylesDistinct(bool priorAbsent)
    {
        var source = Create(priorAbsent); var original = source.Paragraphs.Single().Runs.Single();
        using var snapshot = Snapshot(source);
        using (var zip = Open(snapshot))
        { zip.GetEntry("freew/snapshot.xml").Should().NotBeNull(); AssertWire(zip, priorAbsent); }
        snapshot.Position = 0; var restored = DocxSnapshotCodec.FileAdapter.Load(snapshot);
        var clone = DocxSnapshotCodec.Clone(restored);
        foreach (var document in new[] { restored, clone })
        {
            document.Header!.HasOrderedBlocks.Should().BeTrue();
            var run = document.Paragraphs.Single().Runs.Single(); run.StyleId.Should().Be("CurrentStyle");
            run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be(priorAbsent ? null : "PriorStyle");
            run.FormatRevision.Author.Should().Be("Reviewer"); run.FormatRevision.DateXml.Should().Be("2026-01-02T03:04:05Z");
            run.FormatRevision.PreviousFormatting.Italic.Should().BeTrue(); run.FormatRevision.PreviousFormatting.FontSizePt.Should().Be(11);
            using var saved = new MemoryStream(); DocxWriter.Write(document, saved);
            saved.Position = 0;
            using (var zip = Open(saved)) { zip.GetEntry("freew/snapshot.xml").Should().BeNull(); AssertWire(zip, priorAbsent); }
            saved.Position = 0; var fresh = DocxReader.Read(saved).Paragraphs.Single().Runs.Single();
            fresh.StyleId.Should().Be("CurrentStyle"); fresh.FormatRevision!.PreviousStyleId.Should().Be(priorAbsent ? null : "PriorStyle");
        }
        original.StyleId.Should().Be("CurrentStyle"); original.FormatRevision!.PreviousStyleId.Should().Be(priorAbsent ? null : "PriorStyle");
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("remove")]
    [InlineData("add")]
    public void SnapshotDigestRefusesAChangeOnlyToThePreviousRunStyle(string mutation)
    {
        var priorAbsent = mutation == "add"; var document = Create(priorAbsent);
        using var snapshot = Snapshot(document);
        using (var zip = Open(snapshot)) { AssertWire(zip, priorAbsent); zip.GetEntry("freew/snapshot.xml").Should().NotBeNull(); }
        snapshot.Position = 0; DocxSnapshotCodec.FileAdapter.Load(snapshot).Paragraphs.Single().PlainText.Should().Be("BODY");
        Dictionary<string, byte[]> originalParts;
        using (var zip = Open(snapshot)) originalParts = zip.Entries.ToDictionary(entry => entry.FullName, ReadBytes);
        var edited = EditOnlyPriorStyle(originalParts["word/document.xml"], mutation);
        snapshot.Position = 0;
        using (var zip = new ZipArchive(snapshot, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("word/document.xml")!.Delete();
            using var target = zip.CreateEntry("word/document.xml").Open(); target.Write(edited);
        }
        using (var zip = Open(snapshot))
        {
            zip.Entries.Select(entry => entry.FullName).Should().BeEquivalentTo(originalParts.Keys);
            foreach (var entry in zip.Entries.Where(entry => entry.FullName != "word/document.xml"))
                ReadBytes(entry).Should().Equal(originalParts[entry.FullName], "all other OPC payload bytes, including the original digest marker, stay unchanged");
            var actual = ReadXml(zip, "word/document.xml").Descendants(W + "rPrChange").Single().Element(W + "rPr")!;
            ((string?)actual.Element(W + "rStyle")?.Attribute(W + "val")).Should()
                .Be(mutation == "remove" ? null : mutation == "replace" ? "OtherStyle" : "PriorStyle");
        }
        var tampered = snapshot.ToArray(); snapshot.Position = 0;
        Action load = () => DocxSnapshotCodec.FileAdapter.Load(snapshot);
        load.Should().Throw<InvalidDataException>(); snapshot.ToArray().Should().Equal(tampered);
        document.Paragraphs.Single().Runs.Single().FormatRevision!.PreviousStyleId.Should().Be(priorAbsent ? null : "PriorStyle");
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("duplicate-style")]
    [InlineData("missing-style-value")]
    [InlineData("empty-style-value")]
    public void MalformedPreviousPropertiesCannotManufactureAnAbsentPriorStyle(string mode)
    {
        // Deliberately declined cardinality/required-value shapes, not a broad OOXML admission claim.
        using var input = PreviousPropertiesInput(mode); var original = input.ToArray();
        using (var zip = Open(input))
        {
            zip.GetEntry("freew/snapshot.xml").Should().BeNull();
            ReadXml(zip, "word/document.xml").Descendants(W + "rPrChange").Single().Elements(W + "rPr")
                .Should().HaveCount(mode == "missing" ? 0 : mode == "duplicate" ? 2 : 1);
            if (mode.Contains("style", StringComparison.Ordinal))
            {
                var previous = ReadXml(zip, "word/document.xml").Descendants(W + "rPrChange").Single().Element(W + "rPr")!;
                previous.Elements(W + "rStyle").Should().HaveCount(mode == "duplicate-style" ? 2 : 1);
            }
        }
        input.Position = 0; Action read = () => DocxReader.Read(input);
        read.Should().Throw<InvalidDataException>(); input.ToArray().Should().Equal(original);
    }

    [Fact]
    public void ValidEmptyPreviousPropertiesRetainTheRevisionAndMeanNoPriorCharacterStyle()
    {
        using var input = PreviousPropertiesInput("empty");
        using (var zip = Open(input))
        {
            var change = ReadXml(zip, "word/document.xml").Descendants(W + "rPrChange").Single();
            change.Elements(W + "rPr").Should().ContainSingle(); change.Element(W + "rPr")!.IsEmpty.Should().BeTrue();
        }
        input.Position = 0; var document = DocxReader.Read(input); var run = document.Paragraphs.Single().Runs.Single();
        run.StyleId.Should().Be("CurrentStyle"); run.FormatRevision.Should().NotBeNull();
        run.FormatRevision!.PreviousStyleId.Should().BeNull(); run.FormatRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
        var previous = run.FormatRevision.PreviousFormatting;
        TrackChanges.RejectAll(document); run.StyleId.Should().BeNull(); run.Formatting.Should().BeSameAs(previous);
        run.FormatRevision.Should().BeNull();
    }

    private static MemoryStream PreviousPropertiesInput(string mode)
    {
        var source = Create(priorAbsent: true); source.Header = null;
        var input = new MemoryStream(); DocxWriter.Write(source, input); input.Position = 0;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, leaveOpen: true))
        {
            var xml = ReadXml(zip, "word/document.xml"); var change = xml.Descendants(W + "rPrChange").Single();
            change.RemoveNodes();
            if (mode != "missing") change.Add(new XElement(W + "rPr"));
            if (mode == "duplicate") change.Add(new XElement(W + "rPr"));
            if (mode.Contains("style", StringComparison.Ordinal))
            {
                var previous = change.Element(W + "rPr")!;
                previous.Add(new XElement(W + "rStyle", mode == "missing-style-value" ? null
                    : new XAttribute(W + "val", mode == "empty-style-value" ? "" : "PriorStyle")));
                if (mode == "duplicate-style") previous.Add(new XElement(W + "rStyle", new XAttribute(W + "val", "PriorStyle")));
            }
            zip.GetEntry("word/document.xml")!.Delete(); using var target = zip.CreateEntry("word/document.xml").Open(); xml.Save(target);
        }
        input.Position = 0; return input;
    }

    private static byte[] EditOnlyPriorStyle(byte[] original, string mutation)
    {
        var utf8 = new UTF8Encoding(false, true); var text = utf8.GetString(original);
        utf8.GetBytes(text).Should().Equal(original);
        using var source = new MemoryStream(original, writable: false); var xml = XDocument.Load(source);
        var prefix = xml.Root!.GetPrefixOfNamespace(W); prefix.Should().NotBeNullOrEmpty();
        var q = prefix + ":"; var changeStart = text.IndexOf("<" + q + "rPrChange", StringComparison.Ordinal);
        changeStart.Should().BeGreaterThanOrEqualTo(0);
        text.IndexOf("<" + q + "rPrChange", changeStart + 1, StringComparison.Ordinal).Should().Be(-1);
        var priorStart = text.IndexOf("<" + q + "rPr>", changeStart, StringComparison.Ordinal);
        priorStart.Should().BeGreaterThan(changeStart);
        var priorContent = priorStart + ("<" + q + "rPr>").Length;
        var priorEnd = text.IndexOf("</" + q + "rPr>", priorContent, StringComparison.Ordinal);
        priorEnd.Should().BeGreaterThan(priorContent);
        var previous = xml.Descendants(W + "rPrChange").Single().Element(W + "rPr")!;
        int start, end; string replacement;
        if (mutation == "add")
        {
            previous.Element(W + "rStyle").Should().BeNull();
            var templateStart = text.IndexOf("<" + q + "rStyle", StringComparison.Ordinal);
            templateStart.Should().BeLessThan(changeStart);
            var templateEnd = text.IndexOf("/>", templateStart, StringComparison.Ordinal) + 2;
            var template = text[templateStart..templateEnd];
            template.Split("CurrentStyle", StringSplitOptions.None).Should().HaveCount(2);
            replacement = template.Replace("CurrentStyle", "PriorStyle", StringComparison.Ordinal); start = end = priorContent;
        }
        else
        {
            ((string?)previous.Element(W + "rStyle")?.Attribute(W + "val")).Should().Be("PriorStyle");
            start = text.IndexOf("<" + q + "rStyle", priorContent, StringComparison.Ordinal);
            start.Should().BeInRange(priorContent, priorEnd - 1);
            end = text.IndexOf("/>", start, StringComparison.Ordinal) + 2; end.Should().BeLessThanOrEqualTo(priorEnd);
            var token = text[start..end]; token.Split("PriorStyle", StringSplitOptions.None).Should().HaveCount(2);
            replacement = mutation == "remove" ? "" : token.Replace("PriorStyle", "OtherStyle", StringComparison.Ordinal);
        }
        var startByte = utf8.GetByteCount(text.AsSpan(0, start)); var endByte = utf8.GetByteCount(text.AsSpan(0, end));
        var inserted = utf8.GetBytes(replacement); var edited = original[..startByte].Concat(inserted).Concat(original[endByte..]).ToArray();
        edited[..startByte].Should().Equal(original[..startByte]);
        edited[(startByte + inserted.Length)..].Should().Equal(original[endByte..]);
        edited.Should().NotEqual(original); return edited;
    }

    private static byte[] ReadBytes(ZipArchiveEntry entry)
    { using var stream = entry.Open(); using var bytes = new MemoryStream(); stream.CopyTo(bytes); return bytes.ToArray(); }

    private static TextDocument Create(bool priorAbsent)
    {
        var raw = new RunFormatting { FontFamily = "Carlito", FontSizePt = 12, LanguageTag = "en-US" };
        var document = new TextDocument(); document.Properties.Clear();
        foreach (var id in new[] { "CurrentStyle", "PriorStyle", "OtherStyle" })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Character };
        document.Blocks.Add(new Paragraph { Runs = { new Run("BODY", raw)
        {
            StyleId = "CurrentStyle", FormatRevision = new(raw with { Italic = true, FontSizePt = 11 }, "Reviewer", "2026-01-02T03:04:05Z")
                { PreviousStyleId = priorAbsent ? null : "PriorStyle" },
        } } });
        // A genuine ordered story requires the package-consistency marker; this is not a forged digest fixture.
        document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("ORDERED")]); return document;
    }
    private static void AssertWire(ZipArchive zip, bool priorAbsent)
    {
        var xml = ReadXml(zip, "word/document.xml"); var run = xml.Descendants(W + "r").Single();
        var current = run.Element(W + "rPr")!; var previous = current.Element(W + "rPrChange")!.Element(W + "rPr")!;
        ((string?)current.Element(W + "rStyle")?.Attribute(W + "val")).Should().Be("CurrentStyle");
        ((string?)previous.Element(W + "rStyle")?.Attribute(W + "val")).Should().Be(priorAbsent ? null : "PriorStyle");
    }
    private static MemoryStream Snapshot(TextDocument document)
    { var stream = new MemoryStream(); DocxSnapshotCodec.FileAdapter.Save(document, stream); stream.Position = 0; return stream; }
    private static ZipArchive Open(MemoryStream stream)
    { stream.Position = 0; return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
    private static XDocument ReadXml(ZipArchive zip, string name)
    { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
}
