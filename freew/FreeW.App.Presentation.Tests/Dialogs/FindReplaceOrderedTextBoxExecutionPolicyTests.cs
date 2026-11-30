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
}
