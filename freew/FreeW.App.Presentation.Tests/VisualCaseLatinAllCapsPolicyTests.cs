using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class VisualCaseLatinAllCapsPolicyTests
{
    private sealed record Source(string Name);

    // The first row is the bounded U032 letter-appearance control. Remaining literals specify
    // the finite application alphabet/uppercase closure; they are not new Word observations.
    [Theory]
    [InlineData("é e\u0301 A\u0301", "É E\u0301 A\u0301")]
    [InlineData("àçñöüÿ ÀÇÑÖÜŸ", "ÀÇÑÖÜŸ ÀÇÑÖÜŸ")]
    [InlineData("a\u0300 c\u0327 n\u0303 o\u0308 u\u0308 y\u0308 Y\u0308", "A\u0300 C\u0327 N\u0303 O\u0308 U\u0308 Y\u0308 Y\u0308")]
    public void ExplicitLatinPolicyPreservesCanonicalSpellingAndFullOriginalSize(string source, string visual)
    {
        var result = Project(source);
        result.IsFullySupported.Should().BeTrue(); result.Issues.Should().BeEmpty();
        result.SemanticText.Should().BeSameAs(source); result.VisualText.Should().Be(visual);
        result.VisualText.Length.Should().Be(source.Length);
        result.Clusters.Should().OnlyContain(cluster => cluster.SemanticLength == cluster.VisualLength);
        result.Clusters.Should().Contain(cluster => cluster.Outcome == VisualCaseOutcome.ProjectedEnUsAllCaps);
        result.Spans.Should().OnlyContain(span => span.SizeRole == VisualCaseSizeRole.Full
            && span.VisualFontSizePoints == 11 && span.OriginalFontStrutSizePoints == 11);
    }

    [Fact]
    public void LatinGraphemeMapKeepsOriginalTokensCallerBoundariesAndBothAffinities()
    {
        const string text = "é e\u0301 A\u0301";
        var owner = new Source("original"); var rawMap = new[] { 10, 12, 15, 16, 20, 30, 31, 40 };
        var sourceMap = VisualCaseSourceMap.Mapped(rawMap);
        var token = new VisualCaseToken<Source>(owner, 0, text.Length, sourceMap, new(11, true, false, "en-US"));
        var tokens = new[] { token };
        var result = VisualCaseProjectionPlanner.Build(text, tokens, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        result.IsFullySupported.Should().BeTrue(); result.VisualText.Should().Be("É E\u0301 A\u0301");
        tokens[0] = token with { SourceToken = new("replacement") }; rawMap[0] = 999;
        result.Tokens.Should().ContainSingle().Which.Should().BeSameAs(token);
        result.SemanticText.Should().BeSameAs(text); sourceMap.SemanticToSourceBoundaries![0].Should().Be(10);
        foreach (var (semantic, source) in new[] { (0, 10), (1, 12), (2, 15), (4, 20), (5, 30), (7, 40) })
            foreach (var affinity in new[] { MappingAffinity.Backward, MappingAffinity.Forward })
            {
                result.MapSemanticToVisual(semantic, affinity).Should().Be(semantic);
                result.MapVisualToSemantic(semantic, affinity).Should().Be(semantic);
                result.MapVisualToSource(semantic, affinity)!.SourceToken.Should().BeSameAs(owner);
                result.MapVisualToSource(semantic, affinity)!.SourceOffset.Should().Be(source);
            }
        result.MapSemanticToVisual(3, MappingAffinity.Backward).Should().Be(2);
        result.MapSemanticToVisual(3, MappingAffinity.Forward).Should().Be(4);
        result.MapVisualToSemantic(6, MappingAffinity.Backward).Should().Be(5);
        result.MapVisualToSemantic(6, MappingAffinity.Forward).Should().Be(7);
        result.MapVisualToSource(3, MappingAffinity.Backward)!.SourceOffset.Should().Be(15);
        result.MapVisualToSource(3, MappingAffinity.Forward)!.SourceOffset.Should().Be(20);
    }

    [Fact]
    public void ExistingTwoArgumentBuildRetainsAsciiDefaultAndTurkishAsciiBehavior()
    {
        const string accented = "é";
        var token = new VisualCaseToken<Source>(new("accent"), 0, 1, VisualCaseSourceMap.Identity(0, 1), new(11, true, false, "en-US"));
        var legacy = VisualCaseProjectionPlanner.Build(accented, new[] { token });
        legacy.VisualText.Should().Be(accented); legacy.IsFullySupported.Should().BeFalse();
        legacy.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedUnicodeCluster);
        Project(accented).VisualText.Should().Be("É");
        const string ascii = "i I";
        var turkish = new VisualCaseToken<Source>(new("ascii"), 0, 3, VisualCaseSourceMap.Identity(0, 3), new(11, true, false, "tr-TR"));
        var oldAscii = VisualCaseProjectionPlanner.Build(ascii, new[] { turkish });
        var optedAscii = VisualCaseProjectionPlanner.Build(ascii, new[] { turkish }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        oldAscii.VisualText.Should().Be("İ I"); optedAscii.VisualText.Should().Be(oldAscii.VisualText);
        oldAscii.IsFullySupported.Should().BeTrue(); optedAscii.IsFullySupported.Should().BeTrue();
        optedAscii.Clusters.Should().OnlyContain(cluster => cluster.Outcome == VisualCaseOutcome.ProjectedAscii);
    }

    [Theory]
    [InlineData("β δ ω ϲ ἀ")]
    [InlineData("ß ẞ ﬀ ﬁ ﬃ Æ Ø")]
    [InlineData("𐐨 𐐀 😀")]
    [InlineData("e\u0301\u0301 e\u0327 A\u030A\u0301 i\u0307")]
    public void OptInDoesNotEnableUnlistedClustersExpansionsOrStackedAccents(string source)
    {
        var result = Project(source);
        result.VisualText.Should().Be(source); result.SemanticText.Should().BeSameAs(source);
        result.IsFullySupported.Should().BeFalse();
        result.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.UnsupportedUnicodeCluster);
        result.Clusters.Should().NotContain(cluster => cluster.Outcome == VisualCaseOutcome.ProjectedEnUsAllCaps);
    }

    [Fact]
    public void NewAlphabetRequiresExactEnglishAllCapsAndRetainsOtherModeRefusals()
    {
        foreach (var language in new string?[] { null, "en", "en-GB", "tr-TR", "el-GR" })
        {
            var result = Project("é", language);
            result.IsFullySupported.Should().BeFalse(); result.VisualText.Should().Be("é");
        }
        foreach (var (paragraph, run) in new[] { (true, false), (false, true), (true, true) })
        {
            var result = Project("é", paragraphRtl: paragraph, runRtl: run);
            result.IsFullySupported.Should().BeFalse(); result.VisualText.Should().Be("é");
        }
        var small = Project("é", small: true);
        small.IsFullySupported.Should().BeFalse(); small.VisualText.Should().Be("é");
        small.Spans.Should().OnlyContain(span => span.SizeRole == VisualCaseSizeRole.Full);
        var both = new VisualCaseToken<Source>(new("invalid flags"), 0, 1, VisualCaseSourceMap.Identity(0, 1), new(11, true, true, "en-US"));
        var invalid = VisualCaseProjectionPlanner.Build("é", new[] { both }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        invalid.IsFullySupported.Should().BeFalse(); invalid.VisualText.Should().Be("é");
        invalid.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.InvalidCombinedCaseFlags);
    }

    [Fact]
    public void CrossTokenCombiningAndMalformedSourceKeepExistingBoundariesAndRefusal()
    {
        var left = new Source("base"); var right = new Source("mark");
        var split = VisualCaseProjectionPlanner.Build("e\u0301", new[]
        {
            new VisualCaseToken<Source>(left, 0, 1, VisualCaseSourceMap.Identity(10, 1), new(11, true, false, "en-US")),
            new VisualCaseToken<Source>(right, 1, 1, VisualCaseSourceMap.Identity(20, 1), new(11, true, false, "en-US")),
        }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
        split.VisualText.Should().Be("e\u0301"); split.IsFullySupported.Should().BeFalse();
        split.Issues.Should().Contain(issue => issue.Reason == VisualCaseIssueReason.CrossTokenCaseCluster);
        split.Spans.Select(span => span.SourceTokenIndex).Should().Equal(0, 1);
        split.MapVisualToSemantic(1, MappingAffinity.Backward).Should().Be(0);
        split.MapVisualToSemantic(1, MappingAffinity.Forward).Should().Be(2);
        var malformed = new string((char)0xd800, 1); var invalid = Project(malformed);
        invalid.SemanticText.Should().BeSameAs(malformed); invalid.VisualText.Should().Be(malformed);
        invalid.VisualText[0].Should().Be((char)0xd800); invalid.IsFullySupported.Should().BeFalse();
    }

    [Fact]
    public void UnknownProjectionPolicyCannotSilentlyChooseAnAlphabet()
    {
        var token = new VisualCaseToken<Source>(new("source"), 0, 1, VisualCaseSourceMap.Identity(0, 1), new(11, true, false, "en-US"));
        foreach (var policy in new[] { (VisualCaseProjectionPolicy)(-1), (VisualCaseProjectionPolicy)99 })
        {
            var error = Assert.Throws<ArgumentOutOfRangeException>(() => VisualCaseProjectionPlanner.Build("é", new[] { token }, policy));
            error.ParamName.Should().Be("policy");
        }
    }

    private static VisualCaseProjection<Source> Project(string source, string? language = "en-US", bool small = false,
        bool paragraphRtl = false, bool runRtl = false) => VisualCaseProjectionPlanner.Build(source, new[]
        {
            new VisualCaseToken<Source>(new("source"), 0, source.Length, VisualCaseSourceMap.Identity(0, source.Length),
                new(11, !small, small, language, paragraphRtl, runRtl)),
        }, VisualCaseProjectionPolicy.EnUsBoundedAllCaps);
}
