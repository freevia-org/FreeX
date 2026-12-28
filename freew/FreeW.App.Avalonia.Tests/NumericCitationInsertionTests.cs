using System.Linq;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NumericCitationInsertionTests
{
    [Fact]
    public void InsertCitationBeforeExisting_RenumbersAsOneUndoableEdit()
    {
        var a = new Source { Tag = "A", Author = "Adams" };
        var b = new Source { Tag = "B", Author = "Brown" };
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.BibliographyStyle = CitationStyle.Ieee;
        doc.Sources.AddRange([a, b]);
        doc.Blocks.Add(new Paragraph("See "));
        doc.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" CITATION A ", "[1]") } });
        doc.Blocks.AddRange(Citations.BuildBibliography(doc, CitationStyle.Ieee));
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.MoveCaretToBlockForTest(0, 0);
        view.InsertCitation(b);
        string[] Results() => view.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs)
            .Where(r => r.ComplexField?.Keyword == "CITATION").Select(r => r.Text).ToArray();
        Results().Should().Equal("[1]", "[2]");
        string[] Entries() => view.Document.Blocks.Where(Citations.IsBibliographyParagraph).Cast<Paragraph>()
            .Where(p => p.StyleId == Citations.EntryStyleId).Select(p => p.PlainText).ToArray();
        Entries()[0].Should().StartWith("[1] Brown");
        Entries()[1].Should().StartWith("[2] Adams");
        view.Undo();
        Results().Should().Equal("[1]");
        Entries()[0].Should().StartWith("[1] Adams");
        view.Redo();
        Results().Should().Equal("[1]", "[2]");
        Entries()[0].Should().StartWith("[1] Brown");
    }

    [Fact]
    public void InsertCitation_VancouverNumbersFirstCitationAsOne()
    {
        var first = new Source { Tag = "Ada1843", Author = "Ada Lovelace", Title = "Notes", Year = "1843" };
        var second = new Source { Tag = "Tur1936", Author = "Alan Turing", Title = "Computable Numbers", Year = "1936" };
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("See "));
        doc.BibliographyStyle = CitationStyle.Vancouver;
        doc.Sources.Add(first);
        doc.Sources.Add(second);

        var view = new DocumentView();
        view.LoadDocument(doc);
        view.InsertCitation(second);

        var text = view.Document.Blocks.OfType<Paragraph>().Single().PlainText;
        text.Should().Contain("[1]");
        text.Should().NotContain("[Turing]");
        view.Document.Blocks.OfType<Paragraph>().Single().Runs
            .Select(run => run.ComplexField?.Keyword)
            .Should().Contain("CITATION");
    }

    [Fact]
    public void UpdateFields_VancouverCitationFieldUsesCitationOrder()
    {
        var first = new Source { Tag = "Ada1843", Author = "Ada Lovelace", Title = "Notes", Year = "1843" };
        var second = new Source { Tag = "Tur1936", Author = "Alan Turing", Title = "Computable Numbers", Year = "1936" };
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" CITATION Tur1936 ", "[2]") } });
        doc.BibliographyStyle = CitationStyle.Vancouver;
        doc.Sources.Add(second);
        doc.Sources.Add(first);

        var view = new DocumentView();
        view.LoadDocument(doc);

        view.UpdateFields();

        view.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("[1]");
    }

    [Fact]
    public void UpdateFields_CitationLocatorsAndSuppressionSurviveRefresh()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        doc.Blocks.Add(new Paragraph
        {
            Runs = { Run.ComplexFieldRun(" CITATION Sm24 \\n \\p 12 ", "old") }
        });
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.UpdateFields();
        var run = view.Document.Blocks.OfType<Paragraph>().Single().Runs.Single();
        run.Text.Should().Be("(2024, p. 12)");
        run.ComplexField!.Instruction.Should().Be(" CITATION Sm24 \\n \\p 12 ");
    }

    [Fact]
    public void UpdateFields_CitationFieldAndBibliographyRefreshTogether()
    {
        var first = new Source { Tag = "Ada1843", Author = "Ada Lovelace", Title = "Notes", Year = "1843" };
        var second = new Source { Tag = "Tur1936", Author = "Alan Turing", Title = "Computable Numbers", Year = "1936" };
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" CITATION Tur1936 ", "[2]") } });
        doc.Blocks.Add(new Paragraph(Citations.HeadingText) { StyleId = Citations.HeadingStyleId });
        doc.Blocks.Add(new Paragraph("2. Old bibliography") { StyleId = Citations.EntryStyleId });
        doc.BibliographyStyle = CitationStyle.Vancouver;
        doc.Sources.Add(second);
        doc.Sources.Add(first);

        var view = new DocumentView();
        view.LoadDocument(doc);

        view.UpdateFields();

        var citationRun = view.Document.Blocks.OfType<Paragraph>()
            .SelectMany(paragraph => paragraph.Runs)
            .Single(run => run.ComplexField?.Keyword == "CITATION");
        citationRun.Text.Should().Be("[1]");

        view.Document.Blocks.Where(Citations.IsBibliographyParagraph)
            .Cast<Paragraph>()
            .Select(paragraph => paragraph.PlainText)
            .Should().Contain("1. Alan Turing. Computable Numbers. 1936.");
    }
}
