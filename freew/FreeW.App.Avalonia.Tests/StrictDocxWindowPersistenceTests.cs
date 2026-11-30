using System.IO.Compression;
using System.Xml.Linq;
using Avalonia.Headless;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class StrictDocxWindowPersistenceTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private readonly TestTemporaryDirectory _temporaryDirectory = new(nameof(StrictDocxWindowPersistenceTests));
    public void Dispose() => _temporaryDirectory.Dispose();

    [Theory]
    [InlineData("startup")]
    [InlineData("finder")]
    [InlineData("recovery")]
    public Task ActualWindowOpenRoutes_EditAndSaveTheStrictPackage(string route) => Session.Dispatch(async () =>
    {
        var source = Path.Combine(_temporaryDirectory.Path, route + ".docx");
        var model = TextDocument.CreateEmpty();
        model.Blocks.Clear();
        model.Blocks.Add(new Paragraph("original"));
        using (var stream = File.Create(source)) DocxFileAdapter.Strict().Save(model, stream);
        var primary = CreateWindow(route == "startup" ? [source] : []);
        MainWindow? child = null;
        try
        {
            var target = primary;
            if (route == "finder")
            {
                child = (await primary.OpenActivatedPathsAsync([new Uri(source).AbsoluteUri])).Single();
                target = child;
            }
            else if (route == "recovery")
            {
                var snapshot = Path.Combine(_temporaryDirectory.Path, "recovery.snapshot");
                FreeWAutosaveProfile.Session.WriteSnapshot(new DocumentPersistenceWorkflow().Open(source).Document, snapshot);
                (await target.DocumentFileWorkflowForTests.OpenSnapshotAsync(snapshot, source)).Succeeded.Should().BeTrue();
            }
            target.Editor.Document.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
            target.Editor.InsertText("edited ");

            (await target.DocumentFileWorkflowForTests.SaveCurrentPathAsync(source)).Succeeded.Should().BeTrue();

            using var zip = ZipFile.OpenRead(source);
            using var input = zip.GetEntry("word/document.xml")!.Open();
            var documentXml = XDocument.Load(input);
            documentXml.Root!.Name.NamespaceName.Should().Be("http://purl.oclc.org/ooxml/wordprocessingml/main");
            documentXml.Descendants().Where(element => element.Name.LocalName == "t")
                .Select(element => element.Value).Should().Contain(value => value.Contains("edited", StringComparison.Ordinal));
        }
        finally
        {
            child?.Close();
            primary.Close();
        }
        return true;
    }, CancellationToken.None);

    private MainWindow CreateWindow(IReadOnlyList<string> paths) => new(paths, new FreeWOptions(),
        ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(_temporaryDirectory.Path, Guid.NewGuid().ToString("N"), "settings.json")),
        promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
        showFileCommandErrorAsync: (_, error) => Task.FromException(error), suppressStartupRecoveryOffer: true);
}
