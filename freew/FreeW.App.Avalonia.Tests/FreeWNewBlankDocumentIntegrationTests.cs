using System.IO.Compression;
using System.Xml.Linq;
using Avalonia.Headless;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Backstage;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FreeWNewBlankDocumentIntegrationTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private readonly TestTemporaryDirectory _temporaryDirectory = new("FreeW.NewBlank-");

    [Fact]
    public Task Startup_without_a_source_uses_native_blank_policy_and_remains_clean() => OnUiThread(() =>
    {
        var window = CreateWindow();
        try
        {
            AssertNativePolicy(window.Editor.Document);
            window.BuildBackstageCallbacks().GetIsDirty().Should().BeFalse();
            window.Editor.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task File_New_resets_the_previous_documents_policy_through_the_existing_dirty_gate() => OnUiThread(async () =>
    {
        var window = CreateWindow();
        try
        {
            window.Editor.LoadDocument(CustomDocument());
            window.Editor.InsertText("unsaved ");

            (await window.NewDocumentAsyncForTests()).Should().BeTrue();

            AssertNativePolicy(window.Editor.Document);
            window.Editor.PlainText.Should().BeEmpty();
            window.BuildBackstageCallbacks().GetIsDirty().Should().BeFalse();
            window.Editor.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task Gallery_Blank_uses_the_same_native_new_document_route() => OnUiThread(() =>
    {
        var window = CreateWindow();
        try
        {
            window.Editor.LoadDocument(CustomDocument());
            var gallery = new FreeWBackstageSession(window.BuildBackstageCallbacks()).BuildTemplateGallery();

            gallery.Sections.SelectMany(section => section.Tiles).Single(tile => tile.Id == BuiltInDocumentTemplates.BlankId).Invoke();

            AssertNativePolicy(window.Editor.Document);
            window.Editor.PlainText.Should().BeEmpty();
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Fact]
    public async Task New_save_and_read_preserve_document_policy_without_direct_paragraph_spacing()
    {
        var path = Path.Combine(_temporaryDirectory.Path, "Native Blank.docx");
        await OnUiThread(async () =>
        {
            var window = CreateWindow();
            try
            {
                (await window.NewDocumentAsyncForTests()).Should().BeTrue();
                window.Editor.InsertText("Native blank policy");
                (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
            }
            finally { window.Close(); }
        });

        var read = DocxReader.Read(path);
        read.DefaultRun.FontFamily.Should().Be("Aptos");
        read.DefaultRun.FontSizePt.Should().Be(12);
        read.DefaultParagraph.LineSpacing.Should().Be(278 / 240d);
        read.DefaultParagraph.LineSpacingIsSet.Should().BeTrue();
        read.DefaultParagraph.SpaceAfterPt.Should().Be(8);
        read.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        read.UseWordApplicationDefaultRunFormatting.Should().BeFalse();
        var paragraph = read.Paragraphs.Single();
        DocumentParagraphFormattingResolver.Resolve(read, paragraph).LineSpacing.Should().Be(278 / 240d);
        DocumentParagraphFormattingResolver.Resolve(read, paragraph).SpaceAfterPt.Should().Be(8);

        using var archive = ZipFile.OpenRead(path);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var stylesStream = archive.GetEntry("word/styles.xml")!.Open();
        var styles = XDocument.Load(stylesStream);
        var spacing = styles.Root!.Element(w + "docDefaults")!.Element(w + "pPrDefault")!.Element(w + "pPr")!.Element(w + "spacing")!;
        spacing.Attribute(w + "line")!.Value.Should().Be("278");
        spacing.Attribute(w + "lineRule")!.Value.Should().Be("auto");
        spacing.Attribute(w + "after")!.Value.Should().Be("160");
        (styles.Root.Elements(w + "style").Single(style => (string?)style.Attribute(w + "styleId") == "Normal")
            .Element(w + "pPr")?.Element(w + "spacing")).Should().BeNull();
        using var documentStream = archive.GetEntry("word/document.xml")!.Open();
        (XDocument.Load(documentStream).Descendants(w + "body").Single().Elements(w + "p").Single()
            .Element(w + "pPr")?.Element(w + "spacing")).Should().BeNull();
    }

    [Fact]
    public async Task Startup_source_keeps_its_own_document_defaults()
    {
        var path = Path.Combine(_temporaryDirectory.Path, "Authored Source.docx");
        DocxWriter.Write(CustomDocument(), path);
        await OnUiThread(() =>
        {
            var window = CreateWindow([path]);
            try
            {
                window.Editor.Document.DefaultRun.FontFamily.Should().Be("Arial");
                window.Editor.Document.DefaultRun.FontSizePt.Should().Be(14);
                window.Editor.Document.DefaultParagraph.LineSpacing.Should().Be(2);
                window.Editor.PlainText.Should().Be("Source content");
                window.BuildBackstageCallbacks().CurrentPath.Should().Be(path);
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Native_new_save_preserves_compatibility_mode_15()
    {
        var path = Path.Combine(_temporaryDirectory.Path, "Native Compatibility.docx");
        await SaveNativeBlank(path);

        DocxReader.Read(path).CompatibilityMode.Should().Be(15,
            "omitted package compatibility selects legacy mode12 rather than the native model's mode15");
    }

    [Fact]
    public async Task Native_new_save_omits_unowned_document_default_before_spacing()
    {
        var path = Path.Combine(_temporaryDirectory.Path, "Native Spacing Presence.docx");
        await SaveNativeBlank(path);
        using var archive = ZipFile.OpenRead(path);
        using var stream = archive.GetEntry("word/styles.xml")!.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var spacing = XDocument.Load(stream).Root!.Element(w + "docDefaults")!
            .Element(w + "pPrDefault")!.Element(w + "pPr")!.Element(w + "spacing")!;

        spacing.Attribute(w + "after")!.Value.Should().Be("160");
        spacing.Attribute(w + "line")!.Value.Should().Be("278");
        spacing.Attribute(w + "before").Should().BeNull(
            "native before0 has no authored presence; after8 must not manufacture the other axis");
    }

    [Fact]
    public Task Selected_built_in_template_keeps_its_authored_factory() => OnUiThread(() =>
    {
        var window = CreateWindow();
        try
        {
            var template = BuiltInDocumentTemplates.All.First(item => item.Id != BuiltInDocumentTemplates.BlankId);
            var expected = template.Create();
            var gallery = new FreeWBackstageSession(window.BuildBackstageCallbacks()).BuildTemplateGallery();

            gallery.Sections.SelectMany(section => section.Tiles).Single(tile => tile.Id == template.Id).Invoke();

            window.Editor.Document.DefaultRun.Should().Be(expected.DefaultRun);
            window.Editor.Document.DefaultParagraph.Should().Be(expected.DefaultParagraph);
            window.Editor.PlainText.Should().Be(expected.PlainText);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    private MainWindow CreateWindow(IReadOnlyList<string>? arguments = null) => new(
        arguments ?? [], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
        promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
        suppressStartupRecoveryOffer: true);

    private Task SaveNativeBlank(string path) => OnUiThread(async () =>
    {
        var window = CreateWindow();
        try
        {
            (await window.NewDocumentAsyncForTests()).Should().BeTrue();
            (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
        }
        finally { window.Close(); }
    });

    private static TextDocument CustomDocument()
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = new RunFormatting { FontFamily = "Arial", FontSizePt = 14 };
        document.DefaultParagraph = ParagraphFormatting.Default with { LineSpacing = 2, LineSpacingIsSet = true };
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Source content"));
        return document;
    }

    private static void AssertNativePolicy(TextDocument document)
    {
        document.DefaultRun.FontFamily.Should().Be("Aptos");
        document.DefaultRun.FontSizePt.Should().Be(12);
        document.DefaultParagraph.LineSpacing.Should().Be(278 / 240d);
        document.DefaultParagraph.LineSpacingIsSet.Should().BeTrue();
        document.DefaultParagraph.SpaceAfterPt.Should().Be(8);
        document.DefaultParagraph.SpaceAfterIsSet.Should().BeTrue();
        document.DefaultParagraph.SpaceBeforePt.Should().Be(0);
        document.DefaultParagraph.SpaceBeforeIsSet.Should().BeFalse();
        document.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        document.UseWordApplicationDefaultRunFormatting.Should().BeFalse();
        document.Styles["Normal"].IsDefault.Should().BeTrue();
        var paragraph = document.Paragraphs.Single();
        paragraph.Formatting.LineSpacingIsSet.Should().BeFalse();
        paragraph.Formatting.SpaceAfterIsSet.Should().BeFalse();
        var effective = DocumentParagraphFormattingResolver.Resolve(document, paragraph);
        effective.LineSpacing.Should().Be(278 / 240d);
        effective.SpaceAfterPt.Should().Be(8);
    }

    private static async Task OnUiThread(Func<Task> action) => await Session.Dispatch(async () =>
    {
        await action();
        return true;
    }, CancellationToken.None);

    public void Dispose() => _temporaryDirectory.Dispose();
}
