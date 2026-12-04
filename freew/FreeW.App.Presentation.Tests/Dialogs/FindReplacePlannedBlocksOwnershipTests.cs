using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FindReplacePlannedBlocksOwnershipTests
{
    [Fact]
    public void MutatingDetachedPlannedBlocksCannotChangeThePendingCommandOrItsUndoRedo()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var markerFormat = new RunFormatting { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var textFormat = new RunFormatting { FontSizePt = 20, ColorHex = "#235F91" };
        var marker = new Run(string.Empty, markerFormat)
        { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "MarkerCharacter" };
        var paragraph = new Paragraph { MarkFormatting = textFormat };
        paragraph.Runs.Add(marker); paragraph.Runs.Add(new Run("target", textFormat)); document.Blocks.Add(paragraph);
        var command = FindReplaceBodyPlanner.PlanReplaceAll(document,
            new FindReplaceReplaceRequest("target", "done", new FindReplaceSearchOptions()));
        command.ReplacedCount.Should().Be(1);
        var snapshot = command.SnapshotPlannedBlocks();
        var detached = snapshot.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        detached.Should().NotBeSameAs(paragraph); detached.PlainText.Should().Be("done");
        var collection = snapshot.Should().BeAssignableTo<IList<Block>>().Which;
        collection.IsReadOnly.Should().BeTrue();
        Action add = () => collection.Add(new Paragraph("unexpected")); add.Should().Throw<NotSupportedException>();
        detached.Runs[0].Text = "snapshot mark"; detached.Runs[0].NoteReferenceMark = null;
        detached.Runs[0].StyleId = null; detached.Runs[0].Formatting = RunFormatting.Default;
        detached.Runs[1].Text = "snapshot text"; detached.MarkFormatting = RunFormatting.Default;
        paragraph.PlainText.Should().Be("target"); marker.NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);

        var second = command.SnapshotPlannedBlocks().Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        AssertPlanned(second);
        var context = new Context(document);
        command.Apply(context); AssertPlanned(document.Blocks.Single().Should().BeOfType<Paragraph>().Which);
        second.Runs.Clear(); // Even a snapshot retained past Apply cannot mutate the adopted command graph.
        AssertPlanned(document.Blocks.Single().Should().BeOfType<Paragraph>().Which);
        command.Revert(context); document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        paragraph.PlainText.Should().Be("target"); paragraph.Runs[0].Should().BeSameAs(marker);
        command.Apply(context); AssertPlanned(document.Blocks.Single().Should().BeOfType<Paragraph>().Which);

        void AssertPlanned(Paragraph current)
        {
            current.PlainText.Should().Be("done"); current.MarkFormatting.Should().Be(textFormat);
            current.Runs.Should().HaveCount(2); current.Runs[0].Text.Should().BeEmpty();
            current.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
            current.Runs[0].StyleId.Should().Be("MarkerCharacter"); current.Runs[0].Formatting.Should().Be(markerFormat);
            current.Runs[1].Formatting.Should().Be(textFormat);
        }
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
}
