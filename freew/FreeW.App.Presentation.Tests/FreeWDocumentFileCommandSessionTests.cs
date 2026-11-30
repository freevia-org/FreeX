using System.Text;
using Free.Shared.AppServices;
using Free.Shared.IO;
using Free.Shared.Shell;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FreeWDocumentFileCommandSessionTests : IDisposable
{
    private static readonly SisterAppFileTextSpec Text = new(
        "Open document",
        "Save document",
        "Document",
        "creating a new document",
        "opening another document",
        "opening a document",
        "saving a document",
        "inserting a picture",
        "Insert picture",
        new SisterAppFileStatusTextSpec(
            "{0} unavailable.",
            "{0} requires a local path.",
            "{0} does not support {1}.",
            "Unsupported extension {0}.",
            "{0} failed: {1}",
            "Opened {0}",
            "Saved {0}",
            "Inserted {0}",
            "Save as {0}"));

    private readonly TestTemporaryDirectory _temporaryDirectory = new(nameof(FreeWDocumentFileCommandSessionTests));

    public void Dispose() => _temporaryDirectory.Dispose();

    [Fact]
    public async Task OpenAsync_OwnsPickerExecutionAndFeedbackCeremony()
    {
        var path = Path.Combine(_temporaryDirectory.Path, "Opened.docx");
        await File.WriteAllTextAsync(path, "payload");
        var lifecycle = CreateLifecycle();
        var loaded = TextDocument.CreateEmpty();
        var feedback = new List<FreeWDocumentFileFeedback>();
        var workflow = CreateWorkflow(
            lifecycle,
            [new RecordingAdapter(".docx", canSave: true, Document("opened"))],
            () => loaded,
            document => loaded = document);
        var session = CreateSession(
            workflow,
            lifecycle,
            pickOpenPathAsync: _ => Task.FromResult<string?>(path),
            presentFeedback: feedback.Add);

        var opened = await session.OpenAsync();

        opened.Should().BeTrue();
        loaded.PlainText.Trim().Should().Be("opened");
        lifecycle.CurrentPath.Should().Be(path);
        feedback.Should().ContainSingle(item => item.Succeeded && item.Message.Contains("Opened.docx"));
    }

    [Fact]
    public async Task SaveAsync_ReadOnlyCurrentFormatFallsThroughToSharedSaveAsPicker()
    {
        var lifecycle = CreateLifecycle();
        var legacyPath = Path.Combine(_temporaryDirectory.Path, "ReadOnly.legacy");
        lifecycle.MarkDirtyWithPath(legacyPath);
        var savePath = Path.Combine(_temporaryDirectory.Path, "Saved.docx");
        FreeWDocumentSavePickerRequest? pickerRequest = null;
        var document = Document("saved");
        var workflow = CreateWorkflow(
            lifecycle,
            [
                new RecordingAdapter(".legacy", canSave: false, document),
                new RecordingAdapter(".docx", canSave: true, document),
            ],
            () => document,
            _ => { });
        var session = CreateSession(
            workflow,
            lifecycle,
            pickSaveTargetAsync: request =>
            {
                pickerRequest = request;
                return Task.FromResult<FreeWDocumentSavePickerResult?>(new(savePath));
            });

        var saved = await session.SaveAsync();

        saved.Should().BeTrue();
        pickerRequest.Should().NotBeNull();
        pickerRequest!.CurrentPath.Should().Be(legacyPath);
        pickerRequest.Title.Should().Be(Text.SavePickerTitle);
        File.ReadAllText(savePath).Should().Be("saved");
        lifecycle.CurrentPath.Should().Be(savePath);
    }

    [Fact]
    public async Task SaveCopyAsync_UsesCopyTitleWithoutChangingCurrentPath()
    {
        var lifecycle = CreateLifecycle();
        var currentPath = Path.Combine(_temporaryDirectory.Path, "Current.docx");
        lifecycle.MarkSavedWithPath(currentPath, suppressRecentFiles: true);
        var copyPath = Path.Combine(_temporaryDirectory.Path, "Copy.docx");
        FreeWDocumentSavePickerRequest? pickerRequest = null;
        var document = Document("copy");
        var workflow = CreateWorkflow(
            lifecycle,
            [new RecordingAdapter(".docx", canSave: true, document)],
            () => document,
            _ => { });
        var session = CreateSession(
            workflow,
            lifecycle,
            pickSaveTargetAsync: request =>
            {
                pickerRequest = request;
                return Task.FromResult<FreeWDocumentSavePickerResult?>(new(copyPath));
            });

        var saved = await session.SaveCopyAsync();

        saved.Should().BeTrue();
        pickerRequest!.Title.Should().Be(FreeWDocumentFileFeedbackPlanner.SaveCopyCommand);
        lifecycle.CurrentPath.Should().Be(currentPath);
        File.ReadAllText(copyPath).Should().Be("copy");
    }

    [Fact]
    public async Task SaveAsFormatAsync_DelegatesPreferredExtensionToSharedPickerRequest()
    {
        var lifecycle = CreateLifecycle();
        var document = Document("draft");
        var workflow = CreateWorkflow(
            lifecycle,
            [new RecordingAdapter(".odt", canSave: true, document)],
            () => document,
            _ => { });
        FreeWDocumentSavePickerRequest? request = null;
        var session = CreateSession(
            workflow,
            lifecycle,
            pickSaveTargetAsync: value =>
            {
                request = value;
                return Task.FromResult<FreeWDocumentSavePickerResult?>(null);
            });

        var saved = await session.SaveAsFormatAsync(".odt");

        saved.Should().BeFalse();
        request.Should().NotBeNull();
        request!.PreferredExtension.Should().Be(".odt");
        request.SuggestedFileName.Should().BeNull();
    }

    [Theory]
    [InlineData(0, "http://purl.oclc.org/ooxml/wordprocessingml/main")]
    [InlineData(1, "http://schemas.openxmlformats.org/wordprocessingml/2006/main")]
    public async Task SaveAsFormatAsync_StrictChoiceSurvivesPathOnlyPickerUnlessOverridden(
        int pickerFilterIndex, string expectedNamespace)
    {
        var lifecycle = CreateLifecycle();
        var document = Document("Strict format payload");
        IDocumentFileAdapter[] adapters = [DocxFileAdapter.Docx(), DocxFileAdapter.Strict()];
        var workflow = CreateWorkflow(lifecycle, adapters, () => document, _ => { });
        var path = Path.Combine(_temporaryDirectory.Path, "Strict.docx");
        FreeWDocumentSavePickerRequest? request = null;
        var session = CreateSession(workflow, lifecycle, pickSaveTargetAsync: value =>
        {
            request = value;
            return Task.FromResult<FreeWDocumentSavePickerResult?>(new(path, pickerFilterIndex));
        });

        (await session.SaveAsFormatAsync(".docx", 2)).Should().BeTrue();

        request!.PreferredFilterIndex.Should().Be(2);
        using var archive = System.IO.Compression.ZipFile.OpenRead(path);
        using var stream = archive.GetEntry("word/document.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(stream);
        xml.Root!.Name.NamespaceName.Should().Be(expectedNamespace);
        xml.Descendants().Where(node => node.Name.LocalName == "t").Select(node => node.Value)
            .Should().Contain("Strict format payload");
    }

    [Fact]
    public async Task SaveAsFormatAsync_ChangedFilenameExtensionUsesItsOwnWriter()
    {
        var lifecycle = CreateLifecycle();
        var document = Document("RTF payload");
        var adapters = DocumentFileAdapterCatalog.CreateDefaultAdapters();
        var strictIndex = adapters.SelectMany(adapter => adapter.Formats).Where(format => format.CanSave)
            .Select((format, index) => (format, index)).Single(row => row.format.FormatName == "Strict Open XML Document").index + 1;
        var workflow = CreateWorkflow(lifecycle, adapters, () => document, _ => { }, confirmCompatibility: true);
        var path = Path.Combine(_temporaryDirectory.Path, "Changed.rtf");
        var session = CreateSession(workflow, lifecycle,
            pickSaveTargetAsync: _ => Task.FromResult<FreeWDocumentSavePickerResult?>(new(path)));

        (await session.SaveAsFormatAsync(".docx", strictIndex)).Should().BeTrue();

        File.ReadAllText(path).Should().StartWith("{\\rtf");
        lifecycle.CurrentPath.Should().Be(path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAsync_KeepsExplicitStrictWriterAfterEditingAndOptionalSaveCopy(bool saveCopy)
    {
        var lifecycle = CreateLifecycle();
        var document = Document("Initial payload");
        IDocumentFileAdapter[] adapters = [DocxFileAdapter.Docx(), DocxFileAdapter.Strict()];
        var workflow = CreateWorkflow(lifecycle, adapters, () => document, _ => { });
        var path = Path.Combine(_temporaryDirectory.Path, "Current.docx");
        var session = CreateSession(workflow, lifecycle,
            pickSaveTargetAsync: _ => Task.FromResult<FreeWDocumentSavePickerResult?>(new(path)));
        (await session.SaveAsFormatAsync(".docx", 2)).Should().BeTrue();
        if (saveCopy)
            (await workflow.SavePathAsync(Path.Combine(_temporaryDirectory.Path, "Copy.docx"),
                kind: DocumentSaveExecutionKind.SaveCopy)).Succeeded.Should().BeTrue();
        document.Blocks.Add(new Paragraph("Later edit"));
        lifecycle.MarkDirty();

        (await session.SaveAsync()).Should().BeTrue();

        using var archive = System.IO.Compression.ZipFile.OpenRead(path);
        using var stream = archive.GetEntry("word/document.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(stream);
        xml.Root!.Name.NamespaceName.Should().Be("http://purl.oclc.org/ooxml/wordprocessingml/main");
        xml.Descendants().Where(node => node.Name.LocalName == "t").Select(node => node.Value)
            .Should().Contain("Later edit");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAsync_DoesNotReuseStrictWriterAfterNewDocumentOrExplicitFormatChange(bool newDocument)
    {
        var lifecycle = CreateLifecycle();
        var document = Document("Initial payload");
        IDocumentFileAdapter[] adapters = [DocxFileAdapter.Docx(), DocxFileAdapter.Strict()];
        var workflow = CreateWorkflow(lifecycle, adapters, () => document, _ => { });
        var path = Path.Combine(_temporaryDirectory.Path, "Reused.docx");
        (await workflow.SavePathAsync(path, filterIndex: 2)).Succeeded.Should().BeTrue();
        if (newDocument)
            document = Document("Replacement document");
        else
            (await workflow.SavePathAsync(path, filterIndex: 1)).Succeeded.Should().BeTrue();
        lifecycle.MarkDirtyWithPath(path);
        var session = CreateSession(workflow, lifecycle);

        (await session.SaveAsync()).Should().BeTrue();

        using var archive = System.IO.Compression.ZipFile.OpenRead(path);
        using var stream = archive.GetEntry("word/document.xml")!.Open();
        System.Xml.Linq.XDocument.Load(stream).Root!.Name.NamespaceName
            .Should().Be("http://schemas.openxmlformats.org/wordprocessingml/2006/main");
    }

    private FreeWDocumentFileCommandSession CreateSession(
        FreeWDocumentFileWorkflow workflow,
        FileCommandWorkflow lifecycle,
        Func<FreeWDocumentOpenPickerRequest, Task<string?>>? pickOpenPathAsync = null,
        Func<FreeWDocumentSavePickerRequest, Task<FreeWDocumentSavePickerResult?>>? pickSaveTargetAsync = null,
        Action<FreeWDocumentFileFeedback>? presentFeedback = null) =>
        new(
            workflow,
            new FreeWFileCommandLifecyclePorts(
                () => lifecycle.CurrentPath,
                () => lifecycle.CurrentFileName,
                (action, loadAsync) => lifecycle.NewAsync(action, loadAsync),
                lifecycle.OpenAsync,
                lifecycle.SaveAsync),
            new FreeWDocumentFileCommandPorts(
                () => Task.CompletedTask,
                pickOpenPathAsync ?? (_ => Task.FromResult<string?>(null)),
                () => Task.FromResult<string?>(null),
                pickSaveTargetAsync ?? (_ => Task.FromResult<FreeWDocumentSavePickerResult?>(null)),
                presentFeedback ?? (_ => { })),
            Text);

    private FreeWDocumentFileWorkflow CreateWorkflow(
        FileCommandWorkflow lifecycle,
        IReadOnlyList<IDocumentFileAdapter> adapters,
        Func<TextDocument> getDocument,
        Action<TextDocument> loadDocument,
        bool confirmCompatibility = false) =>
        new(
            lifecycle,
            new DocumentPersistenceWorkflow(adapters),
            new FreeWDocumentFilePorts(
                getDocument,
                (document, _) =>
                {
                    loadDocument(document);
                    return ValueTask.CompletedTask;
                },
                ConfirmSaveCompatibilityAsync: confirmCompatibility
                    ? (_, _) => ValueTask.FromResult(true)
                    : null));

    private FileCommandWorkflow CreateLifecycle() =>
        new(
            static () => 10,
            static () => { },
            static _ => SaveChangesPrompt.DontSave,
            static () => true,
            loadRecentFilesStore: () => RecentFilesStore.Load(
                Path.Combine(_temporaryDirectory.Path, "recent.json")));

    private static TextDocument Document(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        return document;
    }

    private sealed class RecordingAdapter(
        string extension,
        bool canSave,
        TextDocument loadDocument) : IDocumentFileAdapter
    {
        public string Extension => extension;

        public string FormatName => "Test document";

        public IReadOnlyList<FileFormatDescriptor> Formats { get; } =
            [new(extension, "Test document", CanOpen: true, CanSave: canSave)];

        public TextDocument Load(Stream stream) => loadDocument;

        public void Save(TextDocument document, Stream stream)
        {
            var bytes = Encoding.UTF8.GetBytes(document.PlainText.Trim());
            stream.Write(bytes);
        }
    }
}
