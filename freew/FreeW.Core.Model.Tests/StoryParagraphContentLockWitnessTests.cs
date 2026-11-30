using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class StoryParagraphContentLockWitnessTests
{
    [Fact]
    public void ExactSnapshotCopyKeepsTheSameAvailableTarget()
    {
        var paragraph = new Paragraph("cat"); var witness = StoryParagraphContentLockWitness.Capture(paragraph, 0, 3);
        paragraph.Runs[0] = RevisionEditPlanner.CloneRunWithText(paragraph.Runs[0], "cat");
        witness.IsAvailable(paragraph).Should().BeTrue();
        paragraph.Runs[0].Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        witness.IsAvailable(paragraph).Should().BeFalse();
    }
    [Fact]
    public void ChangedTextCopyCannotRetargetAnExactWitness()
    {
        var paragraph = new Paragraph("cat"); var witness = StoryParagraphContentLockWitness.Capture(paragraph, 0, 3);
        paragraph.Runs[0] = RevisionEditPlanner.CloneRunWithText(paragraph.Runs[0], "cat suffix");
        witness.IsAvailable(paragraph).Should().BeFalse();
    }
    [Fact]
    public void FreshEqualValuedRunIsNotTheOriginalTarget()
    {
        var paragraph = new Paragraph("cat"); var witness = StoryParagraphContentLockWitness.Capture(paragraph, 0, 3);
        paragraph.Runs[0] = new Run("cat"); witness.IsAvailable(paragraph).Should().BeFalse();
    }
    [Fact]
    public void DuplicatedExactCopiesAreAmbiguous()
    {
        var paragraph = new Paragraph("cat"); var witness = StoryParagraphContentLockWitness.Capture(paragraph, 0, 3);
        paragraph.Runs.Add(RevisionEditPlanner.CloneRunWithText(paragraph.Runs[0], "cat"));
        witness.IsAvailable(paragraph).Should().BeFalse();
    }
    [Fact]
    public void ANewLockOnAnUnrelatedRunDoesNotChangeTheTargetWitness()
    {
        var paragraph = new Paragraph("cat"); paragraph.Runs.Add(new Run(" unrelated"));
        var witness = StoryParagraphContentLockWitness.Capture(paragraph, 0, 3);
        paragraph.Runs[1].Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ContentLocked);
        witness.IsAvailable(paragraph).Should().BeTrue();
    }
    [Fact]
    public void RuntimeWitnessesDoNotChangeRunSerialization()
    {
        var paragraph = new Paragraph("cat"); var before = JsonSerializer.Serialize(paragraph.Runs[0]);
        StoryParagraphContentLockWitness.Capture(paragraph, 0, 3);
        var copy = RevisionEditPlanner.CloneRunWithText(paragraph.Runs[0], "cat");
        JsonSerializer.Serialize(paragraph.Runs[0]).Should().Be(before); JsonSerializer.Serialize(copy).Should().Be(before);
    }
}
