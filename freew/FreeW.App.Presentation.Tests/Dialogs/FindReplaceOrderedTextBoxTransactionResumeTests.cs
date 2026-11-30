using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedTextBoxTransactionResumeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrameResumeFollowsItsCurrentOrdinalAndRefusesAReplacedSlot(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request());
        f.Document.Blocks.Insert(0, new Paragraph { Runs = { Run.FromShape(Shape.TextBoxWith("earlier", 80, 40)) } });
        edit.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));
        var current = DocumentStories.Enumerate(f.Document).Single(story => ReferenceEquals(story.Paragraph, f.Target));
        var resume = edit.Resume(); resume.Address.Should().Be(current.Address); resume.Offset.Should().Be(3);
        f.Document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("replacement")]);
        Action staleResume = () => edit.Resume(); staleResume.Should().Throw<HeaderFooterIntegrityException>();
        f.Target.PlainText.Should().Be("dog"); f.Document.Header.PlainText.Should().Be("replacement");
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FrameCompositeHistoryPreflightsStaleOwnersAndKeepsValidUndoRedo(bool grouped, bool stale)
    {
        var f = OrderedTextBoxFixture.Create(grouped); var footer = new Paragraph("cat");
        f.Document.Footer = HeaderFooter.FromOrderedBlocks([footer]);
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document)); bus.BeginUndoGroup();
        FindReplaceStoryPlanner.ReplaceAll(f.Document, OrderedTextBoxFixture.Request(), bus.Execute).Should().Be(2);
        bus.CommitUndoGroup("Replace All");
        if (stale)
        {
            if (grouped) f.HostRun.DrawingGroup = OrderedTextBoxFixture.GroupOf(f.Shape);
            else f.HostRun.Shape = Shape.TextBoxWith("dog", 80, 40);
            var run = footer.Runs.Single(); var notifications = 0; bus.Changed += () => notifications++;
            Action undo = () => bus.Undo(); undo.Should().Throw<HeaderFooterIntegrityException>();
            footer.PlainText.Should().Be("dog"); footer.Runs.Single().Should().BeSameAs(run);
            bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
            if (grouped) f.HostRun.DrawingGroup = f.Group; else f.HostRun.Shape = f.Shape;
        }
        bus.Undo().Should().BeTrue(); footer.PlainText.Should().Be("cat"); f.Target.PlainText.Should().Be("cat");
        bus.Redo().Should().BeTrue(); footer.PlainText.Should().Be("dog"); f.Target.PlainText.Should().Be("dog");
        f.Story.EnsureValidStructure();
    }
}
