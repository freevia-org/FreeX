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

    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
