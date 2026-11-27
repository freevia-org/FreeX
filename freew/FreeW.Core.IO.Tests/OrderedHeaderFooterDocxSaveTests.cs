using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    [Theory]
    [InlineData("Header")]
    [InlineData("Footer")]
    [InlineData("EvenHeader")]
    [InlineData("EvenFooter")]
    [InlineData("FirstHeader")]
    [InlineData("FirstFooter")]
    [InlineData("Nonfinal")]
    public void EveryOwnedSlot_IsValidatedBeforeAnyStreamOperation(string slot)
    {
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("owned") });
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body"));
        var slots = document.FinalSectionHeadersFooters;
        if (slot == "Nonfinal")
        {
            var section = new Section(new PageSettings(), SectionBreakKind.NextPage); document.Blocks.Add(new Paragraph { SectionBreak = section });
            slots = section.HeadersFooters; slot = "FirstFooter";
        }
        switch (slot)
        {
            case "Header": slots.Header = story; break;
            case "Footer": slots.Footer = story; break;
            case "EvenHeader": slots.EvenHeader = story; break;
            case "EvenFooter": slots.EvenFooter = story; break;
            case "FirstHeader": slots.FirstHeader = story; break;
            case "FirstFooter": slots.FirstFooter = story; break;
        }
        story.Paragraphs.Clear();
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<HeaderFooterIntegrityException>();
        target.Operations.Should().BeEmpty(); target.StoredBytes.Should().Equal(1, 2, 3, 4, 5);
        target.StoredPosition.Should().Be(3);
    }

    [Fact]
    public void PoisonedNestedOrderingAndUpdatedFlatAliases_StillFailBeforeWriting()
    {
        using var input = SourcePackage(T(P("before") + T(P("nested")) + P("tail")));
        var document = ReadOrdered(input); var story = document.Header!;
        var cell = ((Table)story.OrderedBlocks![0]).Rows[0].Cells[0];
        cell.NestedTableParagraphOffsets[0] = 0;
        story.Paragraphs.Clear();
        story.Paragraphs.Add(cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0]);
        story.Paragraphs.AddRange(cell.Paragraphs);
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<HeaderFooterIntegrityException>(); target.Operations.Should().BeEmpty();
        target.StoredPosition.Should().Be(3);
    }

    [Fact]
    public void ExplicitOrderedBlankAndInactiveSlots_AreRetainedWithoutSyntheticParagraphs()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body"));
        var shared = HeaderFooter.FromOrderedBlocks(Array.Empty<Block>());
        var slots = document.FinalSectionHeadersFooters;
        slots.Header = slots.Footer = slots.EvenHeader = slots.EvenFooter = slots.FirstHeader = slots.FirstFooter = shared;
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            var stories = zip.Entries.Where(entry => entry.FullName.StartsWith("word/header", StringComparison.Ordinal)
                || entry.FullName.StartsWith("word/footer", StringComparison.Ordinal)).ToArray();
            stories.Should().HaveCount(6);
            foreach (var entry in stories)
            {
                using var source = entry.Open(); XDocument.Load(source).Root!.Elements().Should().BeEmpty();
            }
        }
        stream.Position = 0; var restored = ReadOrdered(stream).FinalSectionHeadersFooters;
        HeaderFooter?[] values = [restored.Header, restored.Footer, restored.EvenHeader, restored.EvenFooter, restored.FirstHeader, restored.FirstFooter];
        values.Should().OnlyContain(value => value != null && value.HasOrderedBlocks && value.OrderedBlocks!.Count == 0);
        document.Page.DifferentFirstPage.Should().BeFalse(); document.Page.DifferentOddEvenPages.Should().BeFalse();
        shared.Paragraphs.Should().BeEmpty();
    }

    [Fact]
    public void MalformedOrderedCustomProperties_AreRejectedBeforeDestinationAccess()
    {
        var paragraph = new Paragraph("wrapped") { BlockCustomXml = new BlockCustomXml("value", "urn:synthetic", "<malformed") };
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks(new Block[] { paragraph }) };
        document.Blocks.Add(new Paragraph("body"));
        using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<System.Xml.XmlException>(); target.Operations.Should().BeEmpty();
    }

    [Fact]
    public void UnsupportedOrderedExportDepth_FailsBeforeDestinationAccess()
    {
        var outer = Table.Create(1, 1); var table = outer;
        for (var index = 0; index < 65; index++)
        {
            var child = Table.Create(1, 1);
            table.Rows[0].Cells[0].NestedTables.Add(child);
            table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
            table = child;
        }
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks(new Block[] { outer }) };
        document.Blocks.Add(new Paragraph("body")); using var target = new OperationTrackingStream();
        Action write = () => DocxWriter.Write(document, target);
        write.Should().Throw<NotSupportedException>(); target.Operations.Should().BeEmpty();
    }

    private sealed class OperationTrackingStream : Stream
    {
        private readonly MemoryStream _storage = new(new byte[] { 1, 2, 3, 4, 5 }, writable: true);
        internal List<string> Operations { get; } = [];
        internal byte[] StoredBytes => _storage.ToArray();
        internal long StoredPosition => _storage.Position;
        internal OperationTrackingStream() { _storage.Position = 3; }
        public override bool CanRead { get { Operations.Add("CanRead"); return true; } }
        public override bool CanWrite { get { Operations.Add("CanWrite"); return true; } }
        public override bool CanSeek { get { Operations.Add("CanSeek"); return true; } }
        public override long Length { get { Operations.Add("Length"); return _storage.Length; } }
        public override long Position { get { Operations.Add("Position.get"); return _storage.Position; } set { Operations.Add("Position.set"); _storage.Position = value; } }
        public override void Flush() { Operations.Add("Flush"); _storage.Flush(); }
        public override int Read(byte[] buffer, int offset, int count) { Operations.Add("Read"); return _storage.Read(buffer, offset, count); }
        public override long Seek(long offset, SeekOrigin origin) { Operations.Add("Seek"); return _storage.Seek(offset, origin); }
        public override void SetLength(long value) { Operations.Add("SetLength"); _storage.SetLength(value); }
        public override void Write(byte[] buffer, int offset, int count) { Operations.Add("Write"); _storage.Write(buffer, offset, count); }
        protected override void Dispose(bool disposing) { if (disposing) _storage.Dispose(); base.Dispose(disposing); }
    }
}
