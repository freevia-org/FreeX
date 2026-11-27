using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterRunOwnershipTests
{
    [Theory]
    [InlineData("apply", false)]
    [InlineData("apply", true)]
    [InlineData("undo", false)]
    [InlineData("undo", true)]
    [InlineData("redo", false)]
    [InlineData("redo", true)]
    public void OrderedRunCommandsRejectUnsupportedAttachmentsBeforeAnyWrite(string phase, bool body)
    {
        var table = Table.Create(1, 1); var p = table.Rows[0].Cells[0].Paragraphs[0]; p.Runs.Add(new Run("source")); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var doc = TextDocument.CreateEmpty(); doc.Header = story; var context = new Context(doc); var callbacks = 0;
        var command = new EditHeaderFooterParagraphCommand(0, true, 0, 0, target => { callbacks++; target.Runs.Clear(); target.Runs.Add(new Run("changed")); });
        if (phase != "apply") command.Apply(context); if (phase == "redo") command.Revert(context);
        var before = p.Runs.ToArray(); var text = p.PlainText; var calls = callbacks;
        if (body) doc.Blocks.Add(table); else doc.Footer = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        var error = Record.Exception(() => { if (phase == "undo") command.Revert(context); else command.Apply(context); });
        p.Runs.Should().Equal(before); p.PlainText.Should().Be(text); callbacks.Should().Be(calls); error.Should().BeOfType<HeaderFooterIntegrityException>().Which.Reason.Should().Be("CrossStoryOwnership");
    }

    [Fact]
    public void LegacyOnlySharedNodesKeepTheExistingBehavior()
    { var p = new Paragraph("source"); var doc = TextDocument.CreateEmpty(); doc.Header = new HeaderFooter(); doc.Header.Paragraphs.Add(p); doc.Blocks.Add(p); var c = new EditHeaderFooterParagraphCommand(0, true, 0, 0, target => target.Runs.Clear()); var context = new Context(doc); c.Apply(context); p.Runs.Should().BeEmpty(); c.Revert(context); p.PlainText.Should().Be("source"); }

    [Theory]
    [InlineData("apply", false)]
    [InlineData("apply", true)]
    [InlineData("undo", false)]
    [InlineData("undo", true)]
    [InlineData("redo", false)]
    [InlineData("redo", true)]
    public void OrderedCoreSplicesRejectUnsupportedAttachmentsBeforeAnyPublication(string phase, bool body)
    {
        var table = Table.Create(1, 1); var p = table.Rows[0].Cells[0].Paragraphs[0]; p.Runs.Add(new Run("source")); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var doc = TextDocument.CreateEmpty(); doc.Header = story; var context = new Context(doc); var callbacks = 0;
        var command = new SpliceHeaderFooterParagraphsCommand(0, true, 0, 0, () => { callbacks++; return new[] { new Paragraph("changed") }; });
        if (phase != "apply") command.Apply(context); if (phase == "redo") command.Revert(context);
        var before = story.Paragraphs.ToArray(); var calls = callbacks;
        if (body) doc.Blocks.Add(table); else doc.Footer = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        var error = Record.Exception(() => { if (phase == "undo") command.Revert(context); else command.Apply(context); });
        story.Paragraphs.Should().Equal(before); table.Rows[0].Cells[0].Paragraphs.Should().Equal(before); callbacks.Should().Be(calls); error.Should().BeOfType<HeaderFooterIntegrityException>().Which.Reason.Should().Be("CrossStoryOwnership");
    }

    [Fact]
    public void SameOrderedStoryAcrossSlotsRemainsOneSharedUndoableGraph()
    {
        var p = new Paragraph("source"); var story = HeaderFooter.FromOrderedBlocks(new Block[] { p }); var doc = TextDocument.CreateEmpty(); doc.Header = doc.Footer = story; var context = new Context(doc); var replacement = new Paragraph("changed"); var callbacks = 0;
        var command = new SpliceHeaderFooterParagraphsCommand(0, true, 0, 0, () => { callbacks++; return new[] { replacement }; }); command.Apply(context); doc.Footer!.Paragraphs.Should().Equal(replacement); command.Revert(context); doc.Footer.Paragraphs.Should().Equal(p); command.Apply(context); doc.Header!.Paragraphs.Should().Equal(replacement); callbacks.Should().Be(1); story.EnsureValidStructure();
    }

    [Fact]
    public void LegacyCoreSpliceStillKeepsItsSharedCellListInSync()
    {
        var table = Table.Create(1, 1); var p = table.Rows[0].Cells[0].Paragraphs[0]; var story = new HeaderFooter { Table = table }; story.Paragraphs.Add(p); var doc = TextDocument.CreateEmpty(); doc.Header = story; doc.Blocks.Add(table); var context = new Context(doc); var replacement = new Paragraph("changed");
        var command = new SpliceHeaderFooterParagraphsCommand(0, true, 0, 0, () => new[] { replacement }); command.Apply(context); table.Rows[0].Cells[0].Paragraphs.Should().Equal(replacement); command.Revert(context); table.Rows[0].Cells[0].Paragraphs.Should().Equal(p); story.HasOrderedBlocks.Should().BeFalse();
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
