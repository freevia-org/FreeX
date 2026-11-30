using Avalonia.Headless;
using Free.Shared.AppServices;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Documents;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NewDocumentTypingFormattingTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private readonly TestTemporaryDirectory _temporaryDirectory = new("FreeW.NewTyping-");

    [Fact]
    public async Task New_typed_text_inherits_native_font_before_and_after_save()
    {
        var path = Path.Combine(_temporaryDirectory.Path, "Native Typed.docx");
        await OnUiThread(async () =>
        {
            var window = CreateWindow();
            try
            {
                (await window.NewDocumentAsyncForTests()).Should().BeTrue();
                window.Editor.InsertText("Native typed text");
                AssertEffectiveFont(window.Editor.Document, "Aptos", 12);
                (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
            }
            finally { window.Close(); }
        });

        AssertEffectiveFont(DocxReader.Read(path), "Aptos", 12);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task New_discards_the_previous_documents_pending_font(bool changeFamily) => OnUiThread(async () =>
    {
        var window = CreateWindow();
        try
        {
            SetPendingFont(window.Editor, changeFamily);

            (await window.NewDocumentAsyncForTests()).Should().BeTrue();
            window.Editor.InsertText("Native typed text");

            AssertEffectiveFont(window.Editor.Document, "Aptos", 12);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Loading_another_document_discards_pending_font_and_uses_its_source_defaults(bool changeFamily) => OnUiThread(() =>
    {
        var editor = new Editing.DocumentView();
        editor.LoadDocument(FreeWNewBlankDocumentFactory.Create());
        SetPendingFont(editor, changeFamily);
        var source = TextDocument.CreateEmpty();
        source.DefaultRun = new RunFormatting { FontFamily = "Arial", FontSizePt = 14 };

        editor.LoadDocument(source);
        editor.InsertText("Source typed text");

        AssertEffectiveFont(source, "Arial", 14);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Pending_font_still_applies_to_typing_in_the_same_document(bool changeFamily) => OnUiThread(() =>
    {
        var editor = new Editing.DocumentView();
        editor.LoadDocument(FreeWNewBlankDocumentFactory.Create());
        SetPendingFont(editor, changeFamily);

        editor.InsertText("Formatted text");

        AssertEffectiveFont(editor.Document, changeFamily ? "Courier New" : "Aptos", changeFamily ? 12 : 24);
        return Task.CompletedTask;
    });

    private static void SetPendingFont(Editing.DocumentView editor, bool changeFamily)
    {
        if (changeFamily)
            editor.SetSelectionFontFamily("Courier New");
        else
            editor.SetSelectionFontSize(24);
    }

    private static void AssertEffectiveFont(TextDocument document, string family, double points)
    {
        var paragraph = document.Paragraphs.Single();
        paragraph.Runs.Where(run => run.Text.Length != 0).Should().NotBeEmpty();
        foreach (var run in paragraph.Runs.Where(run => run.Text.Length != 0))
        {
            var effective = DocumentRunFormattingResolver.Resolve(document, paragraph, run);
            effective.FontFamily.Should().Be(family);
            effective.FontSizePt.Should().Be(points);
        }
    }

    private static MainWindow CreateWindow() => new(
        [], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
        promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
        suppressStartupRecoveryOffer: true);

    private static async Task OnUiThread(Func<Task> action) => await Session.Dispatch(async () =>
    {
        await action();
        return true;
    }, CancellationToken.None);

    public void Dispose() => _temporaryDirectory.Dispose();
}
