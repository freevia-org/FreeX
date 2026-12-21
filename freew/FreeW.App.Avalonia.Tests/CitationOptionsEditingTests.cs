using System.Threading;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CitationOptionsEditingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task EditCitation_UpdatesResultAndIsOneUndoableEdit()
    {
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
            doc.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)") } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var field = view.Document.Blocks.OfType<Paragraph>().Single().Runs.Single().ComplexField!;
            view.ApplyCitationOptions(field, [new CitationFieldOptions("Sm24", Pages: "12", SuppressAuthor: true)]);
            view.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("(2024, p. 12)");
            view.InsertText("after");
            view.Undo();
            view.Undo();
            view.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("(Smith, 2024)");
            view.Redo();
            view.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("(2024, p. 12)");
        }, CancellationToken.None);
    }
}
