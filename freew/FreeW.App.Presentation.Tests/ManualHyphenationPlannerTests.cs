using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Presentation.Tests;

public class ManualHyphenationPlannerTests
{
    [Fact]
    public void Session_UsesLanguageOfFirstWordCharacterAndInjectedBreaks()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph { Runs =
        {
            new Run(" ", new RunFormatting { LanguageTag = "en-US" }),
            new Run("Silben", new RunFormatting { LanguageTag = "de-DE" }),
            new Run("trennung")
        } });
        var calls = new List<(string, string?)>();
        var session = ManualHyphenationPlanner.CreateSession(document, (word, language) =>
        {
            calls.Add((word, language));
            return [6];
        });

        calls.Should().ContainSingle().Which.Should().Be(("Silbentrennung", "de-DE"));
        session.Current!.Options.Should().ContainSingle(option => option.DisplayText == "Silben-trennung");
    }

    [Fact]
    public void Session_ReviewsBodyAndTableWordsInOrderWithoutMutatingUntilApplied()
    {
        var document = new TextDocument();
        var bodyRun = new Run("rabbit");
        document.Blocks.Add(new Paragraph { Runs = { bodyRun } });
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Clear();
        var tableRun = new Run("hyphenation");
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(tableRun);
        document.Blocks.Add(table);

        var session = ManualHyphenationPlanner.CreateSession(document);

        session.CandidateCount.Should().Be(2);
        session.Current!.Word.Should().Be("rabbit");
        session.Current.Options.Should().ContainSingle(option => option.DisplayText == "rab-bit");
        session.Accept(3);
        session.Current!.Word.Should().Be("hyphenation");
        session.Skip();
        session.IsComplete.Should().BeTrue();
        session.AcceptedCount.Should().Be(1);
        bodyRun.Text.Should().Be("rabbit");
        tableRun.Text.Should().Be("hyphenation");

        new ApplyManualHyphenationCommand(session.Edits).Apply(new Context(document));
        bodyRun.Text.Should().Be("rab" + Hyphenator.SoftHyphen + "bit");
        tableRun.Text.Should().Be("hyphenation");
    }

    [Fact]
    public void Session_HonorsCapsSuppressionParagraphSuppressionAndExistingManualHyphens()
    {
        var document = new TextDocument();
        document.Page.DoNotHyphenateCaps = true;
        document.Blocks.Add(new Paragraph("HYPHENATION rabbit"));
        document.Blocks.Add(new Paragraph("hyphenation")
        {
            Formatting = ParagraphFormatting.Default with { SuppressAutoHyphens = true }
        });
        document.Blocks.Add(new Paragraph("rab" + Hyphenator.SoftHyphen + "bit"));

        var session = ManualHyphenationPlanner.CreateSession(document);

        session.CandidateCount.Should().Be(1);
        session.Current!.Word.Should().Be("rabbit");
    }

    [Fact]
    public void Accept_RejectsBreakPointNotProposedForCurrentWord()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("rabbit"));
        var session = ManualHyphenationPlanner.CreateSession(document);

        var act = () => session.Accept(1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Session_ReviewsAWordSplitAcrossFormattingRuns()
    {
        var document = new TextDocument();
        var first = new Run("rab");
        var second = new Run("bit");
        document.Blocks.Add(new Paragraph { Runs = { first, second } });
        var session = ManualHyphenationPlanner.CreateSession(document);

        session.CandidateCount.Should().Be(1);
        session.Current!.Word.Should().Be("rabbit");
        session.Accept(3);
        new ApplyManualHyphenationCommand(session.Edits).Apply(new Context(document));

        first.Text.Should().Be("rab" + Hyphenator.SoftHyphen);
        second.Text.Should().Be("bit");
    }

    [Fact]
    public void Session_ReviewsDistinctSectionHeaderFooterStoriesAfterTheBody()
    {
        var document = new TextDocument();
        var firstSectionHeader = new HeaderFooter("characterization");
        document.Blocks.Add(new Paragraph("the")
        {
            SectionBreak = new Section(new PageSettings())
            {
                HeadersFooters = new SectionHeadersFooters
                {
                    Header = firstSectionHeader,
                    EvenHeader = firstSectionHeader
                }
            }
        });
        document.Header = new HeaderFooter("rabbit");
        document.FirstFooter = new HeaderFooter("hyphenation");

        var session = ManualHyphenationPlanner.CreateSession(document);

        session.CandidateCount.Should().Be(3);
        session.Current!.Word.Should().Be("characterization");
        session.Accept(session.Current.Options[0].BreakPoint);
        session.Current!.Word.Should().Be("rabbit");
        session.Skip();
        session.Current!.Word.Should().Be("hyphenation");
        session.Skip();

        new ApplyManualHyphenationCommand(session.Edits).Apply(new Context(document));
        firstSectionHeader.PlainText.Should().Contain(Hyphenator.SoftHyphen.ToString());
        document.Header.PlainText.Should().Be("rabbit");
        document.FirstFooter.PlainText.Should().Be("hyphenation");
    }

    [Fact]
    public void Session_ReviewsFootnotesAndEndnotesInStableStoryOrder()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("the"));
        document.Footnotes[2] = new Footnote(2, "rabbit");
        document.Footnotes[1] = new Footnote(1, "characterization");
        document.Footnotes[-1] = new Footnote(-1, "hyphenation");
        document.Endnotes[1] = new Endnote(1, "hyphenation");

        var session = ManualHyphenationPlanner.CreateSession(document);

        session.CandidateCount.Should().Be(3);
        session.Current!.Word.Should().Be("characterization");
        session.Accept(session.Current.Options[0].BreakPoint);
        session.Current!.Word.Should().Be("rabbit");
        session.Skip();
        session.Current!.Word.Should().Be("hyphenation");
        session.Skip();

        new ApplyManualHyphenationCommand(session.Edits).Apply(new Context(document));
        document.Footnotes[1].PlainText.Should().Contain(Hyphenator.SoftHyphen.ToString());
        document.Footnotes[2].PlainText.Should().Be("rabbit");
        document.Footnotes[-1].PlainText.Should().Be("hyphenation");
        document.Endnotes[1].PlainText.Should().Be("hyphenation");
    }

    [Fact]
    public void Session_ReviewsTextInsideShapesAndNestedDrawingGroups()
    {
        var document = new TextDocument();
        var body = new Paragraph();
        var inlineShape = Shape.TextBoxWith("rabbit", 120, 40);
        body.Runs.Add(Run.FromShape(inlineShape));
        var nestedTextBox = Shape.TextBoxWith("hyphenation", 120, 40);
        var nestedGroup = new DrawingGroup();
        nestedGroup.Children.Add(nestedTextBox);
        var group = new DrawingGroup();
        group.Children.Add(nestedGroup);
        group.Children.Add(inlineShape);
        body.Runs.Add(Run.FromDrawingGroup(group));
        document.Blocks.Add(body);

        var session = ManualHyphenationPlanner.CreateSession(document);

        session.CandidateCount.Should().Be(2);
        session.Current!.Word.Should().Be("rabbit");
        session.Skip();
        session.Current!.Word.Should().Be("hyphenation");
        session.Accept(session.Current.Options[0].BreakPoint);

        new ApplyManualHyphenationCommand(session.Edits).Apply(new Context(document));
        inlineShape.TextParagraphs.Single().PlainText.Should().Be("rabbit");
        nestedTextBox.TextParagraphs.Single().PlainText.Should().Contain(Hyphenator.SoftHyphen.ToString());
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
}
