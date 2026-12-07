namespace FreeW.Core.Model.Tests;

public sealed class DocumentOrphanResourcePlanTests
{
    [Fact]
    public void PurePlanAndLegacyPruningUseDictionaryKeysRatherThanObjectIds()
    {
        var document = Document(); var footnote = new Footnote(70, "Footnote source");
        var endnote = new Endnote(80, "Endnote source"); var comment = new Comment(90, "Comment source");
        document.Footnotes[7] = footnote; document.Endnotes[8] = endnote; document.Comments[9] = comment;

        var plan = ReadInternalPlan(document);

        plan.Footnotes.Should().Equal(7); plan.Endnotes.Should().Equal(8); plan.Comments.Should().Equal(9);
        document.Footnotes[7].Should().BeSameAs(footnote); document.Endnotes[8].Should().BeSameAs(endnote);
        document.Comments[9].Should().BeSameAs(comment);
        Action mutateSnapshot = () => ((IList<int>)plan.Comments)[0] = 123;
        mutateSnapshot.Should().Throw<NotSupportedException>();
        DocumentInspector.PruneOrphanedNoteAndCommentAnchors(document);
        document.Footnotes.Should().BeEmpty(); document.Endnotes.Should().BeEmpty(); document.Comments.Should().BeEmpty();
        footnote.Id.Should().Be(70); endnote.Id.Should().Be(80); comment.Id.Should().Be(90);
    }

    [Theory]
    [InlineData("body")]
    [InlineData("header")]
    [InlineData("nested")]
    [InlineData("footnote")]
    public void ExistingCanonicalWalkKeepsAnchorsAcrossItsAuthoredStores(string store)
    {
        var document = Document(); var kept = new Comment(7, "Anchored source");
        var removed = new Comment(8, "Unreferenced source"); document.Comments[7] = kept; document.Comments[8] = removed;
        var anchor = new Paragraph(); anchor.Runs.Add(new Run("Anchor") { CommentId = 7 });
        if (store == "body") document.Blocks.Add(anchor);
        else if (store == "header") document.Header = HeaderFooter.FromOrderedBlocks([TableWith(anchor), new Paragraph("Tail")]);
        else if (store == "nested")
        {
            var root = TableWith(new Paragraph("Before"), new Paragraph("After"));
            root.Rows[0].Cells[0].NestedTables.Add(TableWith(anchor));
            root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        }
        else
        {
            var note = new Footnote(55, ""); note.Content.Clear(); note.Content.Add(anchor); document.Footnotes[55] = note;
            ((Paragraph)document.Blocks[0]).Runs.Add(new Run("") { FootnoteId = 55 });
        }

        var plan = ReadInternalPlan(document);

        plan.Comments.Should().Equal(8); plan.Footnotes.Should().BeEmpty();
        DocumentInspector.PruneOrphanedNoteAndCommentAnchors(document);
        document.Comments[7].Should().BeSameAs(kept); document.Comments.Should().NotContainKey(8);
        anchor.Runs[0].CommentId.Should().Be(7);
    }

    [Fact]
    public void PlanPreservesTheExistingSinglePassPolicyForAnchorsInsideARemovedNote()
    {
        var document = Document(); var comment = new Comment(7, "Nested note annotation"); document.Comments[7] = comment;
        var note = new Footnote(8, ""); note.Content.Clear();
        var anchor = new Paragraph(); anchor.Runs.Add(new Run("Anchor") { CommentId = 7 }); note.Content.Add(anchor);
        document.Footnotes[8] = note;

        var plan = ReadInternalPlan(document);

        plan.Footnotes.Should().Equal(8); plan.Comments.Should().BeEmpty();
        DocumentInspector.PruneOrphanedNoteAndCommentAnchors(document);
        document.Footnotes.Should().BeEmpty(); document.Comments[7].Should().BeSameAs(comment);
    }

    // The production helper is deliberately internal to Core and its Presentation friend.
    // Inspect its actual snapshot without widening either shipped API or assembly friendship.
    private static (IReadOnlyList<int> Footnotes, IReadOnlyList<int> Endnotes, IReadOnlyList<int> Comments)
        ReadInternalPlan(TextDocument document)
    {
        var method = typeof(DocumentInspector).GetMethod("FindOrphanedResourceIds",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var value = method.Invoke(null, [document])!;
        IReadOnlyList<int> Read(string name) =>
            (IReadOnlyList<int>)value.GetType().GetProperty(name)!.GetValue(value)!;
        return (Read("Footnotes"), Read("Endnotes"), Read("Comments"));
    }

    private static TextDocument Document()
    { var document = new TextDocument(); document.Blocks.Add(new Paragraph("Source")); return document; }
    private static Table TableWith(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.AddRange(paragraphs); return table; }
}
