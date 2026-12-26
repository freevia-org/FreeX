using System.Linq;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class CitationOptionsEditingTests
{
    [StaFact]
    public void EditCitation_UpdatesAndRestoresFieldThroughUndo()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        doc.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)") } });
        var view = new DocumentView();
        view.LoadModel(doc);
        var field = view.Model.Blocks.OfType<Paragraph>().Single().Runs.Single().ComplexField!;
        view.ApplyCitationOptions(field, [new CitationFieldOptions("Sm24", Pages: "12", SuppressAuthor: true)]);
        view.Model.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("(2024, p. 12)");
        view.Undo();
        view.Model.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("(Smith, 2024)");
        view.Redo();
        view.Model.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("(2024, p. 12)");
    }
}
