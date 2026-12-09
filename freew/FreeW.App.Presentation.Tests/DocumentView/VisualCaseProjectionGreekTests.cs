using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests.DocumentView;

// The full U023 literal is Word-backed. Applying its observed cluster values elsewhere is
// the explicit finite application policy, not a universal Greek/context/normalization claim.
public sealed class VisualCaseProjectionGreekTests
{
    private const string SourceText = "σ ς Σ ά α\u0301 ΐ ᾀ";
    private const string VisibleText = "Σ Σ Σ Ά Α\u0301 Ϊ ᾀ";
    private sealed record Source(string Name);

    [Fact]
    public void WholeObservedU023RetainsCallerOwnersAndUtf16GraphemeAffinity()
    {
        var left = new Source("first source"); var middle = new Source("accented source"); var right = new Source("preserved source");
        var first = new VisualCaseToken<Source>(left, 0, 6, VisualCaseSourceMap.Identity(10, 6), Format(11));
        var second = new VisualCaseToken<Source>(middle, 6, 7, VisualCaseSourceMap.Identity(30, 7), Format(14));
        var third = new VisualCaseToken<Source>(right, 13, 1, VisualCaseSourceMap.Identity(70, 1), Format(9));
        var tokens = new[] { first, second, third };
        var result = VisualCaseProjectionPlanner.Build(SourceText, tokens, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);

        result.SemanticText.Should().BeSameAs(SourceText); result.SemanticText.Length.Should().Be(14);
        result.VisualText.Should().Be(VisibleText); result.VisualText.Length.Should().Be(14);
        result.IsFullySupported.Should().BeTrue(); result.Issues.Should().BeEmpty();
        result.Tokens[0].Should().BeSameAs(first); result.Tokens[1].Should().BeSameAs(second); result.Tokens[2].Should().BeSameAs(third);
        result.Clusters.Select(cluster => (cluster.SemanticStart, cluster.SemanticLength, cluster.VisualStart, cluster.VisualLength))
            .Should().Equal((0, 1, 0, 1), (1, 1, 1, 1), (2, 1, 2, 1), (3, 1, 3, 1), (4, 1, 4, 1), (5, 1, 5, 1),
                (6, 1, 6, 1), (7, 1, 7, 1), (8, 2, 8, 2), (10, 1, 10, 1), (11, 1, 11, 1), (12, 1, 12, 1), (13, 1, 13, 1));
        result.Spans.Should().Equal(
            new VisualCaseSpan(0, 0, 6, 0, 6, VisualCaseSizeRole.Full, 11, 11),
            new VisualCaseSpan(1, 6, 7, 6, 7, VisualCaseSizeRole.Full, 14, 14),
            new VisualCaseSpan(2, 13, 1, 13, 1, VisualCaseSizeRole.Full, 9, 9));
        // Unchanged Σ/ᾀ are positively admitted, so they do not retire the other case changes.
        result.Clusters.Single(cluster => cluster.SemanticStart == 4).Outcome.Should().NotBe(VisualCaseOutcome.SourcePreservingFallback);
        result.Clusters.Single(cluster => cluster.SemanticStart == 13).Outcome.Should().Be(VisualCaseOutcome.ProjectedEnUsAllCaps);

        foreach (var boundary in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14 })
            foreach (var affinity in new[] { MappingAffinity.Backward, MappingAffinity.Forward })
            {
                result.MapSemanticToVisual(boundary, affinity).Should().Be(boundary);
                result.MapVisualToSemantic(boundary, affinity).Should().Be(boundary);
            }
        result.MapSemanticToVisual(9, MappingAffinity.Backward).Should().Be(8);
        result.MapSemanticToVisual(9, MappingAffinity.Forward).Should().Be(10);
        result.MapVisualToSemantic(9, MappingAffinity.Backward).Should().Be(8);
        result.MapVisualToSemantic(9, MappingAffinity.Forward).Should().Be(10);
        result.MapVisualToSource(9, MappingAffinity.Backward).Should().Be(new VisualCaseSourcePosition<Source>(middle, 1, 32));
        result.MapVisualToSource(9, MappingAffinity.Forward).Should().Be(new VisualCaseSourcePosition<Source>(middle, 1, 34));
        result.MapVisualToSource(6, MappingAffinity.Backward).Should().Be(new VisualCaseSourcePosition<Source>(left, 0, 16));
        result.MapVisualToSource(6, MappingAffinity.Forward).Should().Be(new VisualCaseSourcePosition<Source>(middle, 1, 30));
        result.MapVisualToSource(6, MappingAffinity.Backward)!.SourceToken.Should().BeSameAs(left);
        result.MapVisualToSource(6, MappingAffinity.Forward)!.SourceToken.Should().BeSameAs(middle);
        result.MapVisualToSource(13, MappingAffinity.Backward).Should().Be(new VisualCaseSourcePosition<Source>(middle, 1, 37));
        result.MapVisualToSource(13, MappingAffinity.Forward).Should().Be(new VisualCaseSourcePosition<Source>(right, 2, 70));
        result.MapVisualToSource(14, MappingAffinity.Forward)!.SourceToken.Should().BeSameAs(right);
        first.SourceMap.SemanticToSourceBoundaries.Should().Equal(10, 11, 12, 13, 14, 15, 16);
        second.SourceMap.SemanticToSourceBoundaries.Should().Equal(30, 31, 32, 33, 34, 35, 36, 37);
        third.SourceMap.SemanticToSourceBoundaries.Should().Equal(70, 71);
        tokens.Should().Equal(first, second, third);
    }

    [Theory]
    [InlineData("σ", "Σ")]
    [InlineData("ς", "Σ")]
    [InlineData("Σ", "Σ")]
    [InlineData("ά", "Ά")]
    [InlineData("α\u0301", "Α\u0301")]
    [InlineData("ΐ", "Ϊ")]
    [InlineData("ᾀ", "ᾀ")]
    public void FiniteApplicationProfileAdmitsEveryObservedClusterIncludingPreservedValues(string source, string visible)
    {
        var owner = new Source("literal source");
        var token = new VisualCaseToken<Source>(owner, 0, source.Length, VisualCaseSourceMap.Identity(20, source.Length), Format(11));
        var result = VisualCaseProjectionPlanner.Build(source, new[] { token }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);

        result.IsFullySupported.Should().BeTrue(); result.Issues.Should().BeEmpty();
        result.SemanticText.Should().BeSameAs(source); result.VisualText.Should().Be(visible);
        result.VisualText.Length.Should().Be(source.Length);
        result.Clusters.Should().ContainSingle().Which.Outcome.Should().Be(VisualCaseOutcome.ProjectedEnUsAllCaps);
        result.Spans.Should().ContainSingle().Which.Should().Be(
            new VisualCaseSpan(0, 0, source.Length, 0, visible.Length, VisualCaseSizeRole.Full, 11, 11));
        result.MapVisualToSource(0, MappingAffinity.Forward)!.SourceToken.Should().BeSameAs(owner);
        result.MapVisualToSource(visible.Length, MappingAffinity.Backward)!.SourceOffset.Should().Be(20 + source.Length);
        token.Format.ResolvedLanguageTag.Should().Be("en-US");
    }

    [Fact]
    public void OriginalOverloadStillReportsItsAsciiOnlyBoundaryWithoutOptingOtherCallersIn()
    {
        var token = new VisualCaseToken<Source>(new("source"), 0, SourceText.Length,
            VisualCaseSourceMap.Identity(0, SourceText.Length), Format(11));
        var original = VisualCaseProjectionPlanner.Build(SourceText, new[] { token });
        original.VisualText.Should().Be(SourceText); original.IsFullySupported.Should().BeFalse();
        original.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedUnicodeCluster);
        // The same exact token succeeds only with the explicit caller policy.
        var optedIn = VisualCaseProjectionPlanner.Build(SourceText, new[] { token }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        optedIn.IsFullySupported.Should().BeTrue(); optedIn.VisualText.Should().Be(VisibleText);
    }

    [Theory]
    [InlineData("el-GR", true, false, false, false)]
    [InlineData("en", true, false, false, false)]
    [InlineData("en-US", false, true, false, false)]
    [InlineData("en-US", true, true, false, false)]
    [InlineData("en-US", true, false, true, true)]
    public void OptInDoesNotAuthorizeUnmeasuredLocaleModeOrRtl(string language, bool caps, bool small, bool paragraphRtl, bool runRtl)
    {
        const string source = "α\u0301";
        var token = new VisualCaseToken<Source>(new("source"), 0, source.Length, VisualCaseSourceMap.Identity(0, source.Length),
            new(11, caps, small, language, paragraphRtl, runRtl));
        var result = VisualCaseProjectionPlanner.Build(source, new[] { token }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        result.SemanticText.Should().BeSameAs(source); result.VisualText.Should().Be(source);
        result.IsFullySupported.Should().BeFalse(); result.Issues.Should().NotBeEmpty();
        result.Spans.Should().OnlyContain(span => span.SizeRole == VisualCaseSizeRole.Full);
    }

    [Fact]
    public void UnobservedGreekClusterRemainsExplicitRatherThanBeingDeletedOrImplicitlyCased()
    {
        const string source = "σ β ᾀ";
        var token = new VisualCaseToken<Source>(new("source"), 0, source.Length, VisualCaseSourceMap.Identity(0, source.Length), Format(11));
        var result = VisualCaseProjectionPlanner.Build(source, new[] { token }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        result.SemanticText.Should().Be(source); result.VisualText.Should().Be("Σ β ᾀ"); result.IsFullySupported.Should().BeFalse();
        result.Issues.Should().ContainSingle().Which.Should().Be(new VisualCaseIssue(2, 1, 0, VisualCaseIssueReason.UnsupportedUnicodeCluster));
        result.MapVisualToSource(3, MappingAffinity.Forward)!.SourceOffset.Should().Be(3);
    }

    [Fact]
    public void CrossTokenAlphaAcuteStillRequiresWholeClusterAuthority()
    {
        var left = new Source("base owner"); var right = new Source("mark owner");
        var first = new VisualCaseToken<Source>(left, 0, 1, VisualCaseSourceMap.Identity(10, 1), Format(11));
        var second = new VisualCaseToken<Source>(right, 1, 1, VisualCaseSourceMap.Identity(30, 1), Format(11));
        var result = VisualCaseProjectionPlanner.Build("α\u0301", new[] { first, second }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        result.VisualText.Should().Be("α\u0301"); result.IsFullySupported.Should().BeFalse(); result.Spans.Should().HaveCount(2);
        result.Issues.Should().OnlyContain(issue => issue.Reason == VisualCaseIssueReason.CrossTokenCaseCluster);
        result.MapVisualToSource(1, MappingAffinity.Backward).Should().Be(new VisualCaseSourcePosition<Source>(left, 0, 10));
        result.MapVisualToSource(1, MappingAffinity.Forward).Should().Be(new VisualCaseSourcePosition<Source>(right, 1, 31));
    }

    private static VisualCaseFormat Format(double nominal) => new(nominal, true, false, "en-US");
}
