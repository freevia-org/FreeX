using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedTextBoxExecutionPolicyTests
{
    public static IEnumerable<object[]> LateLocks()
    {
        foreach (var grouped in new[] { false, true })
        foreach (var format in new[] { false, true })
        foreach (var mode in new[] { ContentControlLockMode.ContentLocked, ContentControlLockMode.ControlAndContentLocked })
            yield return [grouped, format, mode];
    }
    [Theory]
    [MemberData(nameof(LateLocks))]
    public void CurrentInlineContentLockRefusesAPreviouslyPlannedEditWithoutHistoryOrFormatting(
        bool grouped, bool format, ContentControlLockMode mode)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request(format));
        edit.Command.Should().NotBeNull();
        var source = f.Target.Runs.Single(); var control = new ContentControl(ContentControlKind.PlainText, Tag: "current-source", LockMode: mode);
        source.Control = control;
        var context = new OrderedTextBoxFixture.Context(f.Document); var available = edit.Command!.HasEffect(context);
        var bus = new DocumentCommandBus(context); bus.Execute(edit.Command);

        f.Target.Runs.Should().OnlyContain(run => !run.Formatting.Bold, "a newly locked source cannot be reformatted");
        bus.CanUndo.Should().BeFalse("a refused source edit must not consume a history entry");
        available.Should().BeFalse(); f.Target.PlainText.Should().Be("cat");
        f.Target.Runs.Single().Should().BeSameAs(source); source.Control.Should().BeSameAs(control);
        f.Story.EnsureValidStructure();
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InitialInlineContentLockPreventsTextAndFormatPlanning(bool grouped, bool format)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var source = f.Target.Runs.Single(); source.Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request(format));
        edit.Command.Should().BeNull(); f.Target.PlainText.Should().Be("cat"); f.Target.Runs.Single().Should().BeSameAs(source);
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnUnrelatedLockedInlineControlDoesNotBlockTheEditableMatch(bool grouped, bool format)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var control = new ContentControl(ContentControlKind.PlainText, Tag: "unrelated", LockMode: ContentControlLockMode.ContentLocked);
        f.Target.Runs.Clear(); f.Target.Runs.Add(new Run("locked ") { Control = control }); f.Target.Runs.Add(new Run("cat"));
        if (!grouped) f.HostRun.Text = f.Shape.PlainText;
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request(format));
        edit.Command.Should().NotBeNull(); edit.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));
        f.Target.PlainText.Should().Be(format ? "locked cat" : "locked dog");
        f.Target.Runs[0].Control.Should().BeSameAs(control); f.Target.Runs[0].Formatting.Bold.Should().BeFalse();
        edit.Command.Revert(new OrderedTextBoxFixture.Context(f.Document)); f.Target.PlainText.Should().Be("locked cat");
        f.Target.Runs[0].Control.Should().BeSameAs(control); f.Story.EnsureValidStructure();
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectApplyAlsoSkipsANewlyLockedTargetAndLeavesNoUndoSnapshot(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request(true));
        var source = f.Target.Runs.Single();
        source.Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        var context = new OrderedTextBoxFixture.Context(f.Document);
        edit.Command!.Apply(context); edit.Command.Revert(context);
        f.Target.Runs.Single().Should().BeSameAs(source);
        source.Formatting.Bold.Should().BeFalse(); f.Target.PlainText.Should().Be("cat");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompositeRefusesANewlyLockedChildBeforeAnySiblingMutation(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var footer = new Paragraph("cat"); f.Document.Footer = HeaderFooter.FromOrderedBlocks([footer]);
        var search = OrderedTextBoxFixture.Request().ToSearchRequest();
        var commands = DocumentStories.Enumerate(f.Document).Where(s => s.Paragraph.PlainText == "cat")
            .Select(s => FindReplaceStoryPlanner.FindNext(f.Document, search, new(s.Address, 0))!)
            .Select(m => FindReplaceStoryPlanner.PlanReplacement(f.Document, m, OrderedTextBoxFixture.Request()).Command!).ToArray();
        var source = f.Target.Runs.Single(); var footerSource = footer.Runs.Single();
        source.Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document));
        Action apply = () => bus.Execute(new CompositeDocumentCommand("Replace All", commands));
        apply.Should().Throw<InvalidOperationException>();
        footer.PlainText.Should().Be("cat"); f.Target.PlainText.Should().Be("cat");
        footer.Runs.Single().Should().BeSameAs(footerSource); f.Target.Runs.Single().Should().BeSameAs(source);
        bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShrinkingReplaceAllAroundAnUnrelatedLockedControlKeepsUndoRedoRanges(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var control = new ContentControl(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        f.Target.Runs.Clear(); f.Target.Runs.Add(new Run("cat "));
        f.Target.Runs.Add(new Run("locked ") { Control = control }); f.Target.Runs.Add(new Run("cat"));
        var request = new FindReplaceReplaceRequest("cat", "x", new());
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document));
        bus.BeginUndoGroup(); FindReplaceStoryPlanner.ReplaceAll(f.Document, request, bus.Execute).Should().Be(2);
        bus.CommitUndoGroup("Replace All"); f.Target.PlainText.Should().Be("x locked x");
        bus.Undo().Should().BeTrue(); f.Target.PlainText.Should().Be("cat locked cat");
        bus.Redo().Should().BeTrue(); f.Target.PlainText.Should().Be("x locked x");
        f.Target.Runs.Single(r => ReferenceEquals(r.Control, control)).Text.Should().Be("locked ");
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DependentShrinkingRedoRefusesANewLockBeforeAnyChildMutates(bool grouped, bool lockLater)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        f.Target.Runs.Clear(); f.Target.Runs.Add(new Run("cat")); f.Target.Runs.Add(new Run(" "));
        f.Target.Runs.Add(new Run("cat"));
        var request = new FindReplaceReplaceRequest("cat", "x", new());
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document));
        bus.BeginUndoGroup(); FindReplaceStoryPlanner.ReplaceAll(f.Document, request, bus.Execute).Should().Be(2);
        bus.CommitUndoGroup("Replace All"); bus.Undo().Should().BeTrue();
        f.Target.Runs[lockLater ? 2 : 0].Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        var before = f.Target.Runs.ToArray(); var notifications = 0; bus.Changed += () => notifications++;
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Target.PlainText.Should().Be("cat cat");
        f.Target.Runs.Zip(before).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        notifications.Should().Be(0); bus.CanRedo.Should().BeTrue(); bus.CanUndo.Should().BeFalse();
        f.Target.Runs[lockLater ? 2 : 0].Control = null;
        bus.Redo().Should().BeTrue(); f.Target.PlainText.Should().Be("x x");
        bus.Undo().Should().BeTrue(); f.Target.PlainText.Should().Be("cat cat");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedFormatReplaceAllKeepsItsOwnSplitRunTargetsThroughUndoRedo(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped, "cat cat");
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document));
        bus.BeginUndoGroup();
        FindReplaceStoryPlanner.ReplaceAll(f.Document, OrderedTextBoxFixture.Request(true), bus.Execute).Should().Be(2);
        bus.CommitUndoGroup("Replace All");
        f.Target.Runs.Where(r => r.Text.Contains("cat")).Should().OnlyContain(r => r.Formatting.Bold);
        bus.Undo().Should().BeTrue(); f.Target.Runs.Should().OnlyContain(r => !r.Formatting.Bold);
        bus.Redo().Should().BeTrue();
        f.Target.Runs.Where(r => r.Text.Contains("cat")).Should().OnlyContain(r => r.Formatting.Bold);
        f.Target.PlainText.Should().Be("cat cat");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExternalChangedTextCopyCannotStandInForThePlannedSourceDuringPreflight(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped); var footer = new Paragraph("cat");
        f.Document.Footer = HeaderFooter.FromOrderedBlocks([footer]);
        var frameCommand = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request()).Command!;
        var footerMatch = FindReplaceStoryPlanner.FindNext(f.Document, OrderedTextBoxFixture.Request().ToSearchRequest())!;
        var footerCommand = FindReplaceStoryPlanner.PlanReplacement(f.Document, footerMatch, OrderedTextBoxFixture.Request()).Command!;
        f.Target.Runs[0] = RevisionEditPlanner.CloneRunWithText(f.Target.Runs[0], "cat suffix");
        var source = f.Target.Runs[0]; var footerSource = footer.Runs[0];
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document));
        Action apply = () => bus.Execute(new CompositeDocumentCommand("Replace", [footerCommand, frameCommand]));
        apply.Should().Throw<InvalidOperationException>();
        f.Target.PlainText.Should().Be("cat suffix"); footer.PlainText.Should().Be("cat");
        f.Target.Runs[0].Should().BeSameAs(source); footer.Runs[0].Should().BeSameAs(footerSource);
        bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AChildMustRecheckItsCurrentRangeEvenAfterTransactionPreflight(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped);
        var replacement = FindReplaceStoryPlanner.PlanReplacement(f.Document, f.Match(), OrderedTextBoxFixture.Request(true)).Command!;
        var story = DocumentStories.Enumerate(f.Document).Single(s => ReferenceEquals(s.Paragraph, f.Target));
        var lockChild = new EditStoryParagraphCommand(f.Document, story.Address,
            paragraph => paragraph.Runs[0].Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked));
        var bus = new DocumentCommandBus(new OrderedTextBoxFixture.Context(f.Document));
        Action apply = () => bus.Execute(new CompositeDocumentCommand("Lock then format", [lockChild, replacement]));
        apply.Should().Throw<InvalidOperationException>();
        f.Target.PlainText.Should().Be("cat"); f.Target.Runs.Should().OnlyContain(r => !r.Formatting.Bold && r.Control == null);
        bus.CanUndo.Should().BeFalse();
    }
}
