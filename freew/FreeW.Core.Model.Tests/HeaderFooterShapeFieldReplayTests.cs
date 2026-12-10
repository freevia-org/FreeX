namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterShapeFieldReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcceptedFieldRedoRefusesTrackingPolicyDriftWithoutLosingOriginalPayload(bool trackOnly)
    {
        var f = ShapeTextFixture.Create(grouped: trackOnly); var target = f.Capture();
        var field = new Run("2040-01-02") { ComplexField = new ComplexField(" DATE \\@ \"yyyy-MM-dd\" ") };
        var plan = StoryParagraphRunEditPlanner.PlanReplace(f.Text, 0, 3, [field])!;
        var command = EditShapeTextParagraphCommand.ForUntrackedHeaderFooterField(target, 1, f.Text, plan);
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document)); var original = f.Text.Runs.ToArray();
        bus.Execute(command); f.Text.Runs.Should().ContainSingle(); var accepted = f.Text.Runs[0];
        accepted.Text.Should().Be("2040-01-02"); accepted.ComplexField!.Keyword.Should().Be("DATE");
        bus.Undo().Should().BeTrue(); f.Text.Runs.Should().Equal(original); command.IsApplied.Should().BeFalse();
        if (trackOnly) f.Document.Protection = new(ProtectionMode.TrackChangesOnly); else f.Document.TrackRevisions = true;
        var mirror = f.Run.Text; var changes = 0; bus.Changed += () => changes++;
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        command.IsApplied.Should().BeFalse(); f.Text.Runs.Should().Equal(original); f.Run.Text.Should().Be(mirror);
        changes.Should().Be(0); bus.CanRedo.Should().BeTrue(); bus.CanUndo.Should().BeFalse();
        f.Document.TrackRevisions = false; f.Document.Protection = new(ProtectionMode.None);
        bus.Redo().Should().BeTrue(); f.Text.Runs.Should().ContainSingle().Which.Should().BeSameAs(accepted);
        accepted.Text.Should().Be("2040-01-02"); accepted.ComplexField!.Keyword.Should().Be("DATE");
    }

    [Fact]
    public void AcceptedFieldInverseUndoRemainsUsableAfterTrackingIsEnabled()
    {
        var f = ShapeTextFixture.Create(); var original = f.Text.Runs.ToArray();
        var field = new Run("09:41") { ComplexField = new ComplexField(" TIME \\@ \"HH:mm\" ") };
        var command = EditShapeTextParagraphCommand.ForUntrackedHeaderFooterField(f.Capture(), 1, f.Text,
            StoryParagraphRunEditPlanner.PlanReplace(f.Text, 0, 3, [field])!);
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(command); f.Text.PlainText.Should().Be("09:41"); f.Document.TrackRevisions = true;
        bus.Undo().Should().BeTrue(); f.Text.Runs.Should().Equal(original); f.Text.PlainText.Should().Be("cat");
        command.IsApplied.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }
}
