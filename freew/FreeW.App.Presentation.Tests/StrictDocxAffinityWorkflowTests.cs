using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.AppServices;
using Free.Shared.IO;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class StrictDocxAffinityWorkflowTests : IDisposable
{
    private const string StrictNamespace = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    private const string TransitionalNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private readonly TestTemporaryDirectory _temporaryDirectory = new(nameof(StrictDocxAffinityWorkflowTests));

    public void Dispose() => _temporaryDirectory.Dispose();

    [Theory]
    [InlineData("open")]
    [InlineData("snapshot-clone")]
    [InlineData("new-window")]
    [InlineData("autosave")]
    [InlineData("encrypted-autosave")]
    public async Task StrictPackage_RetainsItsEncodingThroughDocumentLifecycleAndOrdinarySave(string route)
    {
        var sourcePath = FilePath("source.docx");
        WritePackage(Document("source"), sourcePath, DocxFileAdapter.Strict());
        PackageNamespace(sourcePath).Should().Be(StrictNamespace);
        var persistence = new DocumentPersistenceWorkflow();
        var document = persistence.Open(sourcePath).Document;

        if (route == "snapshot-clone")
            document = FreeWDocumentSnapshot.Clone(document);
        else if (route == "new-window")
            document = new FreeWDocumentWindowPlanner().CreateNext(document, sourcePath, true).Document;
        else if (route is "autosave" or "encrypted-autosave")
        {
            if (route == "encrypted-autosave")
                document.EncryptionPassword = "snapshot-test-password";
            var snapshotPath = FilePath("recovery.snapshot");
            FreeWAutosaveProfile.Session.WriteSnapshot(document, snapshotPath);
            PackageNamespace(snapshotPath, document.EncryptionPassword).Should().Be(StrictNamespace,
                "the recovery package itself must retain Strict encoding");
            persistence.RequestPassword = _ => "snapshot-test-password";
            document = persistence.OpenSnapshot(snapshotPath, originalPath: null).Document;
        }

        document.Blocks.Add(new Paragraph("edited"));
        var destination = FilePath("saved.docx");
        var workflow = Workflow(document, persistence);
        var saved = await workflow.SaveCurrentPathAsync(destination);

        saved.Succeeded.Should().BeTrue();
        PackageNamespace(destination, document.EncryptionPassword).Should().Be(StrictNamespace);
        var reopened = document.EncryptionPassword is { Length: > 0 } password
            ? ReadEncrypted(destination, password)
            : DocxReader.Read(destination);
        reopened.PlainText.Should().Contain("edited");
    }

    [Fact]
    public async Task TransitionalPackage_OrdinarySaveRetainsExistingEncoding()
    {
        var sourcePath = FilePath("transitional.docx");
        WritePackage(Document("source"), sourcePath, new DocxFileAdapter());
        var document = new DocumentPersistenceWorkflow().Open(sourcePath).Document;
        var destination = FilePath("saved-transitional.docx");
        (await Workflow(document).SaveCurrentPathAsync(destination)).Succeeded.Should().BeTrue();
        PackageNamespace(destination).Should().Be(TransitionalNamespace);
    }

    [Theory]
    [InlineData("snapshot-clone", false, false)]
    [InlineData("new-window", false, false)]
    [InlineData("recovery", false, false)]
    [InlineData("snapshot-clone", true, false)]
    [InlineData("snapshot-clone", false, true)]
    public async Task FirstSaveWithoutCurrentPath_UsesRealNativePickerPlanAndHonorsExplicitChoice(
        string route, bool chooseTransitional, bool typeRtfExtension)
    {
        var sourcePath = FilePath("picker-source.docx");
        WritePackage(Document("source"), sourcePath, DocxFileAdapter.Strict());
        var persistence = new DocumentPersistenceWorkflow();
        var document = persistence.Open(sourcePath).Document;
        if (route == "snapshot-clone") document = FreeWDocumentSnapshot.Clone(document);
        else if (route == "new-window") document = new FreeWDocumentWindowPlanner().CreateNext(document, null, true).Document;
        else
        {
            var snapshot = FilePath("picker.snapshot");
            FreeWAutosaveProfile.Session.WriteSnapshot(document, snapshot);
            document = persistence.OpenSnapshot(snapshot, null).Document;
        }
        var lifecycle = Lifecycle();
        var workflow = new FreeWDocumentFileWorkflow(lifecycle, persistence,
            new FreeWDocumentFilePorts(() => document, (_, _) => ValueTask.CompletedTask,
                ConfirmSaveCompatibilityAsync: (_, _) => ValueTask.FromResult(true)));
        var destination = FilePath(typeRtfExtension ? "picker.rtf" : "picker.docx");
        var session = new FreeWDocumentFileCommandSession(workflow,
            new FreeWFileCommandLifecyclePorts(() => lifecycle.CurrentPath, () => lifecycle.CurrentFileName,
                (action, loadAsync) => lifecycle.NewAsync(action, loadAsync), lifecycle.OpenAsync, lifecycle.SaveAsync),
            new FreeWDocumentFileCommandPorts(() => Task.CompletedTask, _ => Task.FromResult<string?>(null),
                () => Task.FromResult<string?>(null), request =>
                {
                    request.CurrentPath.Should().BeNull();
                    request.DefaultFilterIndex.Should().BeGreaterThan(0);
                    request.PreferredFilterIndex.Should().Be(chooseTransitional ? 1 : 0);
                    var plan = persistence.BuildSavePickerPlan(request.CurrentPath, request.CurrentFileName,
                        "Document", request.PreferredExtension, request.PreferredFilterIndex, request.DefaultFilterIndex);
                    plan.FileTypes.SelectMany(type => type.Patterns).Should().OnlyHaveUniqueItems();
                    plan.FileTypes.Single(type => type.Patterns.Contains("*.docx")).DisplayName
                        .Should().Be(chooseTransitional ? "Word Document" : "Strict Open XML Document");
                    if (!chooseTransitional) plan.FileTypes.SelectMany(type => type.Patterns).Should().Contain("*.rtf");
                    plan.DefaultExtensionWithDot.Should().Be(".docx");
                    return Task.FromResult<FreeWDocumentSavePickerResult?>(new(destination));
                }, _ => { }), new("Open", "Save", "Document", "New", "Open", "Open", "Save", "Insert", "Insert",
                    new("{0}", "{0}", "{0} {1}", "{0}", "{0} {1}", "{0}", "{0}", "{0}", "{0}")));

        (chooseTransitional ? await session.SaveAsFormatAsync(".docx", 1) : await session.SaveAsync()).Should().BeTrue();

        if (typeRtfExtension)
        {
            File.ReadAllText(destination).Should().StartWith("{\\rtf");
            document.Preserved.SourceDocxConformance.Should().BeNull();
            var clone = FreeWDocumentSnapshot.Clone(document);
            clone.Preserved.SourceDocxConformance.Should().NotBe(OoxmlDocumentConformance.Strict);
            var cloneTarget = FilePath("converted-clone.docx");
            (await Workflow(clone).SaveCurrentPathAsync(cloneTarget)).Succeeded.Should().BeTrue();
            PackageNamespace(cloneTarget).Should().Be(TransitionalNamespace);
        }
        else
        {
            PackageNamespace(destination).Should().Be(chooseTransitional ? TransitionalNamespace : StrictNamespace);
            document.Blocks.Add(new Paragraph("later"));
            lifecycle.MarkDirty();
            (await session.SaveAsync()).Should().BeTrue();
            PackageNamespace(destination).Should().Be(chooseTransitional ? TransitionalNamespace : StrictNamespace);
        }
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("cancel")]
    [InlineData("failure")]
    [InlineData("explicit-writer")]
    public async Task NonIdentityOperations_DoNotChangeStrictSourceAffinity(string operation)
    {
        var sourcePath = FilePath("identity-source.docx");
        WritePackage(Document("source"), sourcePath, DocxFileAdapter.Strict());
        var document = new DocumentPersistenceWorkflow().Open(sourcePath).Document;
        var workflow = Workflow(document);
        var other = FilePath("other.docx");
        if (operation == "copy")
        {
            (await workflow.SavePathAsync(other, 1, DocumentSaveExecutionKind.SaveCopy)).Succeeded.Should().BeTrue();
            PackageNamespace(other).Should().Be(TransitionalNamespace);
        }
        else if (operation == "cancel")
        {
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            (await workflow.SavePathAsync(other, 1, cancellationToken: cancel.Token)).Succeeded.Should().BeFalse();
            File.Exists(other).Should().BeFalse();
        }
        else if (operation == "failure")
        {
            Directory.CreateDirectory(other);
            (await workflow.SavePathAsync(other, 1)).Succeeded.Should().BeFalse();
        }
        else
        {
            WritePackage(document, other, new DocxFileAdapter());
            PackageNamespace(other).Should().Be(TransitionalNamespace, "generic explicit writers keep their explicit semantics");
        }
        document.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
        var normal = FilePath("normal.docx");
        (await workflow.SaveCurrentPathAsync(normal)).Succeeded.Should().BeTrue();
        PackageNamespace(normal).Should().Be(StrictNamespace);
    }

    [Fact]
    public async Task CorruptRecoveryRefusesBeforeReplacingTheLiveDocument()
    {
        var snapshot = FilePath("invalid.snapshot");
        var recovery = Document("recovery");
        recovery.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("ordered recovery")]);
        FreeWAutosaveProfile.Session.WriteSnapshot(recovery, snapshot);
        using (var zip = ZipFile.Open(snapshot, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("freew/snapshot.xml")!;
            XDocument marker;
            using (var input = entry.Open()) marker = XDocument.Load(input);
            marker.Root!.SetAttributeValue("version", "999");
            entry.Delete();
            using var output = zip.CreateEntry("freew/snapshot.xml").Open();
            marker.Save(output);
        }
        var live = Document("live unsaved work");
        var loads = 0;
        var workflow = new FreeWDocumentFileWorkflow(Lifecycle(), new DocumentPersistenceWorkflow(),
            new FreeWDocumentFilePorts(() => live, (_, _) => { loads++; return ValueTask.CompletedTask; }));

        var result = await workflow.OpenSnapshotAsync(snapshot, null);

        result.Succeeded.Should().BeFalse();
        loads.Should().Be(0);
        live.PlainText.Should().Contain("live unsaved work");
        live.Preserved.SourceDocxConformance.Should().BeNull();
    }

    private FileCommandWorkflow Lifecycle() => new(
        maxRecentEntries: () => 10, onChanged: () => { },
        promptSaveChanges: _ => SaveChangesPrompt.DontSave, save: () => true,
        loadRecentFilesStore: () => RecentFilesStore.Load(FilePath("recent.json")));

    private FreeWDocumentFileWorkflow Workflow(TextDocument document, DocumentPersistenceWorkflow? persistence = null) =>
        new(Lifecycle(),
            persistence ?? new DocumentPersistenceWorkflow(),
            new FreeWDocumentFilePorts(() => document, (_, _) => ValueTask.CompletedTask,
                ConfirmSaveCompatibilityAsync: (_, _) => ValueTask.FromResult(true)));

    private string FilePath(string name) => Path.Combine(_temporaryDirectory.Path, name);

    private static TextDocument Document(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        return document;
    }

    private static void WritePackage(TextDocument document, string path, IDocumentFileAdapter adapter)
    {
        using var stream = File.Create(path);
        adapter.Save(document, stream);
    }

    private static string PackageNamespace(string path, string? password = null)
    {
        using var file = File.OpenRead(path);
        using var decrypted = password is { Length: > 0 } ? EncryptedDocumentPackage.Decrypt(file, password) : null;
        using var zip = new ZipArchive((Stream?)decrypted ?? file, ZipArchiveMode.Read);
        using var xml = zip.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(xml).Root!.Name.NamespaceName;
    }

    private static TextDocument ReadEncrypted(string path, string password)
    {
        using var stream = File.OpenRead(path);
        return new DocxFileAdapter().Load(stream, password);
    }
}
