namespace FreeW.Core.Model.Tests;

public sealed class NoteOrderedStoryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrderedRootsAndLegacyAliasesRetainTheSameParagraphOwners(bool endnote)
    {
        var before = new Paragraph("before"); var after = new Paragraph("after"); var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0].Paragraphs[0]; cell.Runs.Add(new Run("cell"));
        var foot = endnote ? null : Footnote.FromOrderedBlocks(47, [before, table, after]);
        var end = endnote ? Endnote.FromOrderedBlocks(47, [before, table, after]) : null;
        var aliases = endnote ? end!.Content : foot!.Content;
        var story = endnote ? end!.OrderedStory! : foot!.OrderedStory!;
        story.OrderedBlocks.Should().Equal(new Block[] { before, table, after });
        aliases.Should().Equal(new[] { before, cell, after });
        cell.Runs[0].Text = "changed cell"; aliases[1].PlainText.Should().Be("changed cell");
        var retained = aliases.ToArray(); aliases.Clear();
        Action validate = story.EnsureValidStructure;
        validate.Should().Throw<NoteStoryIntegrityException>();
        table.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(cell);
        aliases.AddRange(retained); story.EnsureValidStructure();
        var replacement = DocumentModelCloner.CloneParagraph(cell, RevisionClonePolicy.Preserve);
        table.Rows[0].Cells[0].Paragraphs[0] = replacement;
        validate.Should().Throw<NoteStoryIntegrityException>();
        table.Rows[0].Cells[0].Paragraphs[0] = cell; story.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloneRetainsOrderedModeAndInternalAliasesWithoutSharingMutableNodes(bool endnote)
    {
        var paragraph = new Paragraph { StyleId = "SourceStyle" };
        paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
        var foot = endnote ? null : Footnote.FromOrderedBlocks(47, [table]);
        var end = endnote ? Endnote.FromOrderedBlocks(47, [table]) : null;
        if (endnote) end!.HasAutomaticReferenceMark = false; else foot!.HasAutomaticReferenceMark = false;
        var cloneFoot = endnote ? null : DocumentModelCloner.CloneFootnote(foot!, RevisionClonePolicy.Preserve);
        var cloneEnd = endnote ? DocumentModelCloner.CloneEndnote(end!, RevisionClonePolicy.Preserve) : null;
        var roots = endnote ? cloneEnd!.OrderedBlocks! : cloneFoot!.OrderedBlocks!;
        var aliases = endnote ? cloneEnd!.Content : cloneFoot!.Content;
        var clonedTable = roots.Should().ContainSingle().Which.Should().BeOfType<Table>().Which;
        clonedTable.Should().NotBeSameAs(table); clonedTable.Rows[0].Should().NotBeSameAs(table.Rows[0]);
        var clonedParagraph = clonedTable.Rows[0].Cells[0].Paragraphs.Single();
        aliases.Should().ContainSingle().Which.Should().BeSameAs(clonedParagraph);
        clonedParagraph.Should().NotBeSameAs(paragraph); clonedParagraph.Runs[0].Should().NotBeSameAs(paragraph.Runs[0]);
        clonedParagraph.StyleId.Should().Be("SourceStyle"); clonedParagraph.Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
        clonedParagraph.Runs[0].Text.Should().Be("cached-source"); clonedParagraph.Runs[0].Text = "clone only";
        paragraph.Runs[0].Text.Should().Be("cached-source");
        (endnote ? cloneEnd!.HasAutomaticReferenceMark : cloneFoot!.HasAutomaticReferenceMark).Should().BeFalse();
    }

    [Fact]
    public void CanonicalTraversalHonorsNestedCellOrderAndTheSelectedExpansionOption()
    {
        var before = new Paragraph("before"); var after = new Paragraph("after"); var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph("cell before"));
        cell.Paragraphs.Add(new Paragraph("cell after")); var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("nested"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        var note = Footnote.FromOrderedBlocks(47, [before, table, after]);
        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("before", "cell before", "nested", "cell after", "after");
        var document = TextDocument.CreateEmpty(); document.Footnotes[47] = note;
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Footnotes)
            .Select(paragraph => paragraph.PlainText).Should().Equal("before", "cell before", "cell after", "after");
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Footnotes,
            TextDocumentStoryTraversalOptions.IncludeNestedTables).Should().Equal(note.Content);
    }

    [Fact]
    public void LegacyEmptyAndParagraphOnlyNotesKeepTheirAppendableConstruction()
    {
        var foot = new Footnote(47); var end = new Endnote(48);
        foot.Content.Should().BeEmpty(); end.Content.Should().BeEmpty();
        foot.Content.Add(new Paragraph("first")); foot.Content.AddRange([new Paragraph("second")]);
        end.Content.Add(new Paragraph("end"));
        foot.HasOrderedBlocks.Should().BeFalse(); end.HasOrderedBlocks.Should().BeFalse();
        foot.OrderedBlocks.Should().BeNull(); end.OrderedBlocks.Should().BeNull();
        foot.Content.Select(paragraph => paragraph.PlainText).Should().Equal("first", "second");
        end.Content[0].PlainText.Should().Be("end");
    }
}
