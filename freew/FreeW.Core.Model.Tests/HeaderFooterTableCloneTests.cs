namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterTableCloneTests
{
    private const string DateXml = "2026-01-01T00:00:00Z";

    [Theory]
    [InlineData(RevisionClonePolicy.Preserve)]
    [InlineData(RevisionClonePolicy.Strip)]
    public void CloneTable_RepeatingRowFlagSurvivesExistingBlockClonePolicy(RevisionClonePolicy policy)
    {
        var source = Table.Create(2, 1);
        source.Rows[0].IsRepeatingHeader = true;
        var clone = (Table)DocumentModelCloner.CloneBlock(source, policy);
        clone.Rows.Select(row => row.IsRepeatingHeader).Should().Equal(true, false);
        clone.Rows[0].IsRepeatingHeader = false;
        source.Rows[0].IsRepeatingHeader.Should().BeTrue();
    }

    [Theory]
    [InlineData(RevisionClonePolicy.Preserve)]
    [InlineData(RevisionClonePolicy.Strip)]
    public void Clone_PreservesTableMetadataNestedAliasesAndFlatOrder(RevisionClonePolicy policy)
    {
        var source = Story();
        var outer = source.Table!.Rows[0].Cells[0].Paragraphs[0];
        var nested = source.Table.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0];
        var extra = new Paragraph("legacy extra");
        // The compatibility projection's order is retained, not regenerated from table geometry.
        source.Paragraphs.Clear();
        source.Paragraphs.AddRange([nested, extra, outer, source.Table.Rows[0].Cells[1].Paragraphs[0]]);

        var clone = DocumentModelCloner.CloneHeaderFooter(source, policy)!;

        AssertGraph(source, clone);
        clone.Paragraphs.Select(p => p.PlainText).Should().Equal(source.Paragraphs.Select(p => p.PlainText));
        var table = clone.Table!;
        var clonedOuter = table.Rows[0].Cells[0].Paragraphs[0];
        var clonedNested = table.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0];
        clone.Paragraphs[0].Should().BeSameAs(clonedNested);
        clone.Paragraphs[2].Should().BeSameAs(clonedOuter);
        clone.Paragraphs[1].Should().NotBeSameAs(extra);
        table.FloatingPosition.Should().Be(source.Table.FloatingPosition);
        table.DefaultCellMargins.Should().Be(source.Table.DefaultCellMargins);
        table.Borders.Should().Be(source.Table.Borders);
        table.Rows[0].IsRepeatingHeader.Should().BeTrue();
        table.Rows[0].HeightPt.Should().Be(29);
        table.Rows[0].Cells[0].ShadingColorHex.Should().Be("#AABBCC");
        table.Rows[0].Cells[0].Margins.Should().Be(source.Table.Rows[0].Cells[0].Margins);
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1);
        table.Rows[0].Cells[0].NestedTables[0].ColumnWidthsPt.Should().Equal(73);
        var expected = policy == RevisionClonePolicy.Preserve ? RevisionKind.Inserted : RevisionKind.None;
        table.Rows[0].RowRevision.Should().Be(expected);
        clonedOuter.MarkRevision.Should().Be(expected);
        clonedOuter.Runs[0].Revision.Should().Be(expected);
        clonedNested.Runs[0].Revision.Should().Be(expected);
        clonedOuter.Runs[0].RevisionAuthor.Should().Be(policy == RevisionClonePolicy.Preserve ? "Reviewer" : null);
        clonedOuter.Runs[0].FormatRevision.Should().Be(policy == RevisionClonePolicy.Preserve ? outer.Runs[0].FormatRevision : null);
        clonedNested.Runs[0].ComplexField!.Instruction.Should().Be(" REF Total ");

        clonedOuter.Runs[0].Text = "changed";
        clonedNested.Runs[0].Text = "changed nested";
        table.ColumnWidthsPt[0] = 999;
        table.Rows[0].Cells[0].NestedTableParagraphOffsets[0] = 0;
        extra.Runs[0].Text = "changed source";
        outer.PlainText.Should().Be("outer");
        nested.PlainText.Should().Be("nested");
        source.Table.ColumnWidthsPt[0].Should().Be(120);
        source.Table.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1);
        clone.Paragraphs[1].PlainText.Should().Be("legacy extra");
    }

    [Theory]
    [InlineData(RevisionClonePolicy.Preserve)]
    [InlineData(RevisionClonePolicy.Strip)]
    public void Clone_AllSixSlotsAndSectionBreaksRetainOwnedTables(RevisionClonePolicy policy)
    {
        var slots = Slots();
        var clone = DocumentModelCloner.CloneSectionHeadersFooters(slots, policy);
        foreach (var pair in Enumerate(slots).Zip(Enumerate(clone)))
            AssertGraph(pair.First!, pair.Second!);

        var sectionParagraph = new Paragraph("section")
        {
            SectionBreak = new Section(new PageSettings()) { HeadersFooters = slots }
        };
        var document = new TextDocument();
        document.Blocks.Add(sectionParagraph);
        var block = (Paragraph)DocumentModelCloner.CloneBlocks(document, policy).Single();
        foreach (var pair in Enumerate(slots).Zip(Enumerate(block.SectionBreak!.HeadersFooters)))
            AssertGraph(pair.First!, pair.Second!);
    }

    [Fact]
    public void Compare_TableHeaderIsClonedThroughWithCellAliasesAndStrippedRevisions()
    {
        var original = new TextDocument();
        var revised = new TextDocument();
        original.Blocks.Add(new Paragraph("body"));
        revised.Blocks.Add(new Paragraph("body"));
        revised.FinalSectionHeadersFooters.Header = Story();

        var compared = DocumentCompare.Compare(original, revised, "Reviewer", DateXml);

        var clone = compared.FinalSectionHeadersFooters.Header!;
        AssertGraph(revised.FinalSectionHeadersFooters.Header, clone);
        clone.Table!.Rows[0].RowRevision.Should().Be(RevisionKind.None);
        clone.Paragraphs[0].Runs[0].Revision.Should().Be(RevisionKind.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Merge_TableFieldsAndPromptsAreEvaluatedOnceInEverySlotAndSection(bool sectionBreak)
    {
        var template = new TextDocument();
        var slots = Slots();
        foreach (var story in Enumerate(slots))
        {
            story!.Paragraphs[0].Runs.Clear();
            story.Paragraphs[0].Runs.Add(Run.ComplexFieldRun(" MERGEFIELD Name ", "cached"));
            story.Paragraphs[0].Runs.Add(Run.ComplexFieldRun(" FILLIN \"Outer\" ", "cached"));
            story.Paragraphs[1].Runs.Clear();
            story.Paragraphs[1].Runs.Add(Run.ComplexFieldRun(" FILLIN \"Nested\" ", "cached"));
        }
        if (sectionBreak)
            template.Blocks.Add(new Paragraph("section") { SectionBreak = new Section(new PageSettings()) { HeadersFooters = slots } });
        else
            Assign(slots, template.FinalSectionHeadersFooters);
        var calls = new List<string>();
        var state = new MergeState
        {
            RecordPromptResolver = (prompt, _) => { calls.Add(prompt.Key); return "«Other»"; }
        };
        var row = new Dictionary<string, string> { ["Name"] = "«Other»", ["Other"] = "must not substitute twice" };

        var merged = MailMerge.MergeRecordWithRules(template, row, state, recordIndex: 1);

        var output = sectionBreak ? ((Paragraph)merged.Blocks[0]).SectionBreak!.HeadersFooters : merged.FinalSectionHeadersFooters;
        calls.Should().Equal(Enumerable.Range(0, 6).SelectMany(_ => new[] { "Outer", "Nested" }));
        foreach (var pair in Enumerate(slots).Zip(Enumerate(output)))
        {
            AssertGraph(pair.First!, pair.Second!);
            pair.Second!.Paragraphs[0].PlainText.Should().Be("«Other»«Other»");
            pair.Second.Paragraphs[1].PlainText.Should().Be("«Other»");
            pair.Second.Paragraphs.Take(2).SelectMany(p => p.Runs).Should().OnlyContain(run => run.ComplexField == null);
            pair.Second.Table!.Rows[0].IsRepeatingHeader.Should().BeTrue();
            pair.First!.Paragraphs[0].Runs[0].ComplexField.Should().NotBeNull();
            pair.First.Paragraphs[0].Runs[0].Text.Should().Be("cached");
        }
    }

    [Theory]
    [InlineData("header-nested", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("body-nested", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("header-nested-deep", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("body-nested-deep", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("header-cell", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("body-cell", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("plain", null, true, "5 janvier 2026 | 1.50")]
    [InlineData("header-nested", "de-DE", true, "5 Januar 2026 | 1.50")]
    [InlineData("header-nested", null, false, "5 January 2026 | 15.00")]
    public void Merge_NestedTableFieldKeepsOwningStyleLanguage(
        string placement, string? directLanguage, bool styled, string expected)
    {
        var template = new TextDocument { DefaultRun = RunFormatting.Default with { LanguageTag = "en-US" } };
        template.Styles["StoryLanguage"] = new DocumentStyle
        {
            Id = "StoryLanguage", Name = "Story language", Run = new RunFormatting { LanguageTag = "fr-FR" }
        };
        var source = Story();
        var paragraph = placement == "plain" ? new Paragraph()
            : placement.Contains("nested") ? source.Paragraphs[1] : source.Paragraphs[0];
        if (placement.EndsWith("deep"))
        {
            var cell = source.Table!.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0];
            var nested = Table.Create(1, 1);
            cell.NestedTables.Add(nested);
            cell.NestedTableParagraphOffsets.Add(1);
            paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
            source.Paragraphs.Clear();
            source.Paragraphs.AddRange(TableParagraphs(source.Table));
        }
        paragraph.StyleId = styled ? "StoryLanguage" : null;
        paragraph.Runs.Clear();
        var formatting = RunFormatting.Default with { LanguageTag = directLanguage };
        paragraph.Runs.Add(Run.ComplexFieldRun(" MERGEFIELD When \\@ \"d MMMM yyyy\" ", "cached", formatting: formatting));
        paragraph.Runs.Add(new Run(" | "));
        paragraph.Runs.Add(Run.ComplexFieldRun(" MERGEFIELD Price \\# \"0.00\" ", "cached", formatting: formatting));
        var sourceIndex = TableParagraphs(source.Table!).ToList().IndexOf(paragraph);
        if (placement == "plain") template.Blocks.Add(paragraph);
        else if (placement.StartsWith("body")) template.Blocks.Add(source.Table!);
        else template.FinalSectionHeadersFooters.Header = source;

        var merged = MailMerge.MergeRecordWithRules(template,
            new Dictionary<string, string> { ["When"] = "2026-01-05", ["Price"] = "1,5" }, new MergeState(), 1);

        var result = placement == "plain" ? (Paragraph)merged.Blocks[0]
            : TableParagraphs(placement.StartsWith("body") ? (Table)merged.Blocks[0]
                : merged.FinalSectionHeadersFooters.Header!.Table!).ElementAt(sourceIndex);
        result.PlainText.Should().Be(expected);
        paragraph.Runs[0].Text.Should().Be("cached");
        paragraph.Runs[0].ComplexField.Should().NotBeNull();
        paragraph.Runs[2].ComplexField.Should().NotBeNull();
    }

    [Fact]
    public void CloneAndMerge_PlainAndNullStoriesKeepExistingBehavior()
    {
        var source = new HeaderFooter("«Name»");
        source.Paragraphs.Add(new Paragraph());
        var clone = DocumentModelCloner.CloneHeaderFooter(source, RevisionClonePolicy.Preserve)!;
        clone.Table.Should().BeNull();
        clone.Paragraphs.Should().HaveCount(2);
        clone.Paragraphs[0].Should().NotBeSameAs(source.Paragraphs[0]);
        clone.Paragraphs[1].Runs.Should().BeEmpty();
        DocumentModelCloner.CloneHeaderFooter(null, RevisionClonePolicy.Preserve).Should().BeNull();
        var document = new TextDocument();
        document.FinalSectionHeadersFooters.Header = source;
        var merged = MailMerge.MergeRecordWithRules(document, new Dictionary<string, string> { ["Name"] = "Recipient" }, new MergeState(), 1);
        merged.FinalSectionHeadersFooters.Header!.PlainText.Should().Be("Recipient\n");
        merged.FinalSectionHeadersFooters.Header.Table.Should().BeNull();
        merged.FinalSectionHeadersFooters.Footer.Should().BeNull();
        source.PlainText.Should().Be("«Name»\n");
    }

    private static HeaderFooter Story()
    {
        var table = Table.Create(1, 2);
        table.ColumnWidthsPt.AddRange([120, 160]);
        table.FloatingPosition = new TableFloatingPosition(VerticalAnchor: TableVerticalAnchor.Text, VerticalOffsetPt: 1);
        table.DefaultCellMargins = new TableCellMargins(2, 3, 4, 5);
        table.Borders = new TableBorders { Bottom = new TableBorderEdge(BorderLineStyle.Double, "112233", 1) };
        var row = table.Rows[0];
        row.IsRepeatingHeader = true;
        row.HeightPt = 29;
        row.RowRevision = RevisionKind.Inserted;
        row.RowRevisionAuthor = "Reviewer";
        row.RowRevisionDateXml = DateXml;
        var cell = row.Cells[0];
        cell.ShadingColorHex = "#AABBCC";
        cell.Margins = new TableCellMargins(1, 2, 3, 4);
        var outer = cell.Paragraphs[0];
        outer.Runs.Add(TrackedRun("outer"));
        outer.MarkRevision = RevisionKind.Inserted;
        var nested = Table.Create(1, 1);
        nested.ColumnWidthsPt.Add(73);
        var run = TrackedRun("nested");
        run.ComplexField = Run.ComplexFieldRun(" REF Total ", "nested").ComplexField;
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(run);
        cell.NestedTables.Add(nested);
        cell.NestedTableParagraphOffsets.Add(1);
        row.Cells[1].Paragraphs[0].Runs.Add(new Run("right"));
        var story = new HeaderFooter { Table = table };
        story.Paragraphs.AddRange([outer, nested.Rows[0].Cells[0].Paragraphs[0], row.Cells[1].Paragraphs[0]]);
        return story;
    }

    private static Run TrackedRun(string text) => new(text)
    {
        Revision = RevisionKind.Inserted,
        RevisionAuthor = "Reviewer",
        RevisionDateXml = DateXml,
        FormatRevision = new FormatRevision(RunFormatting.Default, "Reviewer", DateXml)
    };

    private static SectionHeadersFooters Slots() => new()
    {
        Header = Story(), Footer = Story(), EvenHeader = Story(), EvenFooter = Story(), FirstHeader = Story(), FirstFooter = Story()
    };

    private static IEnumerable<HeaderFooter?> Enumerate(SectionHeadersFooters slots) =>
        [slots.Header, slots.Footer, slots.EvenHeader, slots.EvenFooter, slots.FirstHeader, slots.FirstFooter];

    private static void Assign(SectionHeadersFooters source, SectionHeadersFooters target)
    {
        target.Header = source.Header; target.Footer = source.Footer;
        target.EvenHeader = source.EvenHeader; target.EvenFooter = source.EvenFooter;
        target.FirstHeader = source.FirstHeader; target.FirstFooter = source.FirstFooter;
    }

    private static void AssertGraph(HeaderFooter source, HeaderFooter clone)
    {
        clone.Should().NotBeSameAs(source);
        clone.Table.Should().NotBeNull().And.NotBeSameAs(source.Table);
        var sourceParagraphs = TableParagraphs(source.Table!).ToArray();
        var clonedParagraphs = TableParagraphs(clone.Table!).ToArray();
        clonedParagraphs.Should().HaveCount(sourceParagraphs.Length);
        foreach (var pair in sourceParagraphs.Zip(clonedParagraphs))
        {
            pair.Second.Should().NotBeSameAs(pair.First);
            var flatIndex = source.Paragraphs.IndexOf(pair.First);
            if (flatIndex >= 0) clone.Paragraphs[flatIndex].Should().BeSameAs(pair.Second);
        }
        clone.Table!.Rows[0].Should().NotBeSameAs(source.Table!.Rows[0]);
        clone.Table.Rows[0].Cells[0].Should().NotBeSameAs(source.Table.Rows[0].Cells[0]);
        clone.Table.Rows[0].Cells[0].NestedTables[0].Should().NotBeSameAs(source.Table.Rows[0].Cells[0].NestedTables[0]);
    }

    private static IEnumerable<Paragraph> TableParagraphs(Table table)
    {
        foreach (var cell in table.Rows.SelectMany(row => row.Cells))
        {
            foreach (var paragraph in cell.Paragraphs) yield return paragraph;
            foreach (var nested in cell.NestedTables)
                foreach (var paragraph in TableParagraphs(nested)) yield return paragraph;
        }
    }
}
