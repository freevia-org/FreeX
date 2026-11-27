using System.IO;
using System.Text;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    [Fact]
    public void NestedWordPackage_PropagatesOptInAndDoesNotHideUnsupportedStory()
    {
        using var nested = SourcePackage("<w:sdt><w:sdtContent/></w:sdt>");
        var parts = new Dictionary<string, byte[]>
        {
            ["word/nested.docx"] = nested.ToArray(),
            ["[Content_Types].xml"] = Encoding.UTF8.GetBytes("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"docx\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/header1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml\"/></Types>"),
            ["word/_rels/document.xml.rels"] = Encoding.UTF8.GetBytes("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"header\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header1.xml\"/><Relationship Id=\"chunk\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/aFChunk\" Target=\"nested.docx\"/></Relationships>")
        };
        using var opted = SourcePackage(P("outer"), parts, "<w:altChunk r:id=\"chunk\"/>");
        Action read = () => ReadOrdered(opted);
        read.Should().Throw<OrderedHeaderFooterUnsupportedException>().Which.Reason.Should().Be("EmptyWrapper");
        using var legacy = SourcePackage(P("outer"), parts, "<w:altChunk r:id=\"chunk\"/>");
        DocxReader.Read(legacy).Header!.HasOrderedBlocks.Should().BeFalse();
    }

    [Fact]
    public void ReentrantPublicRead_DuringOuterStylesRead_RemainsLegacy()
    {
        const string marker = "STYLES_REENTRY_MARKER";
        var extra = new Dictionary<string, byte[]>
        {
            ["word/styles.xml"] = Encoding.UTF8.GetBytes("<w:styles xmlns:w=\"" + W + "\"><w:style w:type=\"paragraph\" w:styleId=\"" + marker + "\"><w:name w:val=\"Synthetic\"/></w:style></w:styles>"),
            // Keep style payload out of the initial ZIP end-record scan. The callback therefore fires
            // on the real style-part read, after the outer document-scoped options lease exists.
            ["word/padding.bin"] = new byte[128 * 1024]
        };
        using var source = SourcePackage(T(P("cell")) + P("", "Header"), extra);
        var bytes = source.ToArray(); var nestedWasLegacy = false;
        using var stream = new ReadCallbackStream(bytes, marker, () =>
        {
            using var nested = new MemoryStream(bytes, writable: false);
            nestedWasLegacy = !DocxReader.Read(nested).Header!.HasOrderedBlocks;
        });
        var document = ReadOrdered(stream);
        stream.CallbackCount.Should().Be(1); nestedWasLegacy.Should().BeTrue();
        document.Header!.HasOrderedBlocks.Should().BeTrue(); document.Header.OrderedBlocks!.Should().HaveCount(2);
    }

    private sealed class ReadCallbackStream(byte[] bytes, string marker, Action callback) : Stream
    {
        private readonly MemoryStream _storage = new(bytes, writable: false);
        private string _tail = "";
        internal int CallbackCount { get; private set; }
        private void Observe(ReadOnlySpan<byte> bytesRead)
        {
            if (CallbackCount != 0) return;
            var text = _tail + Encoding.UTF8.GetString(bytesRead);
            if (text.Contains(marker, StringComparison.Ordinal)) { CallbackCount++; callback(); }
            _tail = text.Length >= marker.Length ? text[^(marker.Length - 1)..] : text;
        }
        public override int Read(byte[] buffer, int offset, int count) { var n = _storage.Read(buffer, offset, count); Observe(buffer.AsSpan(offset, n)); return n; }
        public override int Read(Span<byte> buffer) { var n = _storage.Read(buffer); Observe(buffer[..n]); return n; }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _storage.Length;
        public override long Position { get => _storage.Position; set => _storage.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => _storage.Seek(offset, origin);
        public override void Flush() => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _storage.Dispose(); base.Dispose(disposing); }
    }
}
