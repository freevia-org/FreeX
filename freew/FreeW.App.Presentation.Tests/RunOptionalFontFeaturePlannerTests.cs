using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class RunOptionalFontFeaturePlannerTests
{
    [Theory]
    [InlineData(null, 12d, 10d, false)]
    [InlineData(0d, 12d, 10d, false)] // Existing FreeW model reset convention, not a raw XML-zero claim.
    [InlineData(20d, 12d, 10d, false)]
    [InlineData(12d, 12d, 10d, true)]
    [InlineData(8d, 12d, 10d, true)]
    [InlineData(12d, null, 12d, true)]
    [InlineData(12d, null, 10d, false)]
    public void KerningUsesResolvedSourceSizeAndPositiveThreshold(
        double? threshold, double? size, double fallbackSize, bool expected)
    {
        var plan = RunOptionalFontFeaturePlanner.Build(new RunFormatting
            { KerningMinSizePt = threshold, FontSizePt = size }, fallbackSize);
        plan.Kerning.Should().Be(expected);
    }

    [Theory]
    [InlineData(LigatureMode.None, false, false, false, false)]
    [InlineData(LigatureMode.NoneExplicit, false, false, false, false)]
    [InlineData(LigatureMode.Standard, true, false, false, false)]
    [InlineData(LigatureMode.Contextual, false, true, false, false)]
    [InlineData(LigatureMode.StandardContextual, true, true, false, false)]
    [InlineData(LigatureMode.Historical, false, false, true, false)]
    [InlineData(LigatureMode.Discretional, false, false, false, true)]
    [InlineData(LigatureMode.StandardHistorical, true, false, true, false)]
    [InlineData(LigatureMode.ContextualHistorical, false, true, true, false)]
    [InlineData(LigatureMode.StandardContextualHistorical, true, true, true, false)]
    [InlineData(LigatureMode.ContextualDiscretional, false, true, false, true)]
    [InlineData(LigatureMode.StandardDiscretional, true, false, false, true)]
    [InlineData(LigatureMode.StandardContextualDiscretional, true, true, false, true)]
    [InlineData(LigatureMode.HistoricalDiscretional, false, false, true, true)]
    [InlineData(LigatureMode.StandardHistoricalDiscretional, true, false, true, true)]
    [InlineData(LigatureMode.ContextualHistoricalDiscretional, false, true, true, true)]
    [InlineData(LigatureMode.All, true, true, true, true)]
    [InlineData((LigatureMode)(-1), false, false, false, false)]
    [InlineData((LigatureMode)99, false, false, false, false)]
    public void LigatureModesSelectOnlyTheirNamedOptionalFamilies(
        LigatureMode mode, bool standard, bool contextual, bool historical, bool discretionary)
    {
        var plan = RunOptionalFontFeaturePlanner.Build(new RunFormatting { Ligatures = mode }, 12);
        plan.StandardLigatures.Should().Be(standard);
        plan.ContextualLigatures.Should().Be(contextual);
        plan.HistoricalLigatures.Should().Be(historical);
        plan.DiscretionaryLigatures.Should().Be(discretionary);
    }

    [Theory]
    [InlineData(VerticalAlign.Superscript)]
    [InlineData(VerticalAlign.Subscript)]
    public void SourceSizeAtThresholdIsNotReducedByVerticalAlignment(VerticalAlign alignment)
    {
        // The compositor must pass this logical format before making a smaller paint-size copy.
        var source = new RunFormatting { FontSizePt = 12, KerningMinSizePt = 12, VerticalAlign = alignment };
        RunOptionalFontFeaturePlanner.Build(source, 10).Kerning.Should().BeTrue();
    }

    [Fact]
    public void DefaultMaskIsExplicitAndLeavesRequiredCompositionAndScriptFeaturesUntouched()
    {
        var features = RunOptionalFontFeaturePlanner.Build(RunFormatting.Default, 12).Features;
        features.Select(feature => feature.Tag).Should().Equal("kern", "liga", "clig", "hlig", "dlig", "calt");
        features.Should().OnlyContain(feature => feature.Value == 0);
        features.Should().NotContain(feature => feature.Tag == "ccmp" || feature.Tag == "mark" || feature.Tag == "mkmk" || feature.Tag == "rlig" || feature.Tag == "rclt");
    }

    [Fact]
    public void OptionalPolicyDoesNotChangeSingleGlyphPlannerAdmissionContract()
    {
        var formatting = new RunFormatting { KerningMinSizePt = 12, Ligatures = LigatureMode.All };
        var legacy = RunOpenTypeFeaturePlanner.Build(formatting);
        legacy.HasFeatures.Should().BeFalse();
        legacy.AvaloniaFeatureSettings.Should().BeEmpty();
    }
}
