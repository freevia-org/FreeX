using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentFootnoteMeasuredFragmentTests
{
    [Fact]
    public void ActualWrapAndInkFitBeforeConsumptionAcrossUnequalPhysicalPages()
    {
        var source = string.Join(" ", Enumerable.Range(0, 37).Select(i => $"N{i:0000}"));
        var document = Source(source);
        var measured = new List<DocumentFootnoteMeasureRequest>();
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480,
            index => new(2 + index * 2, index % 2 == 0 ? 58 : 78), request =>
            {
                measured.Add(request);
                var words = request.Fragments.Sum(fragment => fragment.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
                // Boundary whitespace is now retained by the fragment, not invented by its caller.
                // A deterministic host with three words per line, plus real ink extending below
                // advance and above the line origin. Estimated character counts cannot decide fit.
                var height = 7 + Math.Ceiling(words / 3d) * 20;
                return new(height, -2, height + 4);
            });
        plan.Failure.Should().BeNull();
        plan.Pages.Should().HaveCountGreaterThan(3);
        plan.Pages.Should().OnlyContain(page => page.EstimatedHeightDip <= page.AvailableHeightDip);
        plan.Pages.Select(page => page.PageNumber).Should().Equal(Enumerable.Range(0, plan.Pages.Count).Select(i => 3 + i * 2));
        plan.Pages[0].Fragments[0].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(6);
        string.Concat(plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.Text)).Should().Be(source);
        plan.Pages.SelectMany(page => page.Fragments).Count(fragment => fragment.StartsNote).Should().Be(1);
        plan.Pages.SelectMany(page => page.Fragments).Count(fragment => fragment.EndsNote).Should().Be(1);
        measured.Should().Contain(request => request.Fragments[0].Text == source);
        document.Footnotes[1].PlainText.Should().Be(source);
    }

    [Fact]
    public void UnfitInitialBandDefersOnceWithoutConsumingTheMarkerOrSource()
    {
        var document = Source("N0000");
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480,
            index => new(index, index == 0 ? 10 : 30), _ => new(20, 1, 19));
        plan.Failure.Should().BeNull(); plan.Pages.Should().HaveCount(2);
        plan.Pages[0].HasContent.Should().BeFalse();
        plan.Pages[1].SeparatorKind.Should().Be(DocumentFootnoteSeparatorKind.Initial);
        var fragment = Assert.Single(plan.Pages[1].Fragments);
        fragment.StartsNote.Should().BeTrue(); fragment.Label.Should().Be("1"); fragment.Text.Should().Be("N0000");
    }

    [Fact]
    public void LaterUnfitUnitReturnsAtomicFailureRatherThanPublishingEarlierPages()
    {
        var document = Source("N0000 N0001 N0002");
        var requests = new List<int>();
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480,
            index => { requests.Add(index); return new(index + 4, index == 0 ? 30 : 10); },
            request => new(request.Fragments.Sum(fragment => fragment.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length) * 20, 0, 0));
        plan.Pages.Should().BeEmpty(); plan.Failure.Should().NotBeNull();
        plan.Failure!.PhysicalPageIndex.Should().Be(5); plan.Failure.RequiredHeightDip.Should().Be(20);
        requests.Should().Equal(0, 1); document.Footnotes[1].PlainText.Should().Be("N0000 N0001 N0002");
    }

    [Fact]
    public void UnfitContinuationCannotLoopThroughBlankPages()
    {
        var calls = 0;
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(Source("N0000"), [1], 480,
            index => { calls++; return new(index, 10); }, _ => new(20, 0, 20));
        calls.Should().Be(2); plan.Pages.Should().BeEmpty(); plan.Failure.Should().NotBeNull();
    }

    [Fact]
    public void ResolvedNoteLayoutTravelsThroughEveryFragmentAndRegion()
    {
        var document = Source("N0000 N0001 N0002");
        var paragraph = document.Footnotes[1].Content[0];
        paragraph.Runs[0].Formatting = RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = 16 };
        paragraph.Formatting = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact,
            LineHeightPt = 20, IndentLeftPt = 18, FirstLineIndentPt = -9, SpaceAfterPt = 3, SpaceAfterIsSet = true };
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480, i => new(i, 30),
            request => new(request.Fragments.Sum(fragment => fragment.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length) * 20, 0, 0));
        plan.Failure.Should().BeNull(); plan.Pages.Should().HaveCount(3);
        foreach (var page in plan.Pages)
        {
            var layout = page.Fragments[0].Layout;
            layout.FontFamily.Should().Be("Carlito"); layout.FontSizePt.Should().Be(16);
            layout.ExactLineHeightDip.Should().BeApproximately(80d / 3, .0001);
            layout.IndentDip.Should().Be(24); layout.HangingDip.Should().Be(12); layout.GapAfterDip.Should().Be(4);
            DocumentNoteRegionPlanner.BuildFootnoteContinuationRegion(page, 480).Rows[0].Layout.Should().Be(layout);
        }
        paragraph.Runs[0].Formatting.FontSizePt.Should().Be(16);
    }

    [Fact]
    public void UnauthoredNoteLeavesHostDefaultMetricsUnspecified()
    {
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(Source("N0000"), [1], 480,
            i => new(i, 30), _ => new(20, 0, 20));
        plan.Pages[0].Fragments[0].Layout.Should().Be(NoteRowLayout.Unspecified);
    }

    [Theory]
    [InlineData(double.NaN, 0, 1)]
    [InlineData(1, 2, 1)]
    [InlineData(1, 0, double.PositiveInfinity)]
    public void InvalidHostMeasurementsFailBeforePublishingAnyPlan(double advance, double top, double bottom)
    {
        var document = Source("N0000");
        Action action = () => DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480,
            i => new(i, 30), _ => new(advance, top, bottom));
        action.Should().Throw<ArgumentOutOfRangeException>(); document.Footnotes[1].PlainText.Should().Be("N0000");
    }

    private static TextDocument Source(string text)
    {
        var document = TextDocument.CreateEmpty(); document.Footnotes.Add(1, new Footnote(1, text)); return document;
    }
}
