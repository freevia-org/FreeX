using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class ContextualAlternatesPolicyTests
{
    private const string OnXml = "<w14:cntxtAlts w14:val=\"1\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" />";
    private const string OffXml = "<w14:cntxtAlts w14:val=\"0\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" />";
    private const string GlowXml = "<w14:glow w14:rad=\"0\" xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\"><w14:srgbClr w14:val=\"102030\" /></w14:glow>";

    [Fact]
    public void ContextualAlternatesDefaultOffDoesNotMaskRequiredScriptFeatures()
    {
        var features = RunOptionalFontFeaturePlanner.Build(RunFormatting.Default, 12).Features;
        features.Should().ContainSingle(feature => feature.Tag == "calt" && feature.Value == 0,
            "Word's omitted effective contextual-alternates property must override the font default");
        features.Should().NotContain(feature => feature.Tag == "ccmp" || feature.Tag == "mark"
            || feature.Tag == "mkmk" || feature.Tag == "rlig" || feature.Tag == "rclt");
        // The established five-argument record API and the 17-mode ligature contract remain intact.
        var legacy = new RunOptionalFontFeaturePlan(false, false, false, false, false);
        legacy.ContextualLigatures.Should().BeFalse();
        RunOpenTypeFeaturePlanner.Build(RunFormatting.Default).HasFeatures.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, LigatureMode.NoneExplicit, false)]
    [InlineData(true, LigatureMode.NoneExplicit, false)]
    [InlineData(false, LigatureMode.Contextual, true)]
    [InlineData(true, LigatureMode.Contextual, true)]
    public void ContextualAlternatesAndContextualLigaturesAreIndependent(
        bool alternates, LigatureMode ligatures, bool contextualLigatures)
    {
        // Only schema-valid w14 values are used. Invalid Word XML repair is unmeasured and outside
        // this contract; no base w:ST_OnOff on/off spelling or guessed compatibility rule is assumed.
        var xml = $"<w14:cntxtAlts w14:val=\"{(alternates ? "1" : "0")}\" xmlns:w14=\"{RunTextEffects.Namespace}\" />";
        var effects = new RunTextEffects { ContextualAlternates = xml };
        var formatting = new RunFormatting { TextEffects = effects, Ligatures = ligatures };
        var features = RunOptionalFontFeaturePlanner.Build(formatting, 12).Features;
        features.Should().ContainSingle(feature => feature.Tag == "calt" && feature.Value == (alternates ? 1 : 0));
        features.Should().ContainSingle(feature => feature.Tag == "clig" && feature.Value == (contextualLigatures ? 1 : 0));
        formatting.TextEffects.Should().BeSameAs(effects);
        formatting.TextEffects!.ContextualAlternates.Should().Be(xml);
        RunOpenTypeFeaturePlanner.Build(formatting).HasFeatures.Should().BeFalse(
            "calt must not broaden the existing ss/number single-glyph admission contract");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    public void SchemaValidValuesAndMissingValHaveTheirOwnMeaning(string? value, bool expected)
    {
        var attribute = value is null ? string.Empty : $" w14:val=\"{value}\"";
        var xml = $"<w14:cntxtAlts{attribute} xmlns:w14=\"{RunTextEffects.Namespace}\" />";
        RunContextualAlternatesCodec.Read(xml).Should().Be(expected);
        var formatting = new RunFormatting { TextEffects = new RunTextEffects { ContextualAlternates = xml } };
        CaltValue(formatting).Should().Be(expected ? 1 : 0);
        formatting.TextEffects!.ContextualAlternates.Should().Be(xml);
    }

    [Fact]
    public void ElementAndValUseNamespaceIdentityRatherThanThePrefixSpelling()
    {
        var prefixed = $"<alternate:cntxtAlts alternate:val=\"1\" xmlns:alternate=\"{RunTextEffects.Namespace}\" />";
        var defaultNamespace = $"<cntxtAlts xmlns=\"{RunTextEffects.Namespace}\" xmlns:a=\"{RunTextEffects.Namespace}\" a:val=\"0\" />";
        RunContextualAlternatesCodec.Read(prefixed).Should().BeTrue();
        RunContextualAlternatesCodec.Read(defaultNamespace).Should().BeFalse();
    }

    [Theory]
    [InlineData("on")]
    [InlineData("off")]
    [InlineData("True")]
    [InlineData("False")]
    [InlineData("TRUE")]
    [InlineData(" true ")]
    [InlineData("")]
    [InlineData("2")]
    [InlineData("-1")]
    public void InvalidLexemesStayOpaqueAndUseConservativeFreeWOff(string value)
    {
        // These are outside w14:ST_OnOff. Off is this renderer's conservative repair policy;
        // it does not assert how Microsoft Word repairs malformed input.
        AssertConservativeOff($"<w14:cntxtAlts w14:val=\"{value}\" xmlns:w14=\"{RunTextEffects.Namespace}\" />");
    }

    [Fact]
    public void InvalidShapeAndWrongAttributeNamespacesDoNotBecomeMissingValOn()
    {
        string[] xml =
        [
            "<cntxtAlts />",
            $"<w14:glow xmlns:w14=\"{RunTextEffects.Namespace}\" />",
            $"<w14:cntxtAlts val=\"0\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
            $"<w14:cntxtAlts w:val=\"0\" xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
            $"<w14:cntxtAlts other=\"1\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
            $"<w14:cntxtAlts xmlns:w14=\"{RunTextEffects.Namespace}\"><w14:child /></w14:cntxtAlts>",
            $"<w14:cntxtAlts xmlns:w14=\"{RunTextEffects.Namespace}\">1</w14:cntxtAlts>",
            "<w14:cntxtAlts",
        ];
        foreach (var value in xml)
            AssertConservativeOff(value);
    }

    [Fact]
    public void AbsentModelPayloadDoesNotEnableTheFontDefault()
    {
        foreach (var xml in new string?[] { null, string.Empty, " \r\n" })
        {
            RunContextualAlternatesCodec.Read(xml).Should().BeNull();
            CaltValue(new RunFormatting { TextEffects = new RunTextEffects { ContextualAlternates = xml } }).Should().Be(0);
        }
    }

    [Fact]
    public void DtdEntitiesAndOversizedXmlAreUninterpretableWithoutChangingRawSource()
    {
        // No resolver is allowed. Even an internal entity that would expand to a valid value is
        // rejected; the external URI is inert input to the DTD-prohibited reader, never fetched.
        string[] xml =
        [
            "<!DOCTYPE w14:cntxtAlts [<!ENTITY alt '1'>]>" +
                $"<w14:cntxtAlts w14:val=\"&alt;\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
            "<!DOCTYPE w14:cntxtAlts [<!ENTITY alt SYSTEM 'https://example.invalid/calt-value'>]>" +
                $"<w14:cntxtAlts w14:val=\"&alt;\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
            new string(' ', 16 * 1024) + OnXml,
        ];
        foreach (var value in xml)
            AssertConservativeOff(value);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void RawCascadeInheritsOnOrAppliesDirectOffWithoutReplacingOtherEffects(bool directOff, bool expected)
    {
        var fixture = Cascade(OffXml, OnXml, directOff ? OffXml : null);
        var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        CaltValue(resolved).Should().Be(expected ? 1 : 0);
        resolved.TextEffects!.Glow.Should().Be(GlowXml);
        resolved.TextEffects.ContextualAlternates.Should().Be(directOff ? OffXml : OnXml);
        fixture.Run.Formatting.TextEffects!.ContextualAlternates.Should().Be(directOff ? OffXml : null);
        fixture.Document.Styles["CaltBase"].Run.TextEffects!.ContextualAlternates.Should().Be(OnXml);
        fixture.Document.DefaultRun.TextEffects!.ContextualAlternates.Should().Be(OffXml);
    }

    [Fact]
    public void PresentMissingValOnOverridesInheritedOff()
    {
        var emptyElement = $"<alt:cntxtAlts xmlns:alt=\"{RunTextEffects.Namespace}\" />";
        var fixture = Cascade(OnXml, OffXml, emptyElement);
        var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        CaltValue(resolved).Should().Be(1);
        resolved.TextEffects!.ContextualAlternates.Should().Be(emptyElement);
        fixture.Document.Styles["CaltBase"].Run.TextEffects!.ContextualAlternates.Should().Be(OffXml);
    }

    [Fact]
    public void UninterpretableDirectXmlUsesConservativeFreeWOffAfterTheRawCascade()
    {
        // Raw per-property cascade happens first. Do not silently drop the invalid direct value
        // and retry an inherited layer; this is FreeW fallback behavior, not a Word repair oracle.
        var invalid = $"<w14:cntxtAlts w14:val=\"on\" xmlns:w14=\"{RunTextEffects.Namespace}\" />";
        var fixture = Cascade(OnXml, OnXml, invalid);
        var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        CaltValue(resolved).Should().Be(0);
        resolved.TextEffects!.ContextualAlternates.Should().Be(invalid);
        fixture.Run.Formatting.TextEffects!.ContextualAlternates.Should().Be(invalid);
        fixture.Document.Styles["CaltBase"].Run.TextEffects!.ContextualAlternates.Should().Be(OnXml);
    }

    [Fact]
    public void NonpositionalAlternatesKeepTheFiveArgumentConstructorAndDeconstruct()
    {
        var plan = new RunOptionalFontFeaturePlan(true, false, true, false, false);
        var (kern, standard, contextual, historical, discretionary) = plan;
        (kern, standard, contextual, historical, discretionary).Should().Be((true, false, true, false, false));
        plan.ContextualAlternates.Should().BeFalse();
        var alternate = plan with { ContextualAlternates = true };
        alternate.Features.Should().ContainSingle(feature => feature.Tag == "calt" && feature.Value == 1);
        alternate.ContextualLigatures.Should().BeTrue();
        plan.ContextualAlternates.Should().BeFalse();
    }

    private static int CaltValue(RunFormatting formatting) =>
        RunOptionalFontFeaturePlanner.Build(formatting, 12).Features.Single(feature => feature.Tag == "calt").Value;

    private static void AssertConservativeOff(string xml)
    {
        var effects = new RunTextEffects { ContextualAlternates = xml };
        var formatting = new RunFormatting { TextEffects = effects };
        RunContextualAlternatesCodec.Read(xml).Should().BeNull();
        CaltValue(formatting).Should().Be(0);
        formatting.TextEffects.Should().BeSameAs(effects);
        formatting.TextEffects!.ContextualAlternates.Should().Be(xml);
    }

    private static (TextDocument Document, Paragraph Paragraph, Run Run) Cascade(
        string defaultXml, string styleXml, string? directXml)
    {
        var document = new TextDocument
        {
            DefaultRun = new RunFormatting { TextEffects = new RunTextEffects { ContextualAlternates = defaultXml } },
        };
        document.Styles["CaltBase"] = new DocumentStyle
        {
            Id = "CaltBase", Name = "CaltBase",
            Run = new RunFormatting { TextEffects = new RunTextEffects { ContextualAlternates = styleXml } },
        };
        document.Styles["CaltDerived"] = new DocumentStyle
            { Id = "CaltDerived", Name = "CaltDerived", BasedOnStyleId = "CaltBase" };
        var paragraph = new Paragraph { StyleId = "CaltDerived" };
        var run = new Run("\u0386\u0399", new RunFormatting
        {
            TextEffects = new RunTextEffects { Glow = GlowXml, ContextualAlternates = directXml },
        });
        paragraph.Runs.Add(run);
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        return (document, paragraph, run);
    }
}
