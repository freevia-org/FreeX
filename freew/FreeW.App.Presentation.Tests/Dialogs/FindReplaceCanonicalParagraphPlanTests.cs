using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceCanonicalParagraphPlanTests
{
    [Fact]
    public void FormattingOnlyPlanUsesTheSharedProjectionWithoutChangingTheSourceOrFieldCache()
    {
        var source = Source(); var document = Doc(source); var before = JsonSerializer.Serialize(source);
        var plan = FindReplaceBodyPlanner.PlanParagraphMatch(document, source,
            new("TARGET", "", new(), ReplaceFormat: new FindFormat { Bold = true }), 19, 25)!;
        plan.Should().NotBeNull(); plan.HasEffect.Should().BeTrue();
        plan.Paragraphs.Should().ContainSingle(); plan.Paragraphs[0].PlainText.Should().Be(source.PlainText);
        plan.Paragraphs[0].Runs.Single(run => run.Text == "TARGET").Formatting.Bold.Should().BeTrue();
        JsonSerializer.Serialize(source).Should().Be(before);
        var field = plan.Paragraphs[0].Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber);
        field.Text.Should().Be("cached-source"); field.FieldKind.Should().Be(RunFieldKind.PageNumber);
        plan.Paragraphs[0].Runs.Single(run => run.Text == "TARGET").Text = "changed retained plan";
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Theory]
    [InlineData("^m", true)]
    [InlineData("^n", false)]
    public void ManualBreakPlanUsesRealBreakRunsAndTheSourceRunStyle(string code, bool page)
    {
        var source = Source(); var plan = FindReplaceBodyPlanner.PlanParagraphMatch(Doc(source), source,
            new("TARGET", "LEFT" + code + "RIGHT", new()), 19, 25)!;
        plan.Paragraphs.Should().ContainSingle(); var result = plan.Paragraphs[0];
        result.PlainText.Should().Be("beforecached-sourceLEFTRIGHTafter");
        var mark = result.Runs.Single(run => run.IsPageBreak || run.IsColumnBreak);
        mark.IsPageBreak.Should().Be(page); mark.IsColumnBreak.Should().Be(!page);
        result.Runs.Where(run => run.Text is "LEFT" or "RIGHT").Should().OnlyContain(run => run.Formatting == source.Runs[2].Formatting);
        plan.CaretOffset.Should().Be(28);
    }

    [Fact]
    public void ParagraphPlanKeepsRawCacheStyleWrapperAndOneBookmarkOwner()
    {
        var source = Source(); source.BookmarkNames.Add("source_anchor"); var wrapper = new BlockContentControl(BlockContentControlKind.Group);
        source.BlockContentControl = wrapper; source.StyleId = "SourceStyle";
        var plan = FindReplaceBodyPlanner.PlanParagraphMatch(Doc(source), source, new("TARGET", "LEFT^pRIGHT", new()), 19, 25)!;
        plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("beforecached-sourceLEFT", "RIGHTafter");
        plan.Paragraphs.Should().OnlyContain(paragraph => paragraph.StyleId == "SourceStyle" && ReferenceEquals(paragraph.BlockContentControl, wrapper));
        plan.Paragraphs.SelectMany(paragraph => paragraph.BookmarkNames).Should().ContainSingle(name => name == "source_anchor");
        plan.CaretParagraph.Should().Be(1); plan.CaretOffset.Should().Be(5);
    }

    [Fact]
    public void AFieldCacheCannotBeRewrittenByATextMatch()
    {
        var source = Source(); var before = JsonSerializer.Serialize(source);
        FindReplaceBodyPlanner.PlanParagraphMatch(Doc(source), source, new("cached-source", "literal", new()), 6, 19).Should().BeNull();
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IdenticalLiteralOrAlreadyAppliedFormattingIsAnExplicitNoop(bool formattingOnly)
    {
        var source = new Paragraph();
        source.Runs.Add(new("TARGET", RunFormatting.Default with { Bold = formattingOnly }));
        var request = new FindReplaceReplaceRequest("TARGET", formattingOnly ? "" : "TARGET", new(),
            ReplaceFormat: formattingOnly ? new FindFormat { Bold = true } : null);
        var plan = FindReplaceBodyPlanner.PlanParagraphMatch(Doc(source), source, request, 0, 6)!;
        plan.Should().NotBeNull(); plan.HasEffect.Should().BeFalse(); source.PlainText.Should().Be("TARGET");
    }

    [Fact]
    public void TrackedReplacementPreservesDeletedSourceAndInsertsOnceWithoutTouchingTheSourcePlan()
    {
        var source = new Paragraph("TARGET"); var before = JsonSerializer.Serialize(source);
        var plan = FindReplaceBodyPlanner.PlanParagraphMatch(Doc(source), source, new("TARGET", "new", new()), 0, 6,
            new FindReplaceRevisionContext("Editor", null))!;
        var runs = plan.Paragraphs[0].Runs;
        runs.Should().Contain(run => run.Text == "TARGET" && run.Revision == RevisionKind.Deleted);
        runs.Should().Contain(run => run.Text == "new" && run.Revision == RevisionKind.Inserted);
        plan.CaretOffset.Should().Be(9); JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void SplitPartitionsRunBookmarksAndPreservesCustomXmlAndRawFieldMetadata()
    {
        var source = Source(); var custom = new BlockCustomXml("item", "urn:source");
        source.BlockCustomXml = custom; source.StyleId = "Authored";
        var mark = RunFormatting.Default with { Bold = true }; source.MarkFormatting = mark;
        source.BookmarkBoundaries.Add(new("cross", BookmarkBoundaryKind.Start, 0, "Cross"));
        source.BookmarkBoundaries.Add(new("cross", BookmarkBoundaryKind.End, source.Runs.Count));
        var rawField = JsonSerializer.Serialize(source.Runs[1]); var before = JsonSerializer.Serialize(source);
        var plan = FindReplaceBodyPlanner.PlanParagraphMatch(Doc(source), source,
            new("TARGET", "LEFT^pRIGHT", new()), 19, 25)!;
        plan.Paragraphs.Should().HaveCount(2);
        plan.Paragraphs.Should().OnlyContain(paragraph => ReferenceEquals(paragraph.BlockCustomXml, custom)
            && paragraph.StyleId == "Authored" && paragraph.MarkFormatting == mark);
        var head = plan.Paragraphs[0]; var tail = plan.Paragraphs[1];
        head.BookmarkBoundaries.Should().ContainSingle().Which.Should().Be(new BookmarkBoundary("cross", BookmarkBoundaryKind.Start, 0, "Cross"));
        tail.BookmarkBoundaries.Should().ContainSingle().Which.Should().Be(new BookmarkBoundary("cross", BookmarkBoundaryKind.End, tail.Runs.Count));
        plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber);
        JsonSerializer.Serialize(head.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber)).Should().Be(rawField);
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    private static Paragraph Source()
    {
        var source = new Paragraph(); source.Runs.Add(new("before"));
        source.Runs.Add(new("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new("TARGET", RunFormatting.Default with { Italic = true }) { StyleId = "SourceCharacter" });
        source.Runs.Add(new("after")); return source;
    }
    private static TextDocument Doc(Paragraph source)
    { var document = new TextDocument(); document.Blocks.Clear(); document.Blocks.Add(source); return document; }
}
