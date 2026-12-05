using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class StoryParagraphRunBoundaryBookmarkSplitTests
{
    [Theory]
    [InlineData(1, false, "leading:1", "field:0,field:1,object:1,object:2,collapsed:1,collapsed:1")]
    [InlineData(1, true, "leading:1,field:1,field:2", "object:0,object:1,collapsed:0,collapsed:0")]
    [InlineData(2, false, "leading:1,field:1,field:2", "object:0,object:1,collapsed:0,collapsed:0")]
    [InlineData(2, true, "leading:1,field:1,field:2,object:2,object:3,collapsed:2,collapsed:2", "")]
    public void EmptyFieldAndObjectHaveDistinctBookmarkSidesDespiteTheSameRawTextOffset(
        int selectedRun, bool afterAtomic, string leftMarkers, string rightMarkers)
    {
        var source = new Paragraph();
        var field = Run.ComplexFieldRun(" PAGE ", "");
        var image = Run.FromImage(new InlineImage(
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII="), 12, 8));
        source.Runs.AddRange([new Run("L"), field, image, new Run("R")]);
        source.BookmarkBoundaries.AddRange([
            new("leading", BookmarkBoundaryKind.End, 1),
            new("field", BookmarkBoundaryKind.Start, 1, "Field"),
            new("field", BookmarkBoundaryKind.End, 2),
            new("object", BookmarkBoundaryKind.Start, 2, "Object"),
            new("object", BookmarkBoundaryKind.End, 3),
            new("collapsed", BookmarkBoundaryKind.Start, 2, "Collapsed"),
            new("collapsed", BookmarkBoundaryKind.End, 2)]);
        var before = JsonSerializer.Serialize(source);

        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, selectedRun, 0, afterAtomic)!;

        split.Should().NotBeNull();
        Markers(split[0]).Should().Be(leftMarkers); Markers(split[1]).Should().Be(rightMarkers);
        split.Select(paragraph => paragraph.PlainText).Should().Equal("L", "R");
        var cut = selectedRun + (afterAtomic ? 1 : 0);
        split[0].Runs.Should().HaveCount(cut); split[1].Runs.Should().HaveCount(4 - cut);
        var joined = split.SelectMany(paragraph => paragraph.Runs).ToArray();
        joined[1].ComplexField.Should().BeSameAs(field.ComplexField);
        joined[2].Image.Should().BeSameAs(image.Image);
        joined.Should().OnlyContain(run => !source.Runs.Contains(run));
        // Reconstruct source-run coordinates independently: adding the left run count must
        // recover each original marker, including its nontextual metadata and source order ID.
        var restored = split[0].BookmarkBoundaries.Concat(split[1].BookmarkBoundaries.Select(
            marker => marker with { RunIndex = marker.RunIndex + split[0].Runs.Count })).ToArray();
        restored.Should().BeEquivalentTo(source.BookmarkBoundaries);
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedAtomicFieldEndpointPreservesBookmarksRawCacheAndAuthoredMetadata(bool afterAtomic)
    {
        var controlRun = Run.PlainTextControl("before", tag: "SourceControl");
        var source = new Paragraph
        {
            StyleId = "SourceParagraph", MarkFormatting = new RunFormatting { Bold = true },
            BlockContentControl = new(BlockContentControlKind.RichText, Tag: "SourceWrapper"),
            SectionBreak = new Section(new PageSettings())
        };
        var field = new Run("cached-source", new RunFormatting { Italic = true })
        {
            FieldKind = RunFieldKind.PageNumber, FieldLocked = true, FieldCodeVisible = true,
            StyleId = "FieldStyle", Revision = RevisionKind.Inserted, RevisionAuthor = "Fixture", RevisionDateXml = "2026-01-01T00:00:00Z"
        };
        source.Runs.AddRange([controlRun, field, new Run("after")]);
        source.BookmarkNames.Add("Legacy");
        source.BookmarkBoundaries.AddRange([
            new("field", BookmarkBoundaryKind.Start, 1, "SourceField", 2, 4, "next", controlRun.Control),
            new("field", BookmarkBoundaryKind.End, 2, OwnerControl: controlRun.Control)]);
        var before = JsonSerializer.Serialize(source);

        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 1, afterAtomic ? field.Text.Length : 0, afterAtomic)!;

        split.Select(paragraph => paragraph.PlainText).Should().Equal(
            afterAtomic ? "beforecached-source" : "before", afterAtomic ? "after" : "cached-sourceafter");
        var copy = split.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber).Which;
        copy.Should().NotBeSameAs(field); copy.Text.Should().Be("cached-source");
        copy.Formatting.Should().BeSameAs(field.Formatting); copy.StyleId.Should().Be("FieldStyle");
        copy.FieldLocked.Should().BeTrue(); copy.FieldCodeVisible.Should().BeTrue();
        copy.Revision.Should().Be(RevisionKind.Inserted); copy.RevisionAuthor.Should().Be("Fixture"); copy.RevisionDateXml.Should().Be(field.RevisionDateXml);
        split.Should().AllSatisfy(paragraph =>
        {
            paragraph.StyleId.Should().Be("SourceParagraph"); paragraph.MarkFormatting.Should().BeSameAs(source.MarkFormatting);
            paragraph.BlockContentControl.Should().BeSameAs(source.BlockContentControl); paragraph.BlockCustomXml.Should().BeSameAs(source.BlockCustomXml);
        });
        split[0].SectionBreak.Should().BeNull(); split[1].SectionBreak.Should().NotBeNull();
        split[0].BookmarkNames.Should().Equal("Legacy"); split[1].BookmarkNames.Should().BeEmpty();
        var marker = split.SelectMany(paragraph => paragraph.BookmarkBoundaries).Single(boundary => boundary.Kind == BookmarkBoundaryKind.Start);
        marker.Name.Should().Be("SourceField"); marker.ColumnFirst.Should().Be(2); marker.ColumnLast.Should().Be(4);
        marker.DisplacedByCustomXml.Should().Be("next"); marker.OwnerControl.Should().BeSameAs(controlRun.Control);
        copy.Text = "planned edit"; split[0].StyleId = "planned style";
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void CustomXmlParagraphAndItsMarkStayAuthoredAcrossALiteralSplit()
    {
        var source = new Paragraph("AB") { BlockCustomXml = new("item", "urn:source"),
            MarkFormatting = new RunFormatting { Italic = true }, StyleId = "Source" };
        source.BookmarkBoundaries.AddRange([new("all", BookmarkBoundaryKind.Start, 0, "All"), new("all", BookmarkBoundaryKind.End, 1)]);
        var before = JsonSerializer.Serialize(source);
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 0, 1)!;
        split.Select(paragraph => paragraph.PlainText).Should().Equal("A", "B");
        split.Should().AllSatisfy(paragraph =>
        {
            paragraph.BlockCustomXml.Should().BeSameAs(source.BlockCustomXml);
            paragraph.MarkFormatting.Should().BeSameAs(source.MarkFormatting); paragraph.StyleId.Should().Be("Source");
        });
        Markers(split[0]).Should().Be("all:0"); Markers(split[1]).Should().Be("all:1");
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void LiteralInteriorCutMapsRunBoundariesWithoutInventingBookmarkOffsetsOrLosingEmptyRuns()
    {
        var source = new Paragraph(); var empty = Run.PlainTextControl("", tag: "Empty");
        source.Runs.AddRange([empty, new Run("ABCD"), new Run("") { IsCommentReference = true, CommentId = 7 }]);
        source.BookmarkBoundaries.AddRange([
            new("literal", BookmarkBoundaryKind.Start, 1, "Literal"), new("literal", BookmarkBoundaryKind.End, 2),
            new("empty", BookmarkBoundaryKind.Start, 0, "Empty"), new("empty", BookmarkBoundaryKind.End, 1)]);
        var before = JsonSerializer.Serialize(source);

        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 1, 2)!;

        split[0].Runs.Select(run => run.Text).Should().Equal("", "AB");
        split[1].Runs.Select(run => run.Text).Should().Equal("CD", "");
        Markers(split[0]).Should().Be("literal:1,empty:0,empty:1"); Markers(split[1]).Should().Be("literal:1");
        split[0].Runs[0].Control.Should().BeSameAs(empty.Control); split[1].Runs[1].CommentId.Should().Be(7);
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void CollapsedPairAtTheExactCutStaysTogetherWhileIndependentEndAndStartKeepAffinity()
    {
        var source = new Paragraph(); source.Runs.AddRange([new Run("a"), new Run("b")]);
        source.BookmarkBoundaries.AddRange([
            new("left", BookmarkBoundaryKind.End, 1), new("right", BookmarkBoundaryKind.Start, 1, "Right"),
            new("collapsed", BookmarkBoundaryKind.Start, 1, "Collapsed"), new("collapsed", BookmarkBoundaryKind.End, 1)]);
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 0, 1)!;
        Markers(split[0]).Should().Be("left:1"); Markers(split[1]).Should().Be("right:0,collapsed:0,collapsed:0");
        split.SelectMany(paragraph => paragraph.BookmarkBoundaries).Should().HaveCount(4);
    }

    [Fact]
    public void EmptyLiteralIsRetainedOnceOnTheTailAndDoesNotEraseItsBookmarkOrdinal()
    {
        var source = new Paragraph(); source.Runs.AddRange([new Run(""), new Run("")]);
        source.BookmarkBoundaries.AddRange([new("empty", BookmarkBoundaryKind.Start, 1, "Empty"), new("empty", BookmarkBoundaryKind.End, 2)]);
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 1, 0)!;
        split[0].Runs.Should().ContainSingle(); split[1].Runs.Should().ContainSingle();
        Markers(split[0]).Should().Be(""); Markers(split[1]).Should().Be("empty:0,empty:1");
    }

    [Fact]
    public void EmptyParagraphKeepsCollapsedBookmarksTogetherWithoutInventingRuns()
    {
        var source = new Paragraph();
        source.BookmarkBoundaries.AddRange([new("empty", BookmarkBoundaryKind.Start, 0, "Empty"), new("empty", BookmarkBoundaryKind.End, 0)]);
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 0, 0)!;
        split.Should().AllSatisfy(paragraph => paragraph.Runs.Should().BeEmpty());
        Markers(split[0]).Should().Be(""); Markers(split[1]).Should().Be("empty:0,empty:0");
    }

    [Theory]
    [InlineData(-1, 0, false)]
    [InlineData(3, 0, false)]
    [InlineData(1, -1, false)]
    [InlineData(1, 7, false)]
    [InlineData(1, 2, false)]
    [InlineData(1, 0, true)]
    [InlineData(1, 6, false)]
    public void InvalidOrAtomicInteriorAndContradictoryAffinityCutsRefuseWithoutMutation(int index, int offset, bool after)
    {
        var source = new Paragraph(); source.Runs.AddRange([new Run("a"), Run.ComplexFieldRun(" DATE ", "cached"), new Run("b")]);
        source.BookmarkBoundaries.Add(new("field", BookmarkBoundaryKind.Start, 1, "Field"));
        var before = JsonSerializer.Serialize(source);
        StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, index, offset, after).Should().BeNull();
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void OutOfRangeBookmarkCannotBeClampedIntoAValidCut(int markerIndex)
    {
        var source = new Paragraph("a"); source.BookmarkBoundaries.Add(new("foreign", BookmarkBoundaryKind.Start, markerIndex, "Foreign"));
        var before = JsonSerializer.Serialize(source);
        StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 0, 0).Should().BeNull();
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void SurrogateInteriorCutRefusesWithoutMovingBookmarks()
    {
        var source = new Paragraph("a😀b"); source.BookmarkBoundaries.Add(new("all", BookmarkBoundaryKind.Start, 0, "All"));
        var before = JsonSerializer.Serialize(source);
        StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 0, 2).Should().BeNull();
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SpanningFieldStructureRemainsUnsupportedAndUntouched(int kind)
    {
        var field = Run.ComplexFieldRun(" TOC ", "cached").ComplexField;
        var source = new Paragraph("a");
        if (kind == 0) source.SpanningFieldStart = field;
        else if (kind == 1) source.SpanningFieldOwner = field;
        else source.EndsSpanningField = true;
        var before = JsonSerializer.Serialize(source);
        StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 0, 1).Should().BeNull();
        JsonSerializer.Serialize(source).Should().Be(before);
    }

    [Fact]
    public void NullSourceIsRejectedExplicitly()
    {
        Action split = () => StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(null!, 0, 0);
        split.Should().Throw<ArgumentNullException>();
    }

    private static string Markers(Paragraph paragraph) => string.Join(",", paragraph.BookmarkBoundaries.Select(marker => $"{marker.PairKey}:{marker.RunIndex}"));
}
