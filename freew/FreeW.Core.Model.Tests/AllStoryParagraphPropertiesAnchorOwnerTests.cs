namespace FreeW.Core.Model.Tests;

public sealed class AllStoryParagraphPropertiesAnchorOwnerTests
{
    [Theory]
    [InlineData("body-shape")]
    [InlineData("body-group")]
    [InlineData("header-ordered-shape")]
    public void EqualDataAnchorControlReplacementCannotInheritCapturedPropertiesAuthority(string surface)
    {
        var document = new TextDocument();
        var previous = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        var current = previous with { SpaceAfterPt = 24 };
        var revision = new ParagraphFormatRevision(previous, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Normal") };
        var source = new Paragraph("Shape source") { StyleId = "Heading1", Formatting = current, ParagraphFormatRevision = revision };
        var sourceRun = source.Runs.Single(); var sourceRunFormatting = sourceRun.Formatting;
        var shape = new Shape(ShapeKind.TextBox, 120, 40, "#FFFFFF"); shape.TextParagraphs.Add(source);
        var group = new DrawingGroup(); group.Children.Add(shape);
        var anchor = surface == "body-group" ? Run.FromDrawingGroup(group) : Run.FromShape(shape);
        var control = new ContentControl(ContentControlKind.RichText, Tag: "anchor"); anchor.Control = control;
        var host = new Paragraph { Runs = { anchor } };
        HeaderFooter? story = null;
        if (surface == "header-ordered-shape")
        {
            document.Blocks.Add(new Paragraph("Unrelated body"));
            story = HeaderFooter.FromOrderedBlocks([host]); document.FinalSectionHeadersFooters.Header = story; story.EnsureValidStructure();
        }
        else document.Blocks.Add(host);
        HeaderFooter.ValidateOrderedDocumentOwnership(document);
        var entry = RevisionList.Enumerate(document).Should().ContainSingle(item => item.Target == RevisionEntryTarget.ParagraphProperties).Which;
        entry.Paragraph.Should().BeSameAs(source); RevisionList.IsCurrent(document, entry).Should().BeTrue();
        var commands = new DocumentCommandBus(new Context(document)); var before = commands.GetCommittedState(); var changed = 0;
        commands.Changed += () => changed++; var receipts = new List<DocumentCommittedTransition>();
        using var observer = commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);

        var replacement = control with { }; replacement.Should().Be(control).And.NotBeSameAs(control); anchor.Control = replacement;
        RevisionList.IsCurrent(document, entry).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(commands, document, entry).Should().BeFalse();
        source.ParagraphFormatRevision.Should().BeSameAs(revision); source.Formatting.Should().BeSameAs(current); source.StyleId.Should().Be("Heading1");
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun); sourceRun.Formatting.Should().BeSameAs(sourceRunFormatting);
        host.Runs.Should().ContainSingle().Which.Should().BeSameAs(anchor); anchor.Control.Should().BeSameAs(replacement);
        shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(source); group.Children.Should().ContainSingle().Which.Should().BeSameAs(shape);
        if (story is not null) document.FinalSectionHeadersFooters.Header.Should().BeSameAs(story);
        changed.Should().Be(0); receipts.Should().BeEmpty(); commands.CanUndo.Should().BeFalse(); commands.CanRedo.Should().BeFalse();
        commands.GetCommittedState().Identity.Should().Be(before.Identity);

        anchor.Control = control; RevisionList.IsCurrent(document, entry).Should().BeTrue();
        RevisionList.IsSameTarget(entry, RevisionList.Enumerate(document).Single(item => item.Target == RevisionEntryTarget.ParagraphProperties)).Should().BeTrue();
        RevisionResolutionCoordinator.Reject(commands, document, entry).Should().BeTrue(); source.ParagraphFormatRevision.Should().BeNull();
        source.Formatting.Should().BeSameAs(previous); source.StyleId.Should().Be("Normal");
        commands.Undo().Should().BeTrue(); source.ParagraphFormatRevision.Should().BeSameAs(revision); source.Formatting.Should().BeSameAs(current); source.StyleId.Should().Be("Heading1");
        commands.Redo().Should().BeTrue(); source.ParagraphFormatRevision.Should().BeNull(); source.Formatting.Should().BeSameAs(previous); source.StyleId.Should().Be("Normal");
        source.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun); anchor.Control.Should().BeSameAs(control); changed.Should().Be(3);
        receipts.Select(receipt => receipt.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
