using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class StoryParagraphSplitPlannerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void SplitPartitionsBookmarksAndPreservesDirectWrapperAndSource(int cut)
    {
        var source = new Paragraph { BlockContentControl = new(BlockContentControlKind.RichText, Tag: "group"), StyleId = "Source", MarkFormatting = new RunFormatting { Bold = true } };
        source.Runs.AddRange(new[] { new Run("A"), new Run("B"), new Run("C"), new Run("D") }); source.BookmarkNames.Add("Legacy");
        source.BookmarkBoundaries.AddRange(new[] { new BookmarkBoundary("cross", BookmarkBoundaryKind.Start, 1, "Cross"), new BookmarkBoundary("cross", BookmarkBoundaryKind.End, 3), new BookmarkBoundary("cut", BookmarkBoundaryKind.Start, cut, "Cut"), new BookmarkBoundary("cut", BookmarkBoundaryKind.End, cut) });
        var runs = source.Runs.ToArray(); var markers = source.BookmarkBoundaries.ToArray(); var split = StoryParagraphRunEditPlanner.PlanSplit(source, cut)!;
        split.Select(p => p.PlainText).Should().Equal("ABCD"[..cut], "ABCD"[cut..]); split.Should().AllSatisfy(p => { p.Should().NotBeSameAs(source); p.BlockContentControl.Should().BeSameAs(source.BlockContentControl); p.MarkFormatting.Should().BeSameAs(source.MarkFormatting); p.StyleId.Should().Be("Source"); });
        split[0].BookmarkNames.Should().Equal("Legacy"); split[1].BookmarkNames.Should().BeEmpty(); split[0].BookmarkBoundaries.Should().NotContain(b => b.PairKey == "cut"); split[1].BookmarkBoundaries.Should().Contain(b => b.PairKey == "cut" && b.Kind == BookmarkBoundaryKind.Start); split[1].BookmarkBoundaries.Should().Contain(b => b.PairKey == "cut" && b.Kind == BookmarkBoundaryKind.End);
        split.SelectMany(p => p.BookmarkBoundaries).Should().HaveCount(markers.Length); source.Runs.Should().Equal(runs); source.BookmarkBoundaries.Should().Equal(markers); source.PlainText.Should().Be("ABCD");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndCutAssignsEmptyFieldAndControlOnceToTailLikeExistingRunSplit(bool empty)
    {
        var source = new Paragraph { BlockCustomXml = new("item", "urn:source") }; if (!empty) source.Runs.Add(new Run("A"));
        var field = Run.ComplexFieldRun(" DATE ", string.Empty); var control = Run.PlainTextControl(string.Empty, tag: "Source"); source.Runs.AddRange(new[] { field, control }); var original = source.Runs.ToArray();
        var reference = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve); var referenceTail = RevisionEditPlanner.SplitParagraph(reference, source.PlainText.Length);
        var split = StoryParagraphRunEditPlanner.PlanSplit(source, source.PlainText.Length)!;
        split[0].Runs.Should().NotContain(run => run.ComplexField != null || run.Control != null); split[1].Runs.Should().HaveCount(referenceTail.Runs.Count); split[1].Runs.Should().ContainSingle(run => run.ComplexField != null); split[1].Runs.Should().ContainSingle(run => ReferenceEquals(run.Control, control.Control)); split.Should().AllSatisfy(p => p.BlockCustomXml.Should().BeSameAs(source.BlockCustomXml)); source.Runs.Should().Equal(original);
    }

    [Fact]
    public void EmptySourceCreatesTwoRealRunlessParagraphs()
    { var source = new Paragraph(); var result = StoryParagraphRunEditPlanner.PlanSplit(source, 0)!; result.Should().HaveCount(2); result.Should().AllSatisfy(p => p.Runs.Should().BeEmpty()); source.Runs.Should().BeEmpty(); }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void InvalidAndAtomicInteriorCutsAreRefusedWithoutMutation(int cut)
    { var source = new Paragraph(); var field = Run.ComplexFieldRun(" DATE ", "Date"); source.Runs.Add(field); StoryParagraphRunEditPlanner.PlanSplit(source, cut).Should().BeNull(); source.Runs.Should().Equal(field); }

    [Fact]
    public void AtomicBoundaryAndEditableControlRemainSupported()
    { var p = new Paragraph(); p.Runs.Add(Run.ComplexFieldRun(" DATE ", "Date")); p.Runs.Add(Run.PlainTextControl("AB", tag: "Source")); var split = StoryParagraphRunEditPlanner.PlanSplit(p, 4)!; split[0].Runs.Should().ContainSingle(r => r.ComplexField != null); split[1].Runs.Single().Control.Should().BeSameAs(p.Runs[1].Control); StoryParagraphRunEditPlanner.PlanSplit(p, 5)!.Select(x => x.PlainText).Should().Equal("DateA", "B"); }
    [Fact]
    public void ZeroWidthObjectAtEndHasOneDetachedOwnerAndSourceRemainsUnchanged()
    {
        var image = new InlineImage(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+kX0sAAAAASUVORK5CYII="), 12, 8);
        var source = new Paragraph("A"); var drawing = Run.FromImage(image); source.Runs.Add(drawing);
        var split = StoryParagraphRunEditPlanner.PlanSplit(source, 1)!; split[0].Runs.Should().NotContain(run => run.Image != null); var copied = split[1].Runs.Should().ContainSingle(run => run.Image != null).Which;
        copied.Should().NotBeSameAs(drawing); copied.Image.Should().NotBeSameAs(image); copied.Image!.WidthPt.Should().Be(12); source.Runs[1].Should().BeSameAs(drawing); source.Runs[1].Image.Should().BeSameAs(image);
    }

    [Fact]
    public void NullSourceIsRejectedAtThePublicBoundary()
    { Action split = () => StoryParagraphRunEditPlanner.PlanSplit(null!, 0); split.Should().Throw<ArgumentNullException>(); }

    [Fact]
    public void EndCutKeepsZeroWidthBookmarkOrdinalsWithTheirSingleTailOwner()
    {
        var source = new Paragraph("A"); var control = Run.PlainTextControl(string.Empty, tag: "Source"); var field = Run.ComplexFieldRun(" DATE ", string.Empty); source.Runs.AddRange(new[] { control, field });
        source.BookmarkBoundaries.AddRange(new[] { new BookmarkBoundary("cut", BookmarkBoundaryKind.Start, 2, "Cut", OwnerControl: control.Control), new BookmarkBoundary("cut", BookmarkBoundaryKind.End, 3, OwnerControl: control.Control) });
        var original = source.BookmarkBoundaries.ToArray(); var split = StoryParagraphRunEditPlanner.PlanSplit(source, 1)!; split[0].BookmarkBoundaries.Should().BeEmpty(); split[1].Runs.Should().HaveCount(2);
        split[1].BookmarkBoundaries.Select(b => b.RunIndex).Should().Equal(1, 2); split[1].BookmarkBoundaries.Should().AllSatisfy(b => b.OwnerControl.Should().BeSameAs(control.Control)); source.BookmarkBoundaries.Should().Equal(original);
    }

}
