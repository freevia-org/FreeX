using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedTextBoxRunContinuityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KnownRunCopyKeepsItsOriginalFrameAndCurrentMirrorEditable(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request());
        var rebuilt = RevisionEditPlanner.CloneRunWithText(f.HostRun, f.HostRun.Text);
        f.Host.Runs[0] = rebuilt;
        rebuilt.Shape.Should().BeSameAs(f.HostRun.Shape); rebuilt.DrawingGroup.Should().BeSameAs(f.HostRun.DrawingGroup);

        Action apply = () => edit.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));

        apply.Should().NotThrow(); f.Target.PlainText.Should().Be("dog");
        if (!grouped) rebuilt.Text.Should().Be("dog");
        edit.Command!.Revert(new OrderedTextBoxFixture.Context(f.Document)); f.Target.PlainText.Should().Be("cat");
        edit.Command.Apply(new OrderedTextBoxFixture.Context(f.Document)); f.Target.PlainText.Should().Be("dog");
        f.Story.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawingAnchorFormattingAndFrameEditsKeepNormalHistoryAcrossRunCopies(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var context = new OrderedTextBoxFixture.Context(f.Document); var bus = new DocumentCommandBus(context);
        var host = DocumentStories.Enumerate(f.Document).Single(story =>
            story.Kind == DocumentStoryKind.HeaderFooter && ReferenceEquals(story.Paragraph, f.Host));
        bus.Execute(new EditStoryParagraphCommand(f.Document, host.Address, paragraph =>
        {
            var source = paragraph.Runs[0];
            var rebuilt = RevisionEditPlanner.CloneRunWithText(source, source.Text);
            rebuilt.Formatting = rebuilt.Formatting with { Bold = true }; paragraph.Runs[0] = rebuilt;
        }, "Format drawing anchor"));
        bus.Execute(FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request()).Command!);
        f.Target.PlainText.Should().Be("dog");
        bus.Undo().Should().BeTrue(); f.Target.PlainText.Should().Be("cat");
        bus.Undo().Should().BeTrue(); f.Host.Runs[0].Formatting.Bold.Should().BeFalse();
        bus.Redo().Should().BeTrue(); f.Host.Runs[0].Formatting.Bold.Should().BeTrue();

        Action redo = () => bus.Redo();

        redo.Should().NotThrow(); f.Target.PlainText.Should().Be("dog");
        f.Host.Runs[0].Shape.Should().BeSameAs(f.HostRun.Shape);
        f.Host.Runs[0].DrawingGroup.Should().BeSameAs(f.HostRun.DrawingGroup);
        f.Story.EnsureValidStructure();
    }
}
