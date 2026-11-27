using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class VisualCaseProjectionTests
{
    private sealed record Source(string Name);

    private static VisualCaseProjection<Source> Project(string text, bool caps = false, bool small = false,
        double size = 11, string? language = "en-US", bool paragraphRtl = false, bool runRtl = false)
    {
        return VisualCaseProjectionPlanner.Build(text, new[]
        {
            new VisualCaseToken<Source>(new("source"), 0, text.Length,
                VisualCaseSourceMap.Identity(0, text.Length),
                new(size, caps, small, language, paragraphRtl, runRtl))
        });
    }

    [Fact]
    public void EnglishSmallCaps_PreservesSemanticIdentityAndOriginalCaseSizeRoles()
    {
        const string source = "aA a A 0()";
        var result = Project(source, small: true);

        result.SemanticText.Should().BeSameAs(source);
        result.VisualText.Should().Be("AA A A 0()");
        result.IsFullySupported.Should().BeTrue();
        result.Spans.Where(span => span.SizeRole == VisualCaseSizeRole.ReducedSmallCapital)
            .Select(span => result.VisualText.Substring(span.VisualStart, span.VisualLength)).Should().Equal("A", " A ", " ");
        result.Spans.Should().OnlyContain(span => span.OriginalFontStrutSizePoints == 11);
        result.Spans.Where(span => span.SizeRole == VisualCaseSizeRole.Full)
            .Should().OnlyContain(span => span.VisualFontSizePoints == 11);
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(7, 5.5)]
    [InlineData(8, 6.5)]
    [InlineData(9, 7)]
    [InlineData(10, 8)]
    [InlineData(11, 9)]
    [InlineData(12, 9.5)]
    [InlineData(13, 10.5)]
    [InlineData(14, 11)]
    [InlineData(16, 13)]
    [InlineData(18, 14.5)]
    [InlineData(20, 16)]
    [InlineData(24, 19)]
    [InlineData(28, 22.5)]
    [InlineData(36, 29)]
    [InlineData(8.5, 7)]
    [InlineData(10.5, 8.5)]
    [InlineData(11.5, 9)]
    [InlineData(23.5, 19)]
    public void ObservedAsciiSizeControls_UseInferredNominalPolicyWithoutPdfQuantization(double nominal, double reduced)
    {
        var result = Project("a A 0()", small: true, size: nominal);

        result.Spans.Where(span => span.SizeRole == VisualCaseSizeRole.ReducedSmallCapital)
            .Should().OnlyContain(span => span.VisualFontSizePoints == reduced);
        result.Spans.Should().OnlyContain(span => span.OriginalFontStrutSizePoints == nominal);
    }

    [Fact]
    public void HalfPointMidpoint_UsesExplicitApplicationPolicy_NotAWordCorpusAssertion()
    {
        Project("a", small: true, size: 5.3125).Spans.Single().VisualFontSizePoints.Should().Be(4.5);
    }

    [Theory]
    [InlineData("aaa", "AAA", 9)]
    [InlineData("AAA", "AAA", 11)]
    [InlineData("   ", "   ", 9)]
    public void LowerUpperAndSpaceOnlyControls_RetainFullSourceStrut(string source, string visual, double size)
    {
        var result = Project(source, small: true);
        result.VisualText.Should().Be(visual);
        result.Spans.Single().VisualFontSizePoints.Should().Be(size);
        result.Spans.Single().OriginalFontStrutSizePoints.Should().Be(11);
    }

    [Theory]
    [InlineData("en-US", "I I")]
    [InlineData("en-GB", "I I")]
    [InlineData("tr-TR", "İ I")]
    public void ResolvedLanguage_DeterminesAsciiIWithoutChangingStoredText(string language, string expected)
    {
        var result = Project("i I", caps: true, language: language);
        result.VisualText.Should().Be(expected);
        result.SemanticText.Should().Be("i I");
        result.MapVisualToSource(1, MappingAffinity.Forward)!.SourceOffset.Should().Be(1);
    }

    [Theory]
    [InlineData("ß")]
    [InlineData("ﬃ")]
    [InlineData("σ")]
    [InlineData("𐐨")]
    [InlineData("😀")]
    [InlineData("e\u0301")]
    public void UnsupportedUnicode_IsPreservedAndExplicit(string text)
    {
        var result = Project(text, small: true);
        result.VisualText.Should().Be(text);
        result.SemanticText.Should().Be(text);
        result.IsFullySupported.Should().BeFalse();
        result.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedUnicodeCluster);
        result.Spans.Should().OnlyContain(span => span.SizeRole == VisualCaseSizeRole.Full);
    }

    [Fact]
    public void MalformedUtf16_IsPreservedWithoutReplacementOrNormalization()
    {
        var raw = new string((char)0xd800, 1);
        var result = Project(raw, caps: true);
        result.VisualText.Should().Be(raw);
        result.VisualText[0].Should().Be((char)0xd800);
        result.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedUnicodeCluster);
    }

    [Fact]
    public void CombiningAndSupplementaryInteriors_AreNeverCaretStops()
    {
        var result = Project("e\u0301😀");
        result.MapVisualToSemantic(1, MappingAffinity.Backward).Should().Be(0);
        result.MapVisualToSemantic(1, MappingAffinity.Forward).Should().Be(2);
        result.MapSemanticToVisual(3, MappingAffinity.Backward).Should().Be(2);
        result.MapSemanticToVisual(3, MappingAffinity.Forward).Should().Be(4);
    }

    [Fact]
    public void SemanticCrLfMap_IsComposedWithoutGuessingOrMutatingCallerMaps()
    {
        var source = new Source("raw i CRLF x");
        var boundaries = new[] { 4, 5, 7, 8 };
        var map = VisualCaseSourceMap.Mapped(boundaries);
        var result = VisualCaseProjectionPlanner.Build("i\nx", new[]
        {
            new VisualCaseToken<Source>(source, 0, 1, VisualCaseSourceMap.Mapped(boundaries[..2]), new(11, true, false, "tr-TR")),
            new VisualCaseToken<Source>(source, 1, 1, VisualCaseSourceMap.Mapped(boundaries[1..3]), new(11, false, false, "tr-TR")),
            new VisualCaseToken<Source>(source, 2, 1, VisualCaseSourceMap.Mapped(boundaries[2..]), new(11, true, false, "tr-TR"))
        });
        result.VisualText.Should().Be("İ\nX");
        result.MapVisualToSource(2, MappingAffinity.Forward)!.SourceOffset.Should().Be(7);
        result.MapVisualToSource(1, MappingAffinity.Backward)!.SourceToken.Should().BeSameAs(source);
        boundaries.Should().Equal(4, 5, 7, 8);
        boundaries[1] = 100;
        map.SemanticToSourceBoundaries![1].Should().Be(5);
    }

    [Fact]
    public void SharedBoundaryAffinity_RetainsDistinctRunIdentities()
    {
        var left = new Source("left"); var right = new Source("right");
        var result = VisualCaseProjectionPlanner.Build("ab", new[]
        {
            new VisualCaseToken<Source>(left, 0, 1, VisualCaseSourceMap.Identity(10, 1), new(11, true, false, "en-US")),
            new VisualCaseToken<Source>(right, 1, 1, VisualCaseSourceMap.Identity(20, 1), new(11, true, false, "en-US"))
        });
        result.MapVisualToSource(1, MappingAffinity.Backward).Should().Be(new VisualCaseSourcePosition<Source>(left, 0, 11));
        result.MapVisualToSource(1, MappingAffinity.Forward).Should().Be(new VisualCaseSourcePosition<Source>(right, 1, 20));
    }

    [Fact]
    public void AtomicDisplay_HasOnlyCallerAuthorizedSourceEndpoints()
    {
        var result = VisualCaseProjectionPlanner.Build("page", new[]
        {
            new VisualCaseToken<Source>(new("field"), 0, 4, VisualCaseSourceMap.Atomic(10, 0), new(11, true, false, "en-US"))
        });
        result.MapVisualToSemantic(2, MappingAffinity.Backward).Should().Be(0);
        result.MapVisualToSemantic(2, MappingAffinity.Forward).Should().Be(4);
        result.MapVisualToSource(2, MappingAffinity.Forward)!.SourceOffset.Should().Be(10);
    }

    [Fact]
    public void CrossRunCombiningCluster_PreservesPhysicalTokensAndDoesNotPartiallyCase()
    {
        var result = VisualCaseProjectionPlanner.Build("e\u0301", new[]
        {
            new VisualCaseToken<Source>(new("base"), 0, 1, VisualCaseSourceMap.Identity(0, 1), new(11, true, false, "en-US")),
            new VisualCaseToken<Source>(new("mark"), 1, 1, VisualCaseSourceMap.Atomic(0, 1), new(11, true, false, "en-US"))
        });
        result.VisualText.Should().Be("e\u0301");
        result.Clusters.Should().ContainSingle(); result.Spans.Should().HaveCount(2);
        result.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.CrossTokenCaseCluster);
        result.MapVisualToSemantic(1, MappingAffinity.Backward).Should().Be(0);
        result.MapVisualToSemantic(1, MappingAffinity.Forward).Should().Be(2);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("he-IL")]
    [InlineData("ar-SA")]
    public void MeasuredBothRtlAllCapsContext_PreservesAsciiWithDistinctOutcome(string language)
    {
        var result = Project("abc XYZ i I", caps: true, language: language, paragraphRtl: true, runRtl: true);
        result.VisualText.Should().Be("abc XYZ i I");
        result.IsFullySupported.Should().BeTrue();
        result.Clusters.Should().OnlyContain(cluster => cluster.Outcome == VisualCaseOutcome.ObservedBothRtlAllCapsSuppression);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void UnmeasuredRtlCombinations_AreExplicitFallback(bool paragraph, bool run, bool small)
    {
        var result = Project("abc", caps: !small, small: small, paragraphRtl: paragraph, runRtl: run);
        result.VisualText.Should().Be("abc"); result.IsFullySupported.Should().BeFalse();
        result.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedRtlCombination);
    }

    [Fact]
    public void UnknownLanguageAndInvalidBothFlags_NeverSelectAnImplicitCasePolicy()
    {
        Project("abc", caps: true, language: null).Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedLanguage);
        Project("abc", caps: true, small: true).Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.InvalidCombinedCaseFlags);
        Project("abc", caps: true, small: true).VisualText.Should().Be("abc");
    }

    [Fact]
    public void TinyRoundedSize_IsExplicitFallbackRatherThanZeroOrClamp()
    {
        var result = Project("a", small: true, size: 0.1);
        result.VisualText.Should().Be("a"); result.Spans.Single().VisualFontSizePoints.Should().Be(0.1);
        result.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedSize);
    }

    [Fact]
    public void EmptyInput_HasNoInventedSourcePosition()
    {
        var result = VisualCaseProjectionPlanner.Build("", Array.Empty<VisualCaseToken<Source>>());
        result.VisualText.Should().BeEmpty(); result.MapVisualToSource(0, MappingAffinity.Forward).Should().BeNull();
    }

    [Fact]
    public void AtomicAndGraphemeConstraints_ComposeBeforeChoosingASourceToken()
    {
        var left = new Source("atomic"); var right = new Source("mark and b");
        var result = VisualCaseProjectionPlanner.Build("ae\u0301b", new[]
        {
            new VisualCaseToken<Source>(left, 0, 2, VisualCaseSourceMap.Atomic(10, 1), new(11, false, false, "en-US")),
            new VisualCaseToken<Source>(right, 2, 2, VisualCaseSourceMap.Identity(20, 2), new(11, false, false, "en-US"))
        });
        // Neither the atomic interior at1 nor its end inside the e+mark grapheme at2 is legal.
        result.MapVisualToSemantic(1, MappingAffinity.Backward).Should().Be(0);
        result.MapVisualToSemantic(1, MappingAffinity.Forward).Should().Be(3);
        result.MapVisualToSource(2, MappingAffinity.Forward).Should().Be(new VisualCaseSourcePosition<Source>(right, 1, 21));
    }

    [Fact]
    public void ProjectionSnapshotsTokensAndKeepsEveryAsciiCaretSourceBoundary()
    {
        var original = new Source("original");
        var token = new VisualCaseToken<Source>(original, 0, 3, VisualCaseSourceMap.Identity(10, 3), new(11, false, true, "tr-TR"));
        var tokens = new[] { token };
        var result = VisualCaseProjectionPlanner.Build("i A", tokens);
        tokens[0] = token with { SourceToken = new("replacement") };
        result.Tokens[0].Should().BeSameAs(token);
        for (var boundary = 0; boundary <= 3; boundary++)
            foreach (var affinity in new[] { MappingAffinity.Backward, MappingAffinity.Forward })
            {
                result.MapSemanticToVisual(boundary, affinity).Should().Be(boundary);
                result.MapVisualToSource(boundary, affinity).Should().Be(new VisualCaseSourcePosition<Source>(original, 0, 10 + boundary));
            }
        result.SemanticText.Should().Be("i A"); result.VisualText.Should().Be("İ A");
    }

    [Fact]
    public void MissingBoundaryMapsAndNonvisualTokens_AreRejectedRatherThanInferred()
    {
        Action missing = () => VisualCaseProjectionPlanner.Build("ab", new[]
        {
            new VisualCaseToken<Source>(new("short map"), 0, 2, VisualCaseSourceMap.Mapped(new[] { 0, 2 }), new(11, false, false, "en-US"))
        });
        Action nonvisual = () => VisualCaseProjectionPlanner.Build("", new[]
        {
            new VisualCaseToken<Source>(new("nonvisual"), 0, 0, VisualCaseSourceMap.Identity(0, 0), new(11, false, false, "en-US"))
        });
        missing.Should().Throw<ArgumentException>(); nonvisual.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void InvalidCoverageAndSourceMaps_FailInsteadOfInventingMappings()
    {
        Action gap = () => VisualCaseProjectionPlanner.Build("ab", new[]
        {
            new VisualCaseToken<Source>(new("gap"), 1, 1, VisualCaseSourceMap.Identity(0, 1), new(11, true, false, "en-US"))
        });
        gap.Should().Throw<ArgumentException>();
        Action decreasing = () => VisualCaseSourceMap.Mapped(new[] { 2, 1 });
        decreasing.Should().Throw<ArgumentException>();
        Action invalidSize = () => Project("a", size: double.NaN);
        invalidSize.Should().Throw<ArgumentOutOfRangeException>();
    }
}
