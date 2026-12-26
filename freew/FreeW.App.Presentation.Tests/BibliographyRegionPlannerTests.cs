using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.Tests;

public sealed class BibliographyRegionPlannerTests
{
    [Fact]
    public void NativeRefreshPlans_PreserveSourceSelectionAndSkipUnsupportedFields()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source { Tag = "A", Author = "Adams", Title = "First" });
        document.Sources.Add(new Source { Tag = "B", Author = "Brown", Title = "Second" });
        var selected = new ComplexField(@" BIBLIOGRAPHY \m B ");
        var unsupported = new ComplexField(@" BIBLIOGRAPHY \m Missing ");
        document.Blocks.Add(new Paragraph("Selected")
            { SpanningFieldStart = selected, SpanningFieldOwner = selected, EndsSpanningField = true });
        document.Blocks.Add(new Paragraph("Keep")
            { SpanningFieldStart = unsupported, SpanningFieldOwner = unsupported, EndsSpanningField = true });

        var plan = BibliographyRegionPlanner.BuildNativeRefreshPlans(document).Should().ContainSingle().Which;
        plan.DeleteIndicesDescending.Should().Equal(0);
        plan.Paragraphs.Should().ContainSingle().Which.PlainText.Should().Contain("Brown").And.NotContain("Adams");
        plan.Paragraphs[0].SpanningFieldStart.Should().BeSameAs(selected);
    }

    [Fact]
    public void GeneratedRefresh_PreservesEditedFieldSwitchesAndDoesNotReplaceLockedFields()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source { Tag = "A", Author = "Adams", Title = "First" });
        document.Sources.Add(new Source { Tag = "B", Author = "Brown", Title = "Second" });
        var owner = new ComplexField(@" BIBLIOGRAPHY \m B ");
        document.Blocks.Add(new Paragraph("References") { StyleId = Citations.HeadingStyleId });
        var entry = new Paragraph("Old")
        {
            StyleId = Citations.EntryStyleId, SpanningFieldStart = owner,
            SpanningFieldOwner = owner, EndsSpanningField = true
        };
        document.Blocks.Add(entry);

        var plan = BibliographyRegionPlanner.BuildRefreshPlan(document);
        plan.Paragraphs[1].PlainText.Should().Contain("Brown").And.NotContain("Adams");
        plan.Paragraphs[1].SpanningFieldStart.Should().BeSameAs(owner);

        var locked = owner.WithLock(true);
        entry.SpanningFieldOwner = locked;
        var unchanged = BibliographyRegionPlanner.BuildRefreshPlan(document);
        unchanged.DeleteIndicesDescending.Should().BeEmpty();
        unchanged.Paragraphs.Should().BeEmpty();
    }

    [Fact]
    public void NativeRefreshPlans_RespectFieldOwnershipAndKeepInstructionsAndStyles()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Title = "Work", Year = "2024" });
        var first = new ComplexField(@" BIBLIOGRAPHY \l 2057 ");
        var second = new ComplexField(@" BIBLIOGRAPHY \l 1033 ");
        var locked = new ComplexField(@" BIBLIOGRAPHY ").WithLock(true);
        document.Blocks.Add(new Paragraph("Heading"));
        document.Blocks.Add(new Paragraph("Old entry")
            { StyleId = "ImportedEntry", SpanningFieldStart = first, SpanningFieldOwner = first });
        document.Blocks.Add(new Paragraph("Unrelated"));
        document.Blocks.Add(new Paragraph("More")
            { SpanningFieldOwner = first, EndsSpanningField = true });
        document.Blocks.Add(new Paragraph("Other")
            { SpanningFieldStart = second, SpanningFieldOwner = second, EndsSpanningField = true });
        document.Blocks.Add(new Paragraph("Locked")
            { SpanningFieldStart = locked, SpanningFieldOwner = locked, EndsSpanningField = true });

        var plans = BibliographyRegionPlanner.BuildNativeRefreshPlans(document);

        plans.Should().HaveCount(2);
        plans[0].DeleteIndicesDescending.Should().Equal(4);
        plans[1].DeleteIndicesDescending.Should().Equal(3, 1);
        var entry = plans[1].Paragraphs.Single();
        entry.StyleId.Should().Be("ImportedEntry");
        entry.SpanningFieldStart.Should().BeSameAs(first);
        entry.SpanningFieldOwner!.Instruction.Should().Be(first.Instruction);
        entry.EndsSpanningField.Should().BeTrue();
        entry.PlainText.Should().Contain("Smith");
    }

    [Fact]
    public void BuildInsertPlan_ClampsInsertIndexAndBuildsStyledBibliography()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Title = "A Work", Year = "2024" });

        var plan = BibliographyRegionPlanner.BuildInsertPlan(document, insertAt: 99);

        plan.DeleteIndicesDescending.Should().BeEmpty();
        plan.InsertIndex.Should().Be(1);
        plan.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal("References", "Smith. (2024). A Work.");
        document.Styles.Should().ContainKey(Citations.EntryStyleId);
    }

    [Fact]
    public void BuildInsertPlan_UsesSharedBibliographyRoleFormatting()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source
        {
            Type = SourceType.BookSection,
            Author = "Lee, S.",
            Title = "Citation Tools",
            BookTitle = "The Word Processor Handbook",
            Year = "2025",
            Editors =
            [
                SourceAuthorPerson.Create("Helen", string.Empty, "Ortiz")
            ],
            Translators =
            [
                SourceAuthorPerson.Create("Marco", string.Empty, "Silva")
            ]
        });

        var plan = BibliographyRegionPlanner.BuildInsertPlan(document, insertAt: 0);

        plan.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal(
                "References",
                "Lee, S. (2025). Citation Tools. The Word Processor Handbook, " +
                "Ed. Helen Ortiz, Trans. Marco Silva.");
    }

    [Fact]
    public void BuildInsertPlan_MarksGeneratedOutputAsSharedBibliographyBlockControl()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Sources.Add(new Source { Tag = "Sm24", Author = "Smith", Title = "A Work", Year = "2024" });

        var plan = BibliographyRegionPlanner.BuildInsertPlan(document, insertAt: 0);

        plan.BlockContentControl.Should().NotBeNull();
        plan.BlockContentControl!.Kind.Should().Be(BlockContentControlKind.Bibliography);
        plan.BlockContentControl.DocPartGallery.Should().Be(BlockContentControl.BibliographyGallery);
        plan.BlockContentControl.DocPartUnique.Should().BeTrue();
        plan.Paragraphs.Should().HaveCount(2);
        plan.Paragraphs.Should().OnlyContain(paragraph =>
            ReferenceEquals(paragraph.BlockContentControl, plan.BlockContentControl));
        plan.Paragraphs[0].SpanningFieldOwner.Should().BeNull();
        plan.Paragraphs[1].SpanningFieldStart!.Instruction.Should().Be(Citations.NativeFieldInstruction);
        plan.Paragraphs[1].SpanningFieldOwner.Should().BeSameAs(plan.Paragraphs[1].SpanningFieldStart);
        plan.Paragraphs[1].EndsSpanningField.Should().BeTrue();
    }

    [Fact]
    public void BuildRefreshPlan_WithExistingRegion_ReusesFirstPositionAndDeletesDescending()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Before"));
        document.Blocks.AddRange(Citations.BuildBibliography(document, CitationStyle.Apa));
        document.Blocks.Add(new Paragraph("After"));
        document.Sources.Add(new Source { Tag = "Do24", Author = "Doe", Title = "New Work", Year = "2024" });

        var plan = BibliographyRegionPlanner.BuildRefreshPlan(document);

        plan.DeleteIndicesDescending.Should().Equal(2, 1);
        plan.InsertIndex.Should().Be(1);
        plan.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal("References", "Doe. (2024). New Work.");
    }

    [Fact]
    public void BuildRefreshPlan_NumericStyleRefreshesReferenceListFromCurrentSourceOrder()
    {
        var ada = new Source { Tag = "Ada1843", Author = "Ada Lovelace", Title = "Notes", Year = "1843" };
        var turing = new Source { Tag = "Tur1936", Author = "Alan Turing", Title = "Computable Numbers", Year = "1936" };
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.BibliographyStyle = CitationStyle.Ieee;
        document.Sources.Add(ada);
        document.Sources.Add(turing);
        document.Blocks.AddRange(Citations.BuildBibliography(document, document.BibliographyStyle));

        document.Sources.Clear();
        document.Sources.Add(turing);
        document.Sources.Add(ada);

        var plan = BibliographyRegionPlanner.BuildRefreshPlan(document);

        plan.DeleteIndicesDescending.Should().Equal(2, 1, 0);
        plan.InsertIndex.Should().Be(0);
        plan.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal(
                "References",
                "[1] Alan Turing, \"Computable Numbers,\" 1936.",
                "[2] Ada Lovelace, \"Notes,\" 1843.");
    }
}
