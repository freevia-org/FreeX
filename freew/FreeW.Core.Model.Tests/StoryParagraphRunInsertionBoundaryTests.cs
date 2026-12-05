using System.Text.Json;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class StoryParagraphRunInsertionBoundaryTests
{
    [Fact]
    public void LiteralInsertionKeepsTheOriginalFollowingEofBookmarkAfterTheNewText()
    {
        var source = new Paragraph("after"); source.BookmarkBoundaries.Add(new("cross", BookmarkBoundaryKind.End, 1));
        var plan = StoryParagraphRunEditPlanner.PlanReplace(source, 0, 0, [new Run("RIGHT", RunFormatting.Default with { Italic = true })])!;
        var result = new Paragraph(); plan.ApplyTo(result);
        result.PlainText.Should().Be("RIGHTafter");
        result.BookmarkBoundaries.Should().ContainSingle().Which.RunIndex.Should().Be(result.Runs.Count);
        source.PlainText.Should().Be("after"); source.BookmarkBoundaries[0].RunIndex.Should().Be(1);
    }

    [Fact]
    public void ExplicitRunInsertionKeepsTheExactSideOfCoincidentZeroWidthMarks()
    {
        var source = new Paragraph();
        source.Runs.AddRange([new Run("a"), new Run("") { IsCommentReference = true, CommentId = 1 },
            new Run("") { IsCommentReference = true, CommentId = 2 }, new Run("b")]);
        source.BookmarkBoundaries.Add(new("between", BookmarkBoundaryKind.Start, 2, "Between"));
        var before = JsonSerializer.Serialize(source);
        var plan = StoryParagraphRunEditPlanner.PlanReplaceRuns(source, 2, 0, [new Run("X")])!;
        var result = new Paragraph(); plan.ApplyTo(result);
        result.Runs.Select(run => run.IsCommentReference ? "mark" + run.CommentId : run.Text).Should().Equal("a", "mark1", "X", "mark2", "b");
        result.BookmarkBoundaries.Should().ContainSingle().Which.RunIndex.Should().Be(2);
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void ExplicitObjectReplacementCanRetainRunBoundariesWithoutChangingDefaultCoalescing()
    {
        var source = new Paragraph("ab"); source.Runs.Clear(); source.Runs.AddRange([new Run("a"), new Run("b")]);
        source.BookmarkBoundaries.Add(new("end", BookmarkBoundaryKind.End, 2));
        var before = JsonSerializer.Serialize(source);
        var explicitPlan = StoryParagraphRunEditPlanner.PlanReplaceRuns(source, 1, 0, [new Run("x")], preserveRunBoundaries: true)!;
        explicitPlan.Runs.Select(run => run.Text).Should().Equal("a", "x", "b");
        explicitPlan.BookmarkBoundaries.Should().ContainSingle().Which.RunIndex.Should().Be(3);
        var ordinaryPlan = StoryParagraphRunEditPlanner.PlanReplaceRuns(source, 1, 0, [new Run("x")])!;
        ordinaryPlan.Runs.Should().ContainSingle().Which.Text.Should().Be("axb");
        ordinaryPlan.BookmarkBoundaries.Should().ContainSingle().Which.RunIndex.Should().Be(1);
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void EmptyRunInsertionIsANoopAndAnInvalidBoundaryCannotRetarget()
    {
        var source = new Paragraph("a"); var before = JsonSerializer.Serialize(source);
        StoryParagraphRunEditPlanner.PlanReplaceRuns(source, 0, 0, []).Should().BeNull();
        StoryParagraphRunEditPlanner.PlanReplaceRuns(source, 2, 0, [new Run("x")]).Should().BeNull();
        JsonSerializer.Serialize(source).Should().Be(before);
    }
}
