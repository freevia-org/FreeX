namespace FreeW.Core.Model.Tests;

public sealed class CitationStyleCommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyCitationStyle_PreservesGeneratedBibliographyFieldSelectionAndLock(bool locked)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source { Tag = "A", Author = "Adams", Title = "First" });
        document.Sources.Add(new Source { Tag = "B", Author = "Brown", Title = "Second" });
        var field = new ComplexField(@" BIBLIOGRAPHY \m B ").WithLock(locked);
        var heading = new Paragraph("Bibliography") { StyleId = Citations.HeadingStyleId };
        var entry = new Paragraph("old entry")
        {
            StyleId = Citations.EntryStyleId, SpanningFieldOwner = field,
            SpanningFieldStart = field, EndsSpanningField = true
        };
        document.Blocks.Add(heading);
        document.Blocks.Add(entry);
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new ApplyCitationStyleCommand(CitationStyle.Ieee));
        var current = document.Blocks.OfType<Paragraph>().Single(p => p.StyleId == Citations.EntryStyleId);
        if (locked)
            current.Should().BeSameAs(entry);
        else
        {
            current.PlainText.Should().Contain("[2]").And.Contain("Brown").And.NotContain("Adams");
            current.SpanningFieldOwner.Should().BeSameAs(field);
            current.SpanningFieldStart.Should().BeSameAs(field);
        }

        bus.Undo().Should().BeTrue();
        document.Blocks.Should().Equal(heading, entry);
        bus.Redo().Should().BeTrue();
        document.Blocks.OfType<Paragraph>().Single(p => p.StyleId == Citations.EntryStyleId)
            .SpanningFieldOwner.Should().BeSameAs(field);
    }

    [Fact]
    public void ApplyCitationStyle_RefreshesNativeBibliographyFieldsAndRestoresThemOnUndo()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "A", Author = "Adams", Title = "First", Year = "2020" });
        document.Sources.Add(new Source { Tag = "B", Author = "Brown", Title = "Second", Year = "2024" });
        var bibliography = Run.ComplexFieldRun(@" BIBLIOGRAPHY \m B ", "old bibliography");
        var locked = Run.ComplexFieldRun(" BIBLIOGRAPHY ", "locked bibliography");
        locked.ComplexField = locked.ComplexField!.WithLock(true);
        var unsupported = Run.ComplexFieldRun(@" BIBLIOGRAPHY \m Missing ", "cached bibliography");
        document.Blocks.Add(new Paragraph { Runs = { bibliography, locked, unsupported } });
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new ApplyCitationStyleCommand(CitationStyle.Ieee));
        bibliography.Text.Should().Contain("[2]").And.Contain("Brown").And.NotContain("Adams");
        locked.Text.Should().Be("locked bibliography");
        unsupported.Text.Should().Be("cached bibliography");
        var updated = bibliography.Text;

        bus.Undo().Should().BeTrue();
        bibliography.Text.Should().Be("old bibliography");
        bus.Redo().Should().BeTrue();
        bibliography.Text.Should().Be(updated);
    }

    [Fact]
    public void ApplyCitationStyle_RefreshesNotesAndCommentRepliesWithoutUnlockingFields()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        var foot = Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)");
        var end = Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)");
        var replyRun = Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)");
        var locked = Run.ComplexFieldRun(" CITATION Sm24 ", "locked");
        locked.ComplexField = locked.ComplexField!.WithLock(true);
        document.Footnotes[1] = new Footnote(1);
        document.Footnotes[1].Content.Add(new Paragraph { Runs = { foot, locked } });
        document.Endnotes[2] = new Endnote(2);
        document.Endnotes[2].Content.Add(new Paragraph { Runs = { end } });
        var comment = new Comment(3);
        comment.AddReply(4, "");
        comment.Replies[0].Content.Clear();
        comment.Replies[0].Content.Add(new Paragraph { Runs = { replyRun } });
        document.Comments[3] = comment;
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new ApplyCitationStyleCommand(CitationStyle.Ieee));
        new[] { foot.Text, end.Text, replyRun.Text }.Should().Equal("[1]", "[1]", "[1]");
        locked.Text.Should().Be("locked");
        bus.Undo().Should().BeTrue();
        new[] { foot.Text, end.Text, replyRun.Text }.Should().Equal("(Smith, 2024)", "(Smith, 2024)", "(Smith, 2024)");
        bus.Redo().Should().BeTrue();
        new[] { foot.Text, end.Text, replyRun.Text }.Should().Equal("[1]", "[1]", "[1]");
        locked.Text.Should().Be("locked");
    }

    [Fact]
    public void RefreshCitation_SourceLocaleOverridesFieldLocalePerSource()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "De", Author = "Muller", Year = "2024", LocaleId = "1031" });
        document.Sources.Add(new Source { Tag = "En", Author = "Smith", Year = "2023", LocaleId = "1033" });
        document.Sources.Add(new Source { Tag = "Default", Author = "Jones", Year = "2022" });
        var field = new ComplexField(@" CITATION \l 2055 De \p 12-14 \v 3 \m En \p 7 \m Default \p 9 ");
        Citations.ResolveCitationField(document, field, "cached")
            .Should().Be("(Muller, 2024, Bd. 3, S. 12-14; Smith, 2023, p. 7; Jones, 2022, S. 9)");

        var englishField = new ComplexField(@" CITATION De \p 4 \l 1033 ");
        Citations.ResolveCitationField(document, englishField, "cached")
            .Should().Be("(Muller, 2024, S. 4)");
    }

    [Fact]
    public void RefreshCitation_InvalidLocalePreservesCachedResult()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Work", Author = "Smith", Year = "2024" });
        Citations.ResolveCitationField(document, new ComplexField(@" CITATION Work \l invalid \p 4 "), "cached")
            .Should().Be("cached");
    }

    [Fact]
    public void RefreshCitation_ResolvesVolumeForEachSource()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        document.Sources.Add(new Source { Tag = "Jo23", Author = "Jones", Year = "2023" });
        var field = new ComplexField(@" CITATION Sm24 \v3 \p 12 \m Jo23 \v ""IV"" ");
        Citations.ResolveCitationField(document, field, "cached")
            .Should().Be("(Smith, 2024, vol. 3, p. 12; Jones, 2023, vol. IV)");
    }

    [Fact]
    public void RefreshCitation_ResolvesMultipleSourcesAndPerSourceAffixes()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        document.Sources.Add(new Source { Tag = "Jo23", Author = "Jones", Year = "2023" });
        var run = Run.ComplexFieldRun(" CITATION \\l 1033 Sm24 \\f \"see \" \\m Jo23 \\s \", p. 4\" \\* MERGEFORMAT ", "old");

        Citations.ResolveCitationField(document, run.ComplexField!, run.Text)
            .Should().Be("(see Smith, 2024; Jones, 2023, p. 4)");
    }

    [Theory]
    [InlineData(" CITATION Sm24 \\m Missing ")]
    [InlineData(" CITATION Sm24 \\z ")]
    [InlineData(" CITATION Sm24 \\f ")]
    public void RefreshCitation_UnsupportedOrMissingInformationRetainsCachedText(string instruction)
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        var run = Run.ComplexFieldRun(instruction, "original citation");

        Citations.ResolveCitationField(document, run.ComplexField!, run.Text).Should().Be("original citation");
    }

    [Theory]
    [InlineData(" CITATION Sm24 \\n ", "(2024)")]
    [InlineData(" CITATION Sm24 \\y ", "(Smith)")]
    [InlineData(" CITATION Sm24 \\p \"12-14\" ", "(Smith, 2024, pp. 12-14)")]
    [InlineData(" CITATION Sm24 \\n \\p 12 \\m Jo23 \\y ", "(2024, p. 12; Jones)")]
    public void RefreshCitation_ResolvesPerSourceSuppressionAndPages(string instruction, string expected)
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        document.Sources.Add(new Source { Tag = "Jo23", Author = "Jones", Year = "2023" });
        var field = new ComplexField(instruction);
        Citations.ResolveCitationField(document, field, "cached").Should().Be(expected);
    }

    [Fact]
    public void RefreshCitation_TitleSuppressionAndMlaLocatorsRespectStyle()
    {
        var document = TextDocument.CreateEmpty();
        document.Sources.Add(new Source { Tag = "Work", Title = "A Work", Year = "2024" });
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Year = "2024" });
        Citations.ResolveCitationField(document, new ComplexField(" CITATION Work \\t "), "cached")
            .Should().Be("(2024)");
        document.BibliographyStyle = CitationStyle.Mla;
        Citations.ResolveCitationField(document, new ComplexField(" CITATION Sm24 \\p 12 "), "cached")
            .Should().Be("(Smith 12)");
    }

    [Fact]
    public void ApplyCitationStyle_RefreshesCitationStoriesAndExistingBibliography_WithUndoRedo()
    {
        var source = new Source
        {
            Tag = "Sm24",
            Author = "Smith",
            Title = "A Work",
            Year = "2024",
            Publisher = "Press"
        };
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(source);
        var bodyCitation = Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)");
        document.Blocks.Add(new Paragraph { Runs = { bodyCitation } });
        var headerCitation = Run.ComplexFieldRun(" CITATION Sm24 ", "(Smith, 2024)");
        document.Header = new HeaderFooter { Paragraphs = { new Paragraph { Runs = { headerCitation } } } };
        var bibliographyControl = BlockContentControl.BibliographyRegion();
        foreach (var paragraph in Citations.BuildBibliography(document, CitationStyle.Apa))
        {
            paragraph.BlockContentControl = bibliographyControl;
            document.Blocks.Add(paragraph);
        }
        var originalBibliography = document.Blocks.Where(Citations.IsBibliographyParagraph).ToArray();
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new ApplyCitationStyleCommand(CitationStyle.Ieee));

        document.BibliographyStyle.Should().Be(CitationStyle.Ieee);
        bodyCitation.Text.Should().Be("[1]");
        headerCitation.Text.Should().Be("[1]");
        document.Blocks.Where(Citations.IsBibliographyParagraph)
            .Select(block => ((Paragraph)block).PlainText)
            .Should().Equal("References", "[1] Smith, \"A Work,\" Press, 2024.");

        bus.Undo().Should().BeTrue();

        document.BibliographyStyle.Should().Be(CitationStyle.Apa);
        bodyCitation.Text.Should().Be("(Smith, 2024)");
        headerCitation.Text.Should().Be("(Smith, 2024)");
        document.Blocks.Where(Citations.IsBibliographyParagraph)
            .Should().Equal(originalBibliography);

        bus.Redo().Should().BeTrue();
        document.BibliographyStyle.Should().Be(CitationStyle.Ieee);
        bodyCitation.Text.Should().Be("[1]");
        headerCitation.Text.Should().Be("[1]");
    }

    [Fact]
    public void ApplyCitationStyle_RefreshesIndependentBibliographyFieldsWithoutChangingLockedOrInterveningBlocks()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source { Tag = "A", Author = "Smith", Title = "Alpha", Year = "2024" });
        document.Sources.Add(new Source { Tag = "B", Author = "Jones", Title = "Beta", Year = "2023" });

        void AddField(ComplexField owner)
        {
            Citations.TryBuildBibliographyField(document, owner, out var paragraphs, CitationStyle.Apa)
                .Should().BeTrue();
            var control = BlockContentControl.BibliographyRegion();
            foreach (var paragraph in paragraphs)
            {
                if (paragraph.SpanningFieldOwner is not null)
                    paragraph.SpanningFieldOwner = owner;
                if (paragraph.SpanningFieldStart is not null)
                    paragraph.SpanningFieldStart = owner;
                paragraph.BlockContentControl = control;
                document.Blocks.Add(paragraph);
            }
        }

        var first = new ComplexField(@" BIBLIOGRAPHY \m A ");
        var second = new ComplexField(@" BIBLIOGRAPHY \m B ");
        AddField(first);
        var separator = new Paragraph("Unrelated text");
        document.Blocks.Add(separator);
        AddField(second);
        var locked = new ComplexField(@" BIBLIOGRAPHY \m A ").WithLock(true);
        var lockedParagraph = new Paragraph("Frozen") { SpanningFieldOwner = locked };
        document.Blocks.Add(lockedParagraph);
        var original = document.Blocks.ToArray();
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new ApplyCitationStyleCommand(CitationStyle.Ieee));

        var firstEntry = document.Blocks.OfType<Paragraph>().Single(p => ReferenceEquals(p.SpanningFieldOwner, first));
        var secondEntry = document.Blocks.OfType<Paragraph>().Single(p => ReferenceEquals(p.SpanningFieldOwner, second));
        firstEntry.PlainText.Should().Contain("[1]").And.Contain("Alpha").And.NotContain("Beta");
        secondEntry.PlainText.Should().Contain("[2]").And.Contain("Beta").And.NotContain("Alpha");
        document.Blocks.Should().Contain(separator).And.Contain(lockedParagraph);
        lockedParagraph.PlainText.Should().Be("Frozen");
        bus.Undo().Should().BeTrue();
        document.Blocks.Should().Equal(original);
        bus.Redo().Should().BeTrue();
        document.Blocks.OfType<Paragraph>().Single(p => ReferenceEquals(p.SpanningFieldOwner, second))
            .PlainText.Should().Contain("[2]");
    }

    [Fact]
    public void ApplyCitationStyle_DoesNotInsertMissingBibliography()
    {
        var document = TextDocument.CreateEmpty();
        var bus = new DocumentCommandBus(new TestContext(document));

        bus.Execute(new ApplyCitationStyleCommand(CitationStyle.Mla));

        document.BibliographyStyle.Should().Be(CitationStyle.Mla);
        document.Blocks.Any(Citations.IsBibliographyParagraph).Should().BeFalse();
    }

    private sealed class TestContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
}
