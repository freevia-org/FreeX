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

    private FreeWDocumentFileWorkflow Workflow(TextDocument document, DocumentPersistenceWorkflow? persistence = null) =>
        new(new FileCommandWorkflow(
                maxRecentEntries: () => 10,
                onChanged: () => { },
                promptSaveChanges: _ => SaveChangesPrompt.DontSave,
                save: () => true,
                loadRecentFilesStore: () => RecentFilesStore.Load(FilePath("recent.json"))),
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
