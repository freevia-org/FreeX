using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ParagraphOwnerGuardedFontCommandTests
{
    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    public void StaleContainerRefusesCompoundUndoBeforeAnUnrelatedSiblingIsReverted(string surface)
    {
        var document = new TextDocument();
        var unrelated = new Paragraph("Unrelated source"); document.Blocks.Add(unrelated);
        var source = new Paragraph("Font source");
        var originalFont = source.Runs[0].Formatting;
        var afterFont = originalFont with { FontSizePt = 19 };
        var originalParagraph = unrelated.Formatting;
        var afterParagraph = originalParagraph with { Alignment = TextAlignment.Center };
        // These legacy commands snapshot the prior run objects. A rebuild replaces runs; it must
        // not mutate a run also held by that prior snapshot (the native font payload clones too).
        Action<Paragraph> rebuild = paragraph =>
        {
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("Font source", afterFont));
        };
        Table? table = null; HeaderFooter? header = null;
        ParagraphFormattingTarget owner;
        IDocumentCommand edit;
        if (surface == "cell")
        {
            table = TableWith(source); document.Blocks.Add(table);
            owner = ParagraphFormattingTarget.ForCell(document, 1, 0, 0, 0, source);
            edit = new ReplaceCellParagraphRunsCommand(1, 0, 0, 0, rebuild);
        }
        else
        {
            header = HeaderFooter.FromOrderedBlocks([source]); document.Header = header;
            owner = ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, 0, 0, source);
            edit = new EditHeaderFooterParagraphCommand(0, true, 0, 0, rebuild);
        }
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var bus = session.Commands;
        bus.Execute(new CompositeDocumentCommand("Font and paragraph", [
            new ParagraphOwnerGuardedFontCommand(document, owner, edit),
            new SetParagraphFormattingCommand(0, afterParagraph)]));
        source.Runs[0].Formatting.Should().Be(afterFont); unrelated.Formatting.Should().Be(afterParagraph);

        // Preserve the actual paragraph while replacing its enclosing root. A source-only identity
        // check would miss this; a missing composite preflight would already revert the last child.
        if (surface == "cell") document.Blocks[1] = TableWith(source);
        else document.Header = HeaderFooter.FromOrderedBlocks([source]);
        owner.IsCurrent.Should().BeFalse();
        Action undo = () => bus.Undo();
        undo.Should().Throw<InvalidOperationException>();
        unrelated.Formatting.Should().Be(afterParagraph, "every guarded child is checked before any sibling Undo writes");
        source.Runs[0].Formatting.Should().Be(afterFont);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();

        if (surface == "cell") document.Blocks[1] = table!;
        else document.Header = header;
        owner.IsCurrent.Should().BeTrue();
        bus.Undo(); unrelated.Formatting.Should().Be(originalParagraph); source.Runs[0].Formatting.Should().Be(originalFont);
        bus.Redo(); unrelated.Formatting.Should().Be(afterParagraph); source.Runs[0].Formatting.Should().Be(afterFont);
    }

    [Fact]
    public void RecordedSourceCommandsCannotBeWrappedAndLoseTheirReplayProtocol()
    {
        var document = new TextDocument(); var source = new Paragraph("Source"); document.Blocks.Add(source);
        var owner = ParagraphFormattingTarget.ForBody(document, 0, source);
        var recorded = new SourceBoundParagraphFormattingCommand(owner, source.Formatting with { Alignment = TextAlignment.Center });

        Action wrap = () => new ParagraphOwnerGuardedFontCommand(document, owner, recorded);

        wrap.Should().Throw<ArgumentException>();
        source.Formatting.Alignment.Should().Be(TextAlignment.Left);
    }

    private static Table TableWith(Paragraph source)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(source); return table;
    }
}
