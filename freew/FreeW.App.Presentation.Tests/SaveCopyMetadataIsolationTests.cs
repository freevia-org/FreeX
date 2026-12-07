using System.Text.Json;
using Free.Shared.IO;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class SaveCopyMetadataIsolationTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporary = new(nameof(SaveCopyMetadataIsolationTests));

    public void Dispose() => _temporary.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveCopy_StampsWrittenPackageWithoutPublishingSourceMetadata(bool emptyOriginal)
    {
        var document = Document();
        if (emptyOriginal)
        {
            document.Properties.Modified = null;
            document.Properties.LastModifiedBy = null;
        }
        var properties = document.Properties;
        var before = JsonSerializer.Serialize(properties);
        var adapter = new DocxFileAdapter();
        var target = Target(adapter);
        string? publishedProperties = null;
        var result = await Coordinator(adapter).SaveAsync(new(document, target, DocumentSaveExecutionKind.SaveCopy)
        {
            WriteHooks = new(_ => true, _ => publishedProperties = JsonSerializer.Serialize(document.Properties)),
        });

        result.Succeeded.Should().BeTrue();
        document.Properties.Should().BeSameAs(properties);
        JsonSerializer.Serialize(document.Properties).Should().Be(before);
        publishedProperties.Should().Be(before, "the successful disk receipt must observe the original source metadata");
        using var stream = File.OpenRead(target.Path);
        var written = adapter.Load(stream);
        written.Properties.Modified.Should().NotBeNull();
        written.Properties.Modified.Should().NotBe(new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero));
        written.Properties.LastModifiedBy.Should().Be("Fixture writer");
        written.Paragraphs.Single().PlainText.Should().Be("Copy payload");
    }

    [Fact]
    public async Task Save_StillPublishesItsSuccessfulStamp()
    {
        var document = Document();
        var staleModified = document.Properties.Modified;
        var adapter = new DocxFileAdapter();
        var target = Target(adapter);
        var completed = false;
        var result = await Coordinator(adapter).SaveAsync(new(document, target, DocumentSaveExecutionKind.Save,
            CompleteSaveAsync: (_, _) => { completed = true; return ValueTask.CompletedTask; }));

        result.Succeeded.Should().BeTrue();
        completed.Should().BeTrue();
        document.Properties.Modified.Should().NotBe(staleModified);
        document.Properties.LastModifiedBy.Should().Be("Fixture writer");
        using var stream = File.OpenRead(target.Path);
        adapter.Load(stream).Properties.LastModifiedBy.Should().Be(document.Properties.LastModifiedBy);
    }

    [Fact]
    public async Task FailedCopy_PreservesSourceMetadataAndExistingTarget()
    {
        var document = Document();
        var before = JsonSerializer.Serialize(document.Properties);
        var adapter = new FailingAdapter();
        var target = Target(adapter);
        await File.WriteAllTextAsync(target.Path, "Existing target");
        var published = false;
        var result = await Coordinator(adapter).SaveAsync(new(document, target, DocumentSaveExecutionKind.SaveCopy)
        {
            WriteHooks = new(_ => true, _ => published = true),
        });

        result.Succeeded.Should().BeFalse();
        published.Should().BeFalse();
        JsonSerializer.Serialize(document.Properties).Should().Be(before);
        (await File.ReadAllTextAsync(target.Path)).Should().Be("Existing target");
        Directory.GetFiles(_temporary.Path).Should().ContainSingle();
    }

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Copy payload"));
        document.Properties.Author = "Fixture writer";
        document.Properties.Modified = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        document.Properties.LastModifiedBy = "Previous writer";
        return document;
    }

    private DocumentSaveTarget Target(IDocumentFileAdapter adapter) => new(
        Path.Combine(_temporary.Path, "copy.docx"), adapter,
        adapter.Formats.Single(format => format.Extension == ".docx"));

    private static DocumentFileExecutionCoordinator Coordinator(IDocumentFileAdapter adapter) =>
        new(new DocumentPersistenceWorkflow([adapter]));

    private sealed class FailingAdapter : IDocumentFileAdapter
    {
        public string Extension => ".docx";
        public string FormatName => "Word Document";
        public TextDocument Load(Stream stream) => new DocxFileAdapter().Load(stream);
        public void Save(TextDocument document, Stream stream)
        {
            new DocxFileAdapter().Save(document, stream);
            throw new IOException("Synthetic failure after package write");
        }
    }
}
