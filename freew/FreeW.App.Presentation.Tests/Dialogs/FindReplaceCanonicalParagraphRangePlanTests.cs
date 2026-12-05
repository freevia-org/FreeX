using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceCanonicalParagraphRangePlanTests
{
    [Theory]
    [InlineData("joined", "headjoinedtail")]
    [InlineData("one^ptwo^pthree", "headone|two|threetail")]
    public void CrossParagraphPlanUsesTheRealEndpointsAndLeavesEverySourceUntouched(string replacement, string expected)
    {
        var document = new TextDocument();
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "range");
        var first = new Paragraph("headLEFT") { StyleId = "SourceStyle", BlockContentControl = wrapper };
        var last = new Paragraph("RIGHTtail") { StyleId = "SourceStyle", BlockContentControl = wrapper };
        first.BookmarkBoundaries.Add(new("cross", BookmarkBoundaryKind.Start, 0));
        last.BookmarkBoundaries.Add(new("cross", BookmarkBoundaryKind.End, 1));
        var before = JsonSerializer.Serialize(new[] { first, last });
        var plan = FindReplaceBodyPlanner.PlanParagraphRangeMatch(document, [first, last],
            new("LEFT^pRIGHT", replacement, new()), 4, 5)!;
        plan.Should().NotBeNull(); plan.HasEffect.Should().BeTrue();
        string.Join("|", plan.Paragraphs.Select(paragraph => paragraph.PlainText)).Should().Be(expected);
        plan.Paragraphs.Should().OnlyContain(paragraph => paragraph.StyleId == "SourceStyle" && ReferenceEquals(paragraph.BlockContentControl, wrapper));
        plan.Paragraphs[0].BookmarkBoundaries.Should().ContainSingle(boundary => boundary.Kind == BookmarkBoundaryKind.Start);
        plan.Paragraphs[^1].BookmarkBoundaries.Should().ContainSingle(boundary => boundary.Kind == BookmarkBoundaryKind.End);
        JsonSerializer.Serialize(new[] { first, last }).Should().Be(before);
    }

    [Fact]
    public void FormattingOnlyRangeKeepsParagraphsAndRawAtomicCacheOutsideTheSelectedRange()
    {
        var document = new TextDocument(); var first = new Paragraph();
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
        first.Runs.AddRange([field, new Run("LEFT")]); var last = new Paragraph("RIGHTtail");
        var before = JsonSerializer.Serialize(new[] { first, last });
        var plan = FindReplaceBodyPlanner.PlanParagraphRangeMatch(document, [first, last],
            new("LEFT^pRIGHT", "", new(), ReplaceFormat: new FindFormat { Bold = true }), field.Text.Length, 5)!;
        plan.Should().NotBeNull(); plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("cached-sourceLEFT", "RIGHTtail");
        plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.FieldKind == RunFieldKind.PageNumber)
            .Should().ContainSingle().Which.Text.Should().Be("cached-source");
        plan.Paragraphs[0].Runs.Should().ContainSingle(run => run.Text == "LEFT").Which.Formatting.Bold.Should().BeTrue();
        plan.Paragraphs[1].Runs.Should().ContainSingle(run => run.Text == "RIGHT").Which.Formatting.Bold.Should().BeTrue();
        JsonSerializer.Serialize(new[] { first, last }).Should().Be(before);
    }

    [Fact]
    public void DuplicateOrNonmatchingRangeCannotBeRetargeted()
    {
        var document = new TextDocument(); var first = new Paragraph("LEFT"); var last = new Paragraph("RIGHT");
        var before = JsonSerializer.Serialize(new[] { first, last }); var request = new FindReplaceReplaceRequest("LEFT^pRIGHT", "joined", new());
        FindReplaceBodyPlanner.PlanParagraphRangeMatch(document, [first, first], request, 0, 5).Should().BeNull();
        FindReplaceBodyPlanner.PlanParagraphRangeMatch(document, [first, last], request, 1, 5).Should().BeNull();
        JsonSerializer.Serialize(new[] { first, last }).Should().Be(before);
    }
}
