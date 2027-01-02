namespace FreeW.Core.Model.Tests;

public class CrossReferencesTests
{
    [Fact]
    public void RefParagraphNumber_ResolvesNestedTableParagraphRatherThanTableBlock()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.MultiLevelList.SetLevelText(1, "%2");
        Paragraph Item(int level) => new("item")
        {
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel, ListLevel = level }
        };
        doc.Blocks.Add(Item(0));
        var first = Item(1);
        var target = Item(1);
        target.BookmarkNames.Add("nested");
        var innerCell = new TableCell();
        innerCell.Paragraphs.Add(first);
        innerCell.Paragraphs.Add(target);
        var innerRow = new TableRow();
        innerRow.Cells.Add(innerCell);
        var inner = new Table();
        inner.Rows.Add(innerRow);
        var outerCell = new TableCell();
        outerCell.NestedTables.Add(inner);
        var outerRow = new TableRow();
        outerRow.Cells.Add(outerCell);
        var outer = new Table();
        outer.Rows.Add(outerRow);
        doc.Blocks.Add(outer);

        CrossReferences.ResolveField(doc,
            new(CrossRefFieldKind.Ref, "nested", CrossRefInsertAs.ParagraphNumber, false), "cached", 0)
            .Should().Be("2");
        CrossReferences.ResolveField(doc,
            new(CrossRefFieldKind.Ref, "nested", CrossRefInsertAs.HeadingNumber, false), "cached", 0)
            .Should().Be("1.2");
    }

    [Fact]
    public void ParagraphNumber_UsesTheTargetMultilevelDefinitionAndIgnoresOtherLists()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var first = new ImportedMultiLevelList([ListNumberFormat.Decimal, ListNumberFormat.Decimal], [null, null]);
        var second = new ImportedMultiLevelList([ListNumberFormat.Decimal, ListNumberFormat.Decimal], [null, null]);
        void Add(string text, ImportedMultiLevelList list, int level) => doc.Blocks.Add(new Paragraph(text)
        {
            Formatting = ParagraphFormatting.Default with
            {
                ListKind = ListKind.MultiLevel, ListLevel = level, ImportedMultiLevelList = list
            }
        });
        Add("First chapter", first, 0);
        Add("First section", first, 1);
        Add("Independent chapter", second, 0);
        Add("Independent section", second, 1);
        Add("Next section", first, 1);

        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem,
            new CrossRefTarget("Next section", null, 4), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("1.2");
        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem,
            new CrossRefTarget("Independent section", null, 3), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("1.1");
    }

    [Fact]
    public void ExplicitPageNumberAtBlock_UsesAuthoredBreaksAndAvoidsUnpaginatedGuesses()
    {
        var unpaginated = TextDocument.CreateEmpty();
        CrossReferences.ExplicitPageNumberAtBlock(unpaginated, 0).Should().BeNull();

        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("First"));
        document.Blocks.Add(DocumentOps.CreatePageBreak());
        document.Blocks.Add(new Paragraph("Second"));
        document.Blocks.Add(new Paragraph("Third")
        {
            Formatting = ParagraphFormatting.Default with { PageBreakBefore = true },
        });

        CrossReferences.ExplicitPageNumberAtBlock(document, 0).Should().Be(1);
        CrossReferences.ExplicitPageNumberAtBlock(document, 1).Should().Be(2);
        CrossReferences.ExplicitPageNumberAtBlock(document, 2).Should().Be(2);
        CrossReferences.ExplicitPageNumberAtBlock(document, 3).Should().Be(3);
        CrossReferences.ExplicitPageNumberAtBlock(document, 4).Should().BeNull();

        var evenSection = TextDocument.CreateEmpty();
        evenSection.Blocks.Clear();
        evenSection.Blocks.Add(DocumentOps.CreateSectionBreak(SectionBreakKind.EvenPage));
        evenSection.Blocks.Add(new Paragraph("Even section"));
        CrossReferences.ExplicitPageNumberAtBlock(evenSection, 1).Should().Be(2);

        var oddSection = TextDocument.CreateEmpty();
        oddSection.Blocks.Clear();
        oddSection.Blocks.Add(DocumentOps.CreateSectionBreak(SectionBreakKind.OddPage));
        oddSection.Blocks.Add(new Paragraph("Odd section"));
        CrossReferences.ExplicitPageNumberAtBlock(oddSection, 1).Should().Be(3);
    }

    [Theory]
    [InlineData(CrossRefType.Heading)]
    [InlineData(CrossRefType.Bookmark)]
    [InlineData(CrossRefType.Figure)]
    [InlineData(CrossRefType.Table)]
    [InlineData(CrossRefType.Equation)]
    [InlineData(CrossRefType.Footnote)]
    [InlineData(CrossRefType.Endnote)]
    [InlineData(CrossRefType.NumberedItem)]
    public void Targets_EmptyDocument_YieldsEmpty(CrossRefType type)
    {
        var doc = new TextDocument();

        CrossReferences.Targets(doc, type).Should().BeEmpty();
    }

    [Fact]
    public void Targets_Heading_EnumeratesOutlineHeadingsInOrder()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("My Title") { StyleId = "Title" });
        doc.Blocks.Add(new Paragraph("Intro body")); // excluded: not a heading
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Section A") { StyleId = "Heading2" });

        var targets = CrossReferences.Targets(doc, CrossRefType.Heading);

        targets.Should().Equal(
            new CrossRefTarget("My Title", null, 0),
            new CrossRefTarget("Chapter One", null, 2),
            new CrossRefTarget("Section A", null, 3));
    }

    [Fact]
    public void Targets_Heading_WithBookmark_CarriesAnchor()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1", BookmarkName = "ch1" });

        var targets = CrossReferences.Targets(doc, CrossRefType.Heading);

        targets.Should().ContainSingle()
            .Which.Should().Be(new CrossRefTarget("Chapter One", "ch1", 0));
    }

    [Fact]
    public void Targets_Bookmark_EnumeratesNamedParagraphsWithAnchorAsName()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("First") { BookmarkName = "alpha" });
        doc.Blocks.Add(new Paragraph("No bookmark"));
        doc.Blocks.Add(new Paragraph("Second") { BookmarkName = "beta" });

        var targets = CrossReferences.Targets(doc, CrossRefType.Bookmark);

        targets.Should().Equal(
            new CrossRefTarget("alpha", "alpha", 0),
            new CrossRefTarget("beta", "beta", 2));
    }

    [Fact]
    public void Targets_Bookmark_DeduplicatesRepeatedNames()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("First") { BookmarkName = "dup" });
        doc.Blocks.Add(new Paragraph("Second") { BookmarkName = "dup" });

        CrossReferences.Targets(doc, CrossRefType.Bookmark)
            .Should().ContainSingle()
            .Which.BlockIndex.Should().Be(0);
    }

    [Fact]
    public void Targets_CaptionTypes_EnumerateOnlyMatchingCaptions()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Body"));
        doc.Blocks.Add(Captions.BuildCaption(CaptionLabel.Figure, 1, "Diagram"));
        doc.Blocks.Add(Captions.BuildCaption(CaptionLabel.Table, 2, "Data"));
        doc.Blocks.Add(Captions.BuildCaption(CaptionLabel.Equation, 3, "Energy"));

        var figures = CrossReferences.Targets(doc, CrossRefType.Figure);
        var tables = CrossReferences.Targets(doc, CrossRefType.Table);
        var equations = CrossReferences.Targets(doc, CrossRefType.Equation);

        figures.Should().ContainSingle().Which.Should().Be(new CrossRefTarget("Figure 1: Diagram", null, 1));
        tables.Should().ContainSingle().Which.Should().Be(new CrossRefTarget("Table 2: Data", null, 2));
        equations.Should().ContainSingle().Which.Should().Be(new CrossRefTarget("Equation 3: Energy", null, 3));
    }

    [Fact]
    public void Targets_CaptionTypes_RequireNativeSequenceField()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Figure 1: Styled text only") { StyleId = Captions.StyleId });

        CrossReferences.Targets(doc, CrossRefType.Figure).Should().BeEmpty();
    }

    [Fact]
    public void Targets_CaptionTypes_AcceptTabbedSequenceInstructionAndRequireMatchingLabel()
    {
        var doc = new TextDocument();
        var figure = new Paragraph { StyleId = Captions.StyleId };
        figure.Runs.Add(new Run("Figure "));
        figure.Runs.Add(Run.ComplexFieldRun("SEQ\tFigure \\* ARABIC", "1"));
        figure.Runs.Add(new Run(". Sample"));
        var mismatched = new Paragraph { StyleId = Captions.StyleId };
        mismatched.Runs.Add(new Run("Figure "));
        mismatched.Runs.Add(Run.ComplexFieldRun("SEQ Table \\* ARABIC", "2"));
        mismatched.Runs.Add(new Run(". Wrong sequence"));
        doc.Blocks.Add(figure);
        doc.Blocks.Add(mismatched);

        CrossReferences.Targets(doc, CrossRefType.Figure)
            .Should().ContainSingle().Which.BlockIndex.Should().Be(0);
    }

    [Fact]
    public void Targets_CaptionTypes_UseSequenceLabelWhenVisibleLabelIsExcludedOrNonbreaking()
    {
        var doc = new TextDocument();
        var excludedLabel = new Paragraph { StyleId = Captions.StyleId };
        excludedLabel.Runs.Add(Run.ComplexFieldRun(" SEQ Figure \\* ARABIC ", "1"));
        excludedLabel.Runs.Add(new Run(": Hidden label"));
        var nonbreaking = new Paragraph { StyleId = Captions.StyleId };
        nonbreaking.Runs.Add(new Run("Figure\u00A0"));
        nonbreaking.Runs.Add(Run.ComplexFieldRun(" SEQ Figure \\* ARABIC ", "2"));
        nonbreaking.Runs.Add(new Run(": Nonbreaking space"));
        doc.Blocks.Add(excludedLabel);
        doc.Blocks.Add(nonbreaking);

        CrossReferences.Targets(doc, CrossRefType.Figure)
            .Select(target => target.BlockIndex).Should().Equal(0, 1);
    }

    [Fact]
    public void Targets_Footnote_EnumeratesByAscendingIdWithNoteId()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Text"));
        paragraph.Runs.Add(Run.FootnoteReference(1));
        paragraph.Runs.Add(Run.FootnoteReference(2));
        paragraph.BookmarkNames.Add("_RefExisting");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note-1", BookmarkBoundaryKind.Start, 1, "_RefExisting"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note-1", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(paragraph);
        doc.Footnotes[2] = new Footnote(2, "second");
        doc.Footnotes[1] = new Footnote(1, "first");

        var targets = CrossReferences.Targets(doc, CrossRefType.Footnote);

        targets.Should().Equal(
            new CrossRefTarget("Footnote 1", "_RefExisting", 0, 1, 1),
            new CrossRefTarget("Footnote 2", null, 0, 2, 2));
    }

    [Fact]
    public void Targets_Endnote_EnumeratesByAscendingIdWithNoteId()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.EndnoteReference(1));
        doc.Blocks.Add(paragraph);
        doc.Endnotes[1] = new Endnote(1, "note one");

        CrossReferences.Targets(doc, CrossRefType.Endnote)
            .Should().ContainSingle()
            .Which.Should().Be(new CrossRefTarget("Endnote 1", null, 0, 1, 0));
    }

    [Fact]
    public void Targets_DenseFootnoteMarkersKeepFirstMarkerAndAscendingIds()
    {
        const int count = 256;
        var doc = new TextDocument();
        for (var index = 0; index < count; index++)
        {
            var id = count - index;
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FootnoteReference(id));
            if (id == count)
            {
                paragraph.BookmarkNames.Add("_RefFirst");
                paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
                    "first", BookmarkBoundaryKind.Start, 0, "_RefFirst"));
                paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("first", BookmarkBoundaryKind.End, 1));
            }

            doc.Blocks.Add(paragraph);
            doc.Footnotes[id] = new Footnote(id, "note");
        }

        var duplicate = new Paragraph();
        duplicate.Runs.Add(Run.FootnoteReference(count));
        duplicate.BookmarkNames.Add("_RefDuplicate");
        duplicate.BookmarkBoundaries.Add(new BookmarkBoundary(
            "duplicate", BookmarkBoundaryKind.Start, 0, "_RefDuplicate"));
        duplicate.BookmarkBoundaries.Add(new BookmarkBoundary("duplicate", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(duplicate);

        var targets = CrossReferences.Targets(doc, CrossRefType.Footnote);

        targets.Should().HaveCount(count);
        targets.Select(target => target.NoteId)
            .Should().Equal(Enumerable.Range(1, count).Select(id => (int?)id));
        targets[^1].Should().Be(new CrossRefTarget("Footnote 256", "_RefFirst", 0, 256, 0));
    }

    [Fact]
    public void Targets_SourceGuardBuildsOnePassNoteMarkerIndex()
    {
        var source = TestWorkspaceFileLocator.ReadAllText("freew", "FreeW.Core.Model", "CrossReferences.cs");

        source.Should().Contain("var markerById = BuildNoteMarkerIndex(doc, footnote, sortedIds);")
            .And.Contain("markerById.TryGetValue(id, out var marker)")
            .And.Contain("markerById.TryAdd(")
            .And.Contain("blockRunOrdinal + runIndex")
            .And.NotContain("FindNoteMarker(doc, id, footnote)");
    }

    [Fact]
    public void Targets_ImportedBookmarkSpanningTwoMarkersIsNotReused()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FootnoteReference(1));
        paragraph.Runs.Add(new Run(" and "));
        paragraph.Runs.Add(Run.FootnoteReference(2));
        paragraph.BookmarkNames.Add("broad");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "broad", BookmarkBoundaryKind.Start, 0, "broad"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "broad", BookmarkBoundaryKind.End, 3));
        doc.Blocks.Add(paragraph);
        doc.Footnotes[1] = new Footnote(1, "one");
        doc.Footnotes[2] = new Footnote(2, "two");

        CrossReferences.Targets(doc, CrossRefType.Footnote)
            .Should().OnlyContain(target => target.Anchor == null);
    }

    [Fact]
    public void Targets_NonPublicMarkerBoundaryIsNotReused()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FootnoteReference(1));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "hidden", BookmarkBoundaryKind.Start, 0, "not-public"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "hidden", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(paragraph);
        doc.Footnotes[1] = new Footnote(1, "one");

        CrossReferences.Targets(doc, CrossRefType.Footnote)
            .Should().ContainSingle().Which.Anchor.Should().BeNull();
    }

    [Fact]
    public void Targets_TableCellNoteCarriesOwningTopLevelBlockAndMarkerRun()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Cell"));
        paragraph.Runs.Add(Run.FootnoteReference(4));
        paragraph.BookmarkNames.Add("_Ref1");
        var cell = new TableCell();
        cell.Paragraphs.Add(paragraph);
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        doc.Blocks.Add(table);
        doc.Footnotes[4] = new Footnote(4, "note");

        var target = CrossReferences.Targets(doc, CrossRefType.Footnote)
            .Should().ContainSingle().Which;
        target.Should().Be(new CrossRefTarget("Footnote 4", null, 0, 4, 1));

        var plan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Footnote, target, CrossRefInsertAs.Text, true, sourceBlockIndex: 1);
        plan.TargetNoteId.Should().Be(4);
        plan.TargetIsFootnote.Should().BeTrue();
        plan.TargetRunIndex.Should().Be(1);
        plan.FieldRun.CrossReference!.Target.Should().Be("_Ref2");
    }

    [Fact]
    public void Targets_NestedTableCellNoteCarriesOwningTopLevelBlockAndMarkerRun()
    {
        // Same as Targets_TableCellNoteCarriesOwningTopLevelBlockAndMarkerRun but the marker paragraph
        // lives inside a table nested in the outer table's cell.
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Cell"));
        paragraph.Runs.Add(Run.FootnoteReference(4));
        paragraph.BookmarkNames.Add("_Ref1");
        var outerTable = Table.Create(1, 1);
        var nestedTable = Table.Create(1, 1);
        nestedTable.Rows[0].Cells[0].Paragraphs[0] = paragraph;
        outerTable.Rows[0].Cells[0].NestedTables.Add(nestedTable);
        doc.Blocks.Add(outerTable);
        doc.Footnotes[4] = new Footnote(4, "note");

        var target = CrossReferences.Targets(doc, CrossRefType.Footnote)
            .Should().ContainSingle().Which;
        target.Should().Be(new CrossRefTarget("Footnote 4", null, 0, 4, 1));

        var plan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Footnote, target, CrossRefInsertAs.Text, true, sourceBlockIndex: 1);
        plan.TargetNoteId.Should().Be(4);
        plan.TargetIsFootnote.Should().BeTrue();
        plan.TargetRunIndex.Should().Be(1);
        plan.FieldRun.CrossReference!.Target.Should().Be("_Ref2");
    }

    [Fact]
    public void Targets_NumberedItem_EnumeratesNumberedListParagraphs()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Plain"));
        doc.Blocks.Add(new Paragraph("Step one") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("Step two") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });

        var targets = CrossReferences.Targets(doc, CrossRefType.NumberedItem);

        targets.Should().Equal(
            new CrossRefTarget("Step one", null, 1),
            new CrossRefTarget("Step two", null, 2));
    }

    [Fact]
    public void InsertOptions_NotesOfferPageAndAboveBelowButNoNumberSwitches()
    {
        CrossReferences.InsertOptions(CrossRefType.Footnote).Should().Equal(
            CrossRefInsertAs.Text, CrossRefInsertAs.PageNumber, CrossRefInsertAs.AboveBelow);
        CrossReferences.InsertOptions(CrossRefType.Heading).Should().Contain(CrossRefInsertAs.HeadingNumber);
    }

    [Fact]
    public void InsertOptions_CaptionsUseWordCaptionVariants()
    {
        CrossReferences.InsertOptions(CrossRefType.Figure).Should().Equal(
            CrossRefInsertAs.Text,
            CrossRefInsertAs.CaptionLabelAndNumber,
            CrossRefInsertAs.CaptionText,
            CrossRefInsertAs.PageNumber,
            CrossRefInsertAs.AboveBelow);
    }

    [Theory]
    [InlineData(CrossRefInsertAs.Text, "Figure 1: Sample caption text", 0, 29)]
    [InlineData(CrossRefInsertAs.CaptionLabelAndNumber, "Figure 1", 0, 8)]
    [InlineData(CrossRefInsertAs.CaptionText, "Sample caption text", 10, 29)]
    [InlineData(CrossRefInsertAs.PageNumber, "1", 0, 29)]
    [InlineData(CrossRefInsertAs.AboveBelow, "above", 0, 29)]
    public void PlanInsertion_CaptionVariantUsesExactWordBookmarkSpan(
        CrossRefInsertAs insertAs,
        string expectedText,
        int expectedStart,
        int expectedEnd)
    {
        var doc = new TextDocument();
        doc.Blocks.Add(Captions.BuildCaption(CaptionLabel.Figure, 1, "Sample caption text"));
        doc.Blocks.Add(new Paragraph("Reference"));
        var target = CrossReferences.Targets(doc, CrossRefType.Figure).Single();

        var plan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Figure, target, insertAs, hyperlink: true, sourceBlockIndex: 1);

        plan.BookmarkNameToAdd.Should().Be("_Ref1");
        plan.TargetTextStartOffset.Should().Be(expectedStart);
        plan.TargetTextEndOffset.Should().Be(expectedEnd);
        plan.FieldRun.Text.Should().Be(expectedText);
        plan.FieldRun.CrossReference!.Kind.Should().Be(
            insertAs == CrossRefInsertAs.PageNumber ? CrossRefFieldKind.PageRef : CrossRefFieldKind.Ref);
    }

    [Fact]
    public void PlanInsertion_CaptionVariantReusesOnlyItsExactBookmarkSpan()
    {
        var doc = new TextDocument();
        var caption = Captions.BuildCaption(CaptionLabel.Figure, 1, "Sample caption text");
        caption.BookmarkNames.AddRange(["_RefWhole", "_RefLabel"]);
        caption.BookmarkBoundaries.Add(new BookmarkBoundary(
            "whole", BookmarkBoundaryKind.Start, 0, "_RefWhole"));
        caption.BookmarkBoundaries.Add(new BookmarkBoundary(
            "whole", BookmarkBoundaryKind.End, 3));
        caption.BookmarkBoundaries.Add(new BookmarkBoundary(
            "label", BookmarkBoundaryKind.Start, 0, "_RefLabel"));
        caption.BookmarkBoundaries.Add(new BookmarkBoundary(
            "label", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(caption);
        var target = CrossReferences.Targets(doc, CrossRefType.Figure).Single();

        var labelPlan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Figure, target, CrossRefInsertAs.CaptionLabelAndNumber, true, 1);
        var textPlan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Figure, target, CrossRefInsertAs.CaptionText, true, 1);

        labelPlan.BookmarkNameToAdd.Should().BeNull();
        labelPlan.FieldRun.CrossReference!.Target.Should().Be("_RefLabel");
        textPlan.BookmarkNameToAdd.Should().Be("_Ref1");
        textPlan.FieldRun.CrossReference!.Target.Should().Be("_Ref1");
    }

    [Fact]
    public void PlanInsertion_CaptionDoesNotReusePartialBookmarkAsWholeCaption()
    {
        var doc = new TextDocument();
        var caption = Captions.BuildCaption(CaptionLabel.Figure, 1, "Sample caption text");
        caption.BookmarkNames.Add("_RefLabel");
        caption.BookmarkBoundaries.Add(new BookmarkBoundary(
            "label", BookmarkBoundaryKind.Start, 0, "_RefLabel"));
        caption.BookmarkBoundaries.Add(new BookmarkBoundary(
            "label", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(caption);
        var target = CrossReferences.Targets(doc, CrossRefType.Figure).Single();

        var plan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Figure, target, CrossRefInsertAs.Text, true, 1);

        plan.BookmarkNameToAdd.Should().Be("_Ref1");
        plan.FieldRun.CrossReference!.Target.Should().Be("_Ref1");
    }

    [Theory]
    [InlineData(". Sample caption text", "Sample caption text")]
    [InlineData(" -   Sample caption text", "Sample caption text")]
    [InlineData("\u2013 Sample caption text", "Sample caption text")]
    [InlineData("\u2014  Sample caption text", "Sample caption text")]
    public void PlanInsertion_CaptionTextExcludesWordSeparatorVariants(string suffix, string expected)
    {
        var doc = new TextDocument();
        var caption = new Paragraph { StyleId = Captions.StyleId };
        caption.Runs.Add(new Run("Figure "));
        caption.Runs.Add(Run.ComplexFieldRun(" SEQ Figure \\* ARABIC ", "1"));
        caption.Runs.Add(new Run(suffix));
        doc.Blocks.Add(caption);
        var target = CrossReferences.Targets(doc, CrossRefType.Figure).Single();

        var plan = CrossReferences.PlanInsertion(
            doc, CrossRefType.Figure, target, CrossRefInsertAs.CaptionText, true, 1);

        plan.FieldRun.Text.Should().Be(expected);
        caption.PlainText[plan.TargetTextStartOffset!.Value..plan.TargetTextEndOffset!.Value]
            .Should().Be(expected);
    }

    [Theory]
    [InlineData(CrossRefType.Heading, CrossRefInsertAs.Text, CrossRefFieldKind.Ref)]
    [InlineData(CrossRefType.Heading, CrossRefInsertAs.PageNumber, CrossRefFieldKind.PageRef)]
    [InlineData(CrossRefType.Footnote, CrossRefInsertAs.Text, CrossRefFieldKind.NoteRef)]
    [InlineData(CrossRefType.Footnote, CrossRefInsertAs.PageNumber, CrossRefFieldKind.PageRef)]
    [InlineData(CrossRefType.Footnote, CrossRefInsertAs.AboveBelow, CrossRefFieldKind.NoteRef)]
    public void FieldKindFor_MapsTypeAndInsertAsToFieldKeyword(
        CrossRefType type, CrossRefInsertAs insertAs, CrossRefFieldKind expected)
    {
        CrossReferences.FieldKindFor(type, insertAs).Should().Be(expected);
    }

    [Fact]
    public void BuildField_BodyTarget_UsesAnchorAsTarget()
    {
        var target = new CrossRefTarget("Chapter One", "ch1", 0);

        var field = CrossReferences.BuildField(CrossRefType.Heading, target, CrossRefInsertAs.PageNumber, hyperlink: true);

        field.Should().Be(new CrossReferenceField(CrossRefFieldKind.PageRef, "ch1", CrossRefInsertAs.PageNumber, Hyperlink: true));
    }

    [Fact]
    public void BuildField_NoteTarget_UsesBookmarkAndRetainsNumericLegacyFallback()
    {
        var target = new CrossRefTarget("Footnote 3", "_RefNote", 0, 3, 1);

        var field = CrossReferences.BuildField(CrossRefType.Footnote, target, CrossRefInsertAs.Text, hyperlink: false);

        field.Should().Be(new CrossReferenceField(CrossRefFieldKind.NoteRef, "_RefNote", CrossRefInsertAs.Text, Hyperlink: false));
        CrossReferences.BuildField(
                CrossRefType.Footnote,
                new CrossRefTarget("Footnote 3", null, null, 3),
                CrossRefInsertAs.Text,
                hyperlink: false)
            .Target.Should().Be("3");
    }

    [Fact]
    public void ResolveText_Text_ReturnsTargetDisplay()
    {
        var doc = new TextDocument();
        var target = new CrossRefTarget("Chapter One", "ch1", 0);

        CrossReferences.ResolveText(doc, CrossRefType.Heading, target, CrossRefInsertAs.Text, sourceBlockIndex: 5)
            .Should().Be("Chapter One");
    }

    [Fact]
    public void ResolveText_AboveBelow_ComparesTargetToSource()
    {
        var doc = new TextDocument();

        CrossReferences.ResolveText(doc, CrossRefType.Heading, new CrossRefTarget("H", null, 2), CrossRefInsertAs.AboveBelow, sourceBlockIndex: 5)
            .Should().Be("above");
        CrossReferences.ResolveText(doc, CrossRefType.Heading, new CrossRefTarget("H", null, 9), CrossRefInsertAs.AboveBelow, sourceBlockIndex: 5)
            .Should().Be("below");
    }

    [Fact]
    public void ResolveText_HeadingNumber_BuildsOutlineNumber()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });   // 1
        doc.Blocks.Add(new Paragraph("Section A") { StyleId = "Heading2" });     // 1.1
        doc.Blocks.Add(new Paragraph("Section B") { StyleId = "Heading2" });     // 1.2
        doc.Blocks.Add(new Paragraph("Chapter Two") { StyleId = "Heading1" });   // 2

        CrossReferences.ResolveText(doc, CrossRefType.Heading, new CrossRefTarget("Section B", null, 2), CrossRefInsertAs.HeadingNumber, 0)
            .Should().Be("1.2");
        CrossReferences.ResolveText(doc, CrossRefType.Heading, new CrossRefTarget("Chapter Two", null, 3), CrossRefInsertAs.HeadingNumber, 0)
            .Should().Be("2");
    }

    [Fact]
    public void ResolveText_ParagraphNumber_CountsWithinNumberedRun()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Step one") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("Step two") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });

        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem, new CrossRefTarget("Step two", null, 1), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("2)");
    }

    [Fact]
    public void ResolveText_ParagraphNumber_RestartsAtListStartOverrideInsteadOfCountingAcrossIt()
    {
        // Two adjacent numbered lists with no intervening non-list paragraph, the second one carrying a
        // genuine "restart numbering at 1" (ListStartOverride, round-tripped from docx's
        // w:lvlOverride/startOverride) -- exactly what DocumentListMarkerSequencePlanner renders as
        // A=1), B=2), C=1), D=2) on screen. A "Paragraph Number" cross-reference must match those on-screen
        // markers, not count straight through the restart boundary.
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Step one") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("Step two") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("Restarted") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number, ListStartOverride = 1 } });
        doc.Blocks.Add(new Paragraph("Continues") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });

        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem, new CrossRefTarget("Restarted", null, 2), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("1)");
        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem, new CrossRefTarget("Continues", null, 3), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("2)");
    }

    [Fact]
    public void ResolveText_ParagraphNumber_DoesNotRestartWhenANonListParagraphInterruptsTheList()
    {
        // R132 taught DocumentListMarkerSequencePlanner (the on-screen renderer) that an ordinary paragraph
        // interrupting a numbered list must NOT restart the count -- the interrupting paragraph is simply
        // skipped and the running total carries through untouched (only an explicit ListStartOverride
        // restarts it). ParagraphNumberAt must agree: it shares ListRestartCounter's RULE with the renderer,
        // and must also share the renderer's choice to leave the counter alone on a non-list paragraph.
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Step one") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number, ListStartOverride = 1 } });
        doc.Blocks.Add(new Paragraph("Step two") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("An ordinary explanatory paragraph, not part of the list."));
        doc.Blocks.Add(new Paragraph("Step three") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });

        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem, new CrossRefTarget("Step three", null, 3), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("3)");
    }

    [Fact]
    public void ResolveText_ParagraphNumber_HigherListStartOverrideJumpsForwardAndKeepsCountingFromThere()
    {
        // Sibling to the restart test above: an override that jumps the count FORWARD (not just back to 1)
        // must still be honoured, and plain (non-overridden) items after it must keep counting on from the
        // override rather than falling back to the old running total -- proving the fix didn't just special-
        // case "restart to 1" but genuinely reuses ListRestartCounter's general rule.
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Step one") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("JumpsToFive") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number, ListStartOverride = 5 } });
        doc.Blocks.Add(new Paragraph("Continues") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });

        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem, new CrossRefTarget("JumpsToFive", null, 1), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("5)");
        CrossReferences.ResolveText(doc, CrossRefType.NumberedItem, new CrossRefTarget("Continues", null, 2), CrossRefInsertAs.ParagraphNumber, 0)
            .Should().Be("6)");
    }

    [Fact]
    public void ResolveField_RefText_UsesCurrentBookmarkedParagraphText()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Chapter Two") { BookmarkName = "_Ref1", StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph
        {
            Runs =
            {
                Run.CrossReferenceFieldRun(
                    new CrossReferenceField(CrossRefFieldKind.Ref, "_Ref1", CrossRefInsertAs.Text, Hyperlink: true),
                    "Chapter One")
            }
        });

        var run = ((Paragraph)doc.Blocks[1]).Runs[0];

        CrossReferences.ResolveField(doc, run.CrossReference!, run.Text, sourceBlockIndex: 1)
            .Should().Be("Chapter Two");
    }

    [Fact]
    public void ResolveField_RefText_UsesCrossParagraphBookmarkRange()
    {
        var doc = new TextDocument();
        var first = new Paragraph { Runs = { new Run("Before "), new Run("First") } };
        first.BookmarkNames.Add("multi");
        first.BookmarkBoundaries.Add(new BookmarkBoundary(
            "multi-pair", BookmarkBoundaryKind.Start, 1, "multi"));
        var second = new Paragraph { Runs = { new Run("Second"), new Run(" after") } };
        second.BookmarkBoundaries.Add(new BookmarkBoundary(
            "multi-pair", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(first);
        doc.Blocks.Add(second);

        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.Ref, "multi", CrossRefInsertAs.Text, false),
                "stale",
                sourceBlockIndex: 1)
            .Should().Be("First\nSecond");
    }

    [Fact]
    public void ResolveField_RefText_ValidEmptyBookmarkClearsCachedResult()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph("Target");
        paragraph.BookmarkNames.Add("empty");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "empty-pair", BookmarkBoundaryKind.Start, 1, "empty"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "empty-pair", BookmarkBoundaryKind.End, 1));
        doc.Blocks.Add(paragraph);

        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.Ref, "empty", CrossRefInsertAs.Text, false),
                "stale",
                sourceBlockIndex: 0)
            .Should().BeEmpty();
    }

    [Fact]
    public void ResolveField_DanglingRef_PreservesCachedText()
    {
        var doc = new TextDocument();
        var field = new CrossReferenceField(CrossRefFieldKind.Ref, "missing", CrossRefInsertAs.Text, Hyperlink: false);

        CrossReferences.ResolveField(doc, field, "Stale text", sourceBlockIndex: 0)
            .Should().Be("Stale text");
    }

    [Fact]
    public void ResolveField_HeadingAndParagraphNumbers_RecomputeFromCurrentDocument()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Section A") { StyleId = "Heading2", BookmarkName = "sectionA" });
        doc.Blocks.Add(new Paragraph("Step one") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });
        doc.Blocks.Add(new Paragraph("Step two") { BookmarkName = "step2", Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number } });

        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.Ref, "sectionA", CrossRefInsertAs.HeadingNumber, Hyperlink: false),
                "old",
                sourceBlockIndex: 3)
            .Should().Be("1.1");
        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.Ref, "step2", CrossRefInsertAs.ParagraphNumber, Hyperlink: false),
                "old",
                sourceBlockIndex: 0)
            .Should().Be("2)");
    }

    [Fact]
    public void ResolveField_AboveBelow_AndPageRef_UseCurrentTargetPosition()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Target") { BookmarkName = "target" });
        doc.Blocks.Add(new Paragraph("Reference"));

        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.Ref, "target", CrossRefInsertAs.AboveBelow, Hyperlink: false),
                "below",
                sourceBlockIndex: 1)
            .Should().Be("above");
        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.PageRef, "target", CrossRefInsertAs.PageNumber, Hyperlink: false),
                "1",
                sourceBlockIndex: 1,
                pageOf: block => block == 0 ? 4 : null)
            .Should().Be("4");
        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.PageRef, "target", CrossRefInsertAs.PageNumber, Hyperlink: false),
                "1",
                sourceBlockIndex: 1,
                pageOf: block => block == 0 ? 4 : null,
                pageTextOf: block => block == 0 ? "iv" : null)
            .Should().Be("iv");
    }

    private static Table ThreeRowBookmarkedTable(int pageBreakBeforeRowIndex)
    {
        var table = new Table();
        for (var rowIndex = 0; rowIndex < 3; rowIndex++)
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Cell " + rowIndex));
            if (rowIndex == 0)
                paragraph.BookmarkNames.Add("rowZero");
            else if (rowIndex == 2)
                paragraph.BookmarkNames.Add("rowTwo");
            if (rowIndex == pageBreakBeforeRowIndex)
                paragraph.Formatting = ParagraphFormatting.Default with { PageBreakBefore = true };

            var cell = new TableCell();
            cell.Paragraphs.Add(paragraph);
            var row = new TableRow();
            row.Cells.Add(cell);
            table.Rows.Add(row);
        }

        return table;
    }

    [Fact]
    public void ResolveField_PageRef_BookmarkOnTableRowPastAuthoredPageBreakUsesItsOwnPage()
    {
        var doc = new TextDocument();
        // Row 2 carries an authored page break, so the table spans two pages: rows 0-1 on the page the
        // host resolves for the table's own block, row 2 one page later.
        doc.Blocks.Add(ThreeRowBookmarkedTable(pageBreakBeforeRowIndex: 2));

        var rowZero = new CrossReferenceField(
            CrossRefFieldKind.PageRef, "rowZero", CrossRefInsertAs.PageNumber, Hyperlink: false);
        var rowTwo = new CrossReferenceField(
            CrossRefFieldKind.PageRef, "rowTwo", CrossRefInsertAs.PageNumber, Hyperlink: false);

        // A single host resolver keyed to the table's own top-level block index, exactly as production
        // wires it (DocumentReferenceBlockPageResolverPlanner.Resolve / DocumentReferenceEditingCoordinator).
        int? PageOf(int blockIndex) => blockIndex == 0 ? 3 : null;

        CrossReferences.ResolveField(doc, rowZero, "stale", sourceBlockIndex: 1, pageOf: PageOf)
            .Should().Be("3");
        CrossReferences.ResolveField(doc, rowTwo, "stale", sourceBlockIndex: 1, pageOf: PageOf)
            .Should().Be("4");
    }

    [Fact]
    public void ResolveField_PageRef_BookmarkOnTableRowWithNoInterveningBreakSharesTablePage()
    {
        // Sibling/no-regression case: a table that does NOT span a page break still reports the same,
        // host-resolved page for every row -- the row-break adjustment must not invent a page bump.
        var doc = new TextDocument();
        doc.Blocks.Add(ThreeRowBookmarkedTable(pageBreakBeforeRowIndex: -1));

        var rowZero = new CrossReferenceField(
            CrossRefFieldKind.PageRef, "rowZero", CrossRefInsertAs.PageNumber, Hyperlink: false);
        var rowTwo = new CrossReferenceField(
            CrossRefFieldKind.PageRef, "rowTwo", CrossRefInsertAs.PageNumber, Hyperlink: false);
        int? PageOf(int blockIndex) => blockIndex == 0 ? 3 : null;

        CrossReferences.ResolveField(doc, rowZero, "stale", sourceBlockIndex: 1, pageOf: PageOf)
            .Should().Be("3");
        CrossReferences.ResolveField(doc, rowTwo, "stale", sourceBlockIndex: 1, pageOf: PageOf)
            .Should().Be("3");
    }

    [Fact]
    public void ResolveField_NoteRef_ReturnsCurrentNoteMarkerAndPreservesDanglingCache()
    {
        var doc = new TextDocument();
        doc.Footnotes[10] = new Footnote(10, "first");
        doc.Footnotes[20] = new Footnote(20, "second");
        doc.FootnoteNumbering.StartAt = 3;
        doc.FootnoteNumbering.NumberFormat = NoteNumberFormat.UpperLetter;

        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.NoteRef, "20", CrossRefInsertAs.Text, Hyperlink: true),
                "2",
                sourceBlockIndex: 0)
            .Should().Be("D");
        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.NoteRef, "99", CrossRefInsertAs.Text, Hyperlink: true),
                "stale",
                sourceBlockIndex: 0)
            .Should().Be("stale");
    }

    [Fact]
    public void ResolveField_BookmarkedNoteRef_UsesMarkerAndSupportsAboveBelow()
    {
        var doc = new TextDocument();
        // Footnote 10's own reference mark comes first in reading order, same as its id order, so this
        // test's expected numbers hold under both id-order and reading-order sequencing -- it is not
        // exercising the id-vs-reading-order divergence itself (see
        // NoteDisplayNumber_OrdersByReadingOrderNotId for that).
        doc.Blocks.Add(new Paragraph { Runs = { Run.FootnoteReference(10) } });
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Text"));
        paragraph.Runs.Add(Run.FootnoteReference(20));
        paragraph.BookmarkNames.Add("_RefNote");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.Start, 1, "_RefNote"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary(
            "note", BookmarkBoundaryKind.End, 2));
        doc.Blocks.Add(paragraph);
        doc.Blocks.Add(new Paragraph("Reference"));
        doc.Footnotes[10] = new Footnote(10, "first");
        doc.Footnotes[20] = new Footnote(20, "second");

        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.NoteRef, "_RefNote", CrossRefInsertAs.Text, true),
                "stale",
                sourceBlockIndex: 2)
            .Should().Be("2");
        CrossReferences.ResolveField(
                doc,
                new CrossReferenceField(CrossRefFieldKind.NoteRef, "_RefNote", CrossRefInsertAs.AboveBelow, false),
                "stale",
                sourceBlockIndex: 2)
            .Should().Be("2 above");
    }

    [Fact]
    public void ResolveField_NoteRef_OrdersByReadingOrderNotId()
    {
        // Reproduces the F1 gesture: a footnote inserted near the end of the document gets id 1
        // (NextFootnoteId() = max(existing)+1), then a second footnote inserted EARLIER in the text
        // gets id 2 -- so id order (1, 2) now disagrees with reading order (2 appears first, 1 second).
        // The number shown next to each note in the pane/body is reading-order based (this is what
        // DocumentNoteRegionPlanner.ComputeSequenceById computes), so a cross-reference to id 1 (the
        // note that is physically SECOND in the text) must resolve to "2", not "1".
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph { Runs = { new Run("early "), Run.FootnoteReference(2) } });
        doc.Blocks.Add(new Paragraph { Runs = { new Run("late "), Run.FootnoteReference(1) } });
        doc.Footnotes[1] = new Footnote(1, "inserted first, appears second");
        doc.Footnotes[2] = new Footnote(2, "inserted second, appears first");

        var field = new CrossReferenceField(CrossRefFieldKind.NoteRef, "1", CrossRefInsertAs.Text, false);

        CrossReferences.ResolveField(doc, field, "stale", sourceBlockIndex: 0)
            .Should().Be("2");
    }

    [Fact]
    public void ResolveField_NoteRef_RestartEachSectionRenumbersPerSection()
    {
        // Sibling of the reading-order fix: NoteNumberRestart.EachSection must also be honored here,
        // matching DocumentNoteRegionPlanner.ComputeSequenceById's EachSection branch, instead of
        // numbering the whole document as one continuous series.
        var doc = new TextDocument();
        doc.FootnoteNumbering.NumberRestart = NoteNumberRestart.EachSection;
        doc.Blocks.Add(new Paragraph
        {
            Runs = { Run.FootnoteReference(1) },
            SectionBreak = new Section(new PageSettings(), SectionBreakKind.NextPage)
        });
        doc.Blocks.Add(new Paragraph { Runs = { Run.FootnoteReference(2) } });
        doc.Footnotes[1] = new Footnote(1, "section one");
        doc.Footnotes[2] = new Footnote(2, "section two");

        var field = new CrossReferenceField(CrossRefFieldKind.NoteRef, "2", CrossRefInsertAs.Text, false);

        CrossReferences.ResolveField(doc, field, "stale", sourceBlockIndex: 1)
            .Should().Be("1");
    }

    [Fact]
    public void ResolveField_LegacyNumericNoteRefPositionUsesPhysicalMarkerAndRunOrder()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("before"));
        paragraph.Runs.Add(Run.FootnoteReference(7));
        paragraph.Runs.Add(new Run("after"));
        doc.Blocks.Add(paragraph);
        doc.Footnotes[7] = new Footnote(7, "note");
        var field = new CrossReferenceField(
            CrossRefFieldKind.NoteRef, "7", CrossRefInsertAs.AboveBelow, false);

        CrossReferences.ResolveField(doc, field, "stale", 0, sourceRunIndex: 0)
            .Should().Be("1 below");
        CrossReferences.ResolveField(doc, field, "stale", 0, sourceRunIndex: 2)
            .Should().Be("1 above");
    }

    [Fact]
    public void ReferenceText_ReturnsDisplayForEachTarget()
    {
        CrossReferences.ReferenceText(new CrossRefTarget("Chapter One", "ch1", 0))
            .Should().Be("Chapter One");
        CrossReferences.ReferenceText(new CrossRefTarget("Footnote 3", null, null, 3))
            .Should().Be("Footnote 3");
    }

    [Fact]
    public void PlanInsertion_BodyTargetAllocatesSmallestGapWithoutMutatingDocument()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Heading") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Existing one") { BookmarkName = "_Ref1" });
        doc.Blocks.Add(new Paragraph("Existing three") { BookmarkName = "_Ref3" });

        var plan = CrossReferences.PlanInsertion(
            doc,
            CrossRefType.Heading,
            new CrossRefTarget("Heading", null, 0),
            CrossRefInsertAs.Text,
            hyperlink: true,
            sourceBlockIndex: 3);

        plan.Target.Anchor.Should().Be("_Ref2");
        plan.BookmarkNameToAdd.Should().Be("_Ref2");
        plan.FieldRun.CrossReference.Should().Be(new CrossReferenceField(CrossRefFieldKind.Ref, "_Ref2", CrossRefInsertAs.Text, true));
        plan.FieldRun.Text.Should().Be("Heading");
        ((Paragraph)doc.Blocks[0]).BookmarkName.Should().BeNull();
    }

    [Fact]
    public void PlanInsertion_AllocatesGapAcrossAllBookmarkNames()
    {
        var doc = new TextDocument();
        var target = new Paragraph("Heading");
        target.BookmarkNames.Add("heading");
        target.BookmarkNames.Add("_Ref2");
        doc.Blocks.Add(target);
        doc.Blocks.Add(new Paragraph("Existing one") { BookmarkName = "_Ref1" });
        doc.Blocks.Add(new Paragraph("Existing four") { BookmarkName = "_Ref4" });

        var plan = CrossReferences.PlanInsertion(
            doc,
            CrossRefType.Heading,
            new CrossRefTarget("Heading", null, 0),
            CrossRefInsertAs.Text,
            hyperlink: false,
            sourceBlockIndex: 3);

        plan.BookmarkNameToAdd.Should().Be("_Ref3");
        plan.FieldRun.CrossReference!.Target.Should().Be("_Ref3");
        target.BookmarkNames.Should().Equal("heading", "_Ref2");
    }

    [Fact]
    public void PlanInsertion_AllocatesSmallestGapWhenSecondaryNameUsesRefOne()
    {
        var doc = new TextDocument();
        var target = new Paragraph("Heading");
        target.BookmarkNames.Add("heading");
        target.BookmarkNames.Add("_Ref1");
        doc.Blocks.Add(target);
        doc.Blocks.Add(new Paragraph("Existing three") { BookmarkName = "_Ref3" });

        var plan = CrossReferences.PlanInsertion(
            doc,
            CrossRefType.Heading,
            new CrossRefTarget("Heading", null, 0),
            CrossRefInsertAs.Text,
            hyperlink: false,
            sourceBlockIndex: 2);

        plan.BookmarkNameToAdd.Should().Be("_Ref2");
        target.BookmarkNames.Should().Equal("heading", "_Ref1");
    }

    [Fact]
    public void PlanInsertion_ExistingBodyAnchorIsReused()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Heading") { StyleId = "Heading1", BookmarkName = "chapter" });

        var plan = CrossReferences.PlanInsertion(
            doc,
            CrossRefType.Heading,
            new CrossRefTarget("Heading", "chapter", 0),
            CrossRefInsertAs.PageNumber,
            hyperlink: false,
            sourceBlockIndex: 1);

        plan.BookmarkNameToAdd.Should().BeNull();
        plan.FieldRun.CrossReference.Should().Be(new CrossReferenceField(CrossRefFieldKind.PageRef, "chapter", CrossRefInsertAs.PageNumber, false));
        plan.FieldRun.Text.Should().Be("1");
    }

    [Fact]
    public void PlanInsertion_NoteTargetBuildsBookmarkBasedNoteFieldAroundMarker()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Body"));
        paragraph.Runs.Add(Run.FootnoteReference(7));
        doc.Blocks.Add(paragraph);
        doc.Footnotes[7] = new Footnote(7, "note");

        var target = CrossReferences.Targets(doc, CrossRefType.Footnote).Single();

        var plan = CrossReferences.PlanInsertion(
            doc,
            CrossRefType.Footnote,
            target,
            CrossRefInsertAs.Text,
            hyperlink: true,
            sourceBlockIndex: 0);

        plan.BookmarkNameToAdd.Should().Be("_Ref1");
        plan.TargetRunIndex.Should().Be(1);
        plan.FieldRun.CrossReference!.Kind.Should().Be(CrossRefFieldKind.NoteRef);
        plan.FieldRun.CrossReference.Target.Should().Be("_Ref1");
        plan.FieldRun.Text.Should().Be("1");
        paragraph.BookmarkNames.Should().BeEmpty("planning must not mutate the marker paragraph");
    }

    [Fact]
    public void PlanInsertion_NotePageAndPositionUseMarkerBookmark()
    {
        var doc = new TextDocument();
        var marker = new Paragraph();
        marker.Runs.Add(Run.EndnoteReference(4));
        doc.Blocks.Add(marker);
        doc.Blocks.Add(new Paragraph("Reference"));
        doc.Endnotes[4] = new Endnote(4, "note");
        var target = CrossReferences.Targets(doc, CrossRefType.Endnote).Single();

        var page = CrossReferences.PlanInsertion(
            doc, CrossRefType.Endnote, target, CrossRefInsertAs.PageNumber, false, 1);
        var position = CrossReferences.PlanInsertion(
            doc, CrossRefType.Endnote, target, CrossRefInsertAs.AboveBelow, false, 1);

        page.FieldRun.CrossReference.Should().Be(
            new CrossReferenceField(CrossRefFieldKind.PageRef, "_Ref1", CrossRefInsertAs.PageNumber, false));
        position.FieldRun.CrossReference.Should().Be(
            new CrossReferenceField(CrossRefFieldKind.NoteRef, "_Ref1", CrossRefInsertAs.AboveBelow, false));
        position.FieldRun.Text.Should().Be("1 above");
    }

    [Fact]
    public void PlanInsertion_CachesRelativePositionTextInFieldRun()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Target"));
        doc.Blocks.Add(new Paragraph("Reference"));

        var plan = CrossReferences.PlanInsertion(
            doc,
            CrossRefType.Bookmark,
            new CrossRefTarget("Target", null, 0),
            CrossRefInsertAs.AboveBelow,
            hyperlink: false,
            sourceBlockIndex: 1);

        plan.FieldRun.Text.Should().Be("above");
        plan.FieldRun.CrossReference!.InsertAs.Should().Be(CrossRefInsertAs.AboveBelow);
    }
}
