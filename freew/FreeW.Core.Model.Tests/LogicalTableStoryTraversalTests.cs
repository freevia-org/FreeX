namespace FreeW.Core.Model.Tests;

public sealed class LogicalTableStoryTraversalTests
{
    private const TextDocumentStoryTraversalOptions LogicalNested =
        TextDocumentStoryTraversalOptions.LogicalTableReadingOrder
        | TextDocumentStoryTraversalOptions.IncludeNestedTables;

    [Fact]
    public void LogicalReadingOrderIsExplicitAndLeavesPreservedPhysicalPayloadUntouched()
    {
        var (document, cell, continuation) = Document();
        var sourceParagraphs = cell.Paragraphs.ToArray();
        var sourceNested = cell.NestedTables.ToArray();

        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body,
                TextDocumentStoryTraversalOptions.IncludeNestedTables)
            .Select(paragraph => paragraph.PlainText)
            .Should().Equal("first", "last", "nested", "preserved continuation");
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body, LogicalNested)
            .Select(paragraph => paragraph.PlainText)
            .Should().Equal("first", "nested", "last");
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body,
                TextDocumentStoryTraversalOptions.LogicalTableReadingOrder)
            .Select(paragraph => paragraph.PlainText)
            .Should().Equal("first", "last");

        cell.Paragraphs.Should().Equal(sourceParagraphs);
        cell.NestedTables.Should().Equal(sourceNested);
        cell.NestedTableParagraphOffsets.Should().Equal(1);
        continuation.Paragraphs.Single().PlainText.Should().Be("preserved continuation");
        continuation.VerticalMerge.Should().Be(VerticalMergeState.Continue);
    }

    [Fact]
    public void DuplicateSourceOccurrencesKeepTheCallersExistingIdentityPolicy()
    {
        var (document, cell, _) = Document();
        cell.Paragraphs[1] = cell.Paragraphs[0];

        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body,
                LogicalNested | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs)
            .Select(paragraph => paragraph.PlainText)
            .Should().Equal("first", "nested", "first");
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body, LogicalNested)
            .Select(paragraph => paragraph.PlainText)
            .Should().Equal("first", "nested");
        ReadAloudController.ExtractSegments(document).Select(segment => segment.Text)
            .Should().Equal("first", "nested", "first");
    }

    [Fact]
    public void ExcludedNestedTablesDoNotAcquireTheirHintValidation()
    {
        var (document, cell, _) = Document();
        cell.NestedTableParagraphOffsets[0] = 100;
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.Body,
                TextDocumentStoryTraversalOptions.LogicalTableReadingOrder)
            .Select(paragraph => paragraph.PlainText)
            .Should().Equal("first", "last");
        var readNested = () => TextDocumentStoryTraversal.EnumerateParagraphs(document,
            TextDocumentStorySubset.Body, LogicalNested).ToList();
        readNested.Should().Throw<InvalidOperationException>();
        cell.NestedTableParagraphOffsets.Should().Equal(100);
    }

    [Fact]
    public void ReadAloudKeepsItsBodyOnlyScopeAndUsesTheSameOrderForCaretMapping()
    {
        var (document, cell, _) = Document();
        cell.Paragraphs[0].Runs.Add(new Run(string.Empty)
        {
            Shape = new Shape { TextParagraphs = { new Paragraph("unrequested text box") } },
        });
        document.Header = new HeaderFooter("unrequested header");
        document.Footnotes[1] = new Footnote(1, "unrequested note");
        document.Blocks.Add(new Paragraph("after table"));

        ReadAloudController.ExtractSegments(document).Select(segment => segment.Text)
            .Should().Equal("first", "nested", "last", "after table");
        ReadAloudController.MapCaretBlockToSegmentIndex(document, 1).Should().Be(3);
        ReadAloudController.MapCaretBlockToSegmentIndex(document, 2).Should().Be(4);
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public void LogicalNestedWalkRetainsTheBoundedDepthContract(int nestedDepth, bool rejected)
    {
        var root = Table.Create(1, 1);
        var current = root;
        for (var level = 0; level < nestedDepth; level++)
        {
            var child = Table.Create(1, 1);
            current.Rows[0].Cells[0].NestedTables.Add(child);
            current = child;
        }
        var read = () => TextDocumentStoryTraversal.EnumerateBlockParagraphs([root], LogicalNested).ToList();
        if (rejected)
            read.Should().Throw<InvalidOperationException>().WithMessage("Nested body tables are too deep.");
        else
            read().Should().HaveCount(nestedDepth + 1);
        TextDocumentStoryTraversal.EnumerateBlockParagraphs([root],
                TextDocumentStoryTraversalOptions.LogicalTableReadingOrder)
            .Should().HaveCount(1, "excluding nested tables must not enter or validate their depth");
    }

    private static (TextDocument Document, TableCell Owner, TableCell Continuation) Document()
    {
        var document = new TextDocument();
        var outer = Table.Create(2, 1);
        var cell = outer.Rows[0].Cells[0];
        cell.VerticalMerge = VerticalMergeState.Restart;
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph("first"));
        cell.Paragraphs.Add(new Paragraph("last"));
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("nested");
        cell.NestedTables.Add(nested);
        cell.NestedTableParagraphOffsets.Add(1);
        var continuation = outer.Rows[1].Cells[0];
        continuation.VerticalMerge = VerticalMergeState.Continue;
        continuation.Paragraphs[0] = new Paragraph("preserved continuation");
        document.Blocks.Add(outer);
        return (document, cell, continuation);
    }
}
