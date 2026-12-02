using System.Xml.Linq;

namespace FreeW.Core.Model.Tests;

public sealed class RunContextualAlternatesAuthoringTests
{
    private static readonly XNamespace W14 = RunTextEffects.Namespace;

    [Theory]
    [InlineData(true, "1")]
    [InlineData(false, "0")]
    public void Write_UsesCanonicalExplicitNamespacedBoolean(bool enabled, string value)
    {
        var xml = RunContextualAlternatesCodec.Write(enabled);
        var element = XElement.Parse(xml);

        element.Name.Should().Be(W14 + "cntxtAlts");
        element.GetPrefixOfNamespace(W14).Should().Be("w14");
        element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).Should()
            .ContainSingle(attribute => attribute.Name == W14 + "val" && attribute.Value == value);
        element.Attribute("val").Should().BeNull("an unqualified val would not express the w14 Boolean");
        element.Nodes().Should().BeEmpty();
        RunContextualAlternatesCodec.Read(xml).Should().Be(enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithContextualAlternates_OnAbsentEffectsCreatesAnExplicitValue(bool enabled)
    {
        RunTextEffects? source = null;

        var edited = source.WithContextualAlternates(enabled);

        edited.IsEmpty.Should().BeFalse();
        edited.GetContextualAlternates().Should().Be(enabled);
        edited.ContextualAlternates.Should().Be(RunContextualAlternatesCodec.Write(enabled));
        (edited with { ContextualAlternates = null }).IsEmpty.Should().BeTrue();
        source.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplicitEdit_ReplacesOnlyTheSelectedRawSlot(bool enabled)
    {
        var source = RawEffects(" <opaque:cntxtAlts xmlns:opaque='urn:source' strange='keep-until-edited' />\r\n");
        var originalRaw = source.ContextualAlternates;

        var edited = source.WithContextualAlternates(enabled);

        edited.Should().NotBeSameAs(source);
        edited.GetContextualAlternates().Should().Be(enabled);
        AssertOtherRawSlotsUnchanged(source, edited);
        source.ContextualAlternates.Should().Be(originalRaw);
    }

    [Fact]
    public void ExplicitFalse_OverridesInheritedTrueThroughTheEffectsCascade()
    {
        var inherited = new RunTextEffects { Glow = "inherited opaque glow" }.WithContextualAlternates(true);
        var direct = ((RunTextEffects?)null).WithContextualAlternates(false);

        // DocumentRunFormattingResolver delegates slot inheritance to this existing model function.
        var effective = RunTextEffects.Merge(direct, inherited);

        direct.ContextualAlternates.Should().NotBeNull();
        effective.GetContextualAlternates().Should().BeFalse();
        effective!.ContextualAlternates.Should().Be(direct.ContextualAlternates);
        effective.Glow.Should().Be(inherited.Glow);
        inherited.GetContextualAlternates().Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OmittedSlot_RemainsInheritedWithoutAnEdit(bool inheritedValue)
    {
        var inherited = ((RunTextEffects?)null).WithContextualAlternates(inheritedValue);
        var otherDirectEffects = new RunTextEffects { Shadow = "direct opaque shadow" };

        RunTextEffects.Merge(null, inherited).GetContextualAlternates().Should().Be(inheritedValue);
        var effective = RunTextEffects.Merge(otherDirectEffects, inherited);
        effective.GetContextualAlternates().Should().Be(inheritedValue);
        effective!.Shadow.Should().Be(otherDirectEffects.Shadow);
        otherDirectEffects.ContextualAlternates.Should().BeNull();
        otherDirectEffects.GetContextualAlternates().Should().BeNull();
        ((RunTextEffects?)null).GetContextualAlternates().Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedRunEdits_KeepEachRunsRawEffectsAndLigatureFormatting(bool enabled)
    {
        RunTextEffects?[] effects =
        [
            null,
            new() { Shadow = "single opaque shadow" },
            RawEffects($"<alt:cntxtAlts xmlns:alt='{RunTextEffects.Namespace}' />"),
            RawEffects($"<alt:cntxtAlts xmlns:alt='{RunTextEffects.Namespace}' alt:val='false' />"),
        ];
        var runs = Enum.GetValues<LigatureMode>().Select((mode, index) => new Run($"run {index}",
            new RunFormatting { Ligatures = mode, TextEffects = effects[index % effects.Length], Bold = index % 2 == 0 }))
            .ToArray();
        var originalFormatting = runs.Select(run => run.Formatting).ToArray();
        var originalText = runs.Select(run => run.Text).ToArray();

        foreach (var run in runs)
            run.Formatting = run.Formatting with { TextEffects = run.Formatting.TextEffects.WithContextualAlternates(enabled) };

        for (var index = 0; index < runs.Length; index++)
        {
            var before = originalFormatting[index];
            var after = runs[index].Formatting;
            after.TextEffects.GetContextualAlternates().Should().Be(enabled);
            AssertOtherRawSlotsUnchanged(before.TextEffects, after.TextEffects!);
            after.Ligatures.Should().Be(before.Ligatures, "calt editing must not author contextual ligatures");
            (after with { TextEffects = before.TextEffects }).Should().Be(before);
            runs[index].Text.Should().Be(originalText[index]);
        }
    }

    [Fact]
    public void Getter_DoesNotCanonicalizeOrRepairStoredRawData()
    {
        (string? Raw, bool? Expected)[] inputs =
        [
            (null, null),
            ($" \r\n<other:cntxtAlts xmlns:other='{RunTextEffects.Namespace}' /> ", true),
            ($"<other:cntxtAlts xmlns:other='{RunTextEffects.Namespace}' other:val='false' />", false),
            ("<!DOCTYPE x [<!ENTITY flag '1'>]><x>&flag;</x>", null),
            ("malformed raw source", null),
        ];

        foreach (var (raw, expected) in inputs)
        {
            var source = RawEffects(raw);
            source.GetContextualAlternates().Should().Be(expected);
            source.ContextualAlternates.Should().Be(raw);
            source.WithGlow(null)!.ContextualAlternates.Should().Be(raw,
                "an unrelated effect edit must leave this slot untouched");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearVisualEffects_RetainsTheAuthoredTypographyValue(bool enabled)
    {
        var edited = RawEffects(null).WithContextualAlternates(enabled);

        var cleared = edited.ClearVisualEffects();

        cleared.Should().Be(new RunTextEffects { ContextualAlternates = edited.ContextualAlternates });
        cleared.GetContextualAlternates().Should().Be(enabled);
        cleared.HasVisualEffects().Should().BeFalse();
        edited.HasVisualEffects().Should().BeTrue();
    }

    private static void AssertOtherRawSlotsUnchanged(RunTextEffects? source, RunTextEffects edited) =>
        (edited with { ContextualAlternates = source?.ContextualAlternates }).Should().Be(source ?? new RunTextEffects());

    private static RunTextEffects RawEffects(string? contextualAlternates) => new()
    {
        Glow = " \r\n<legacy:glow xmlns:legacy='urn:raw' radius='17' />\t",
        Shadow = "<uninterpreted shadow='source' />",
        Reflection = "not XML: reflection",
        Outline = "<outline><unknown /></outline>",
        Fill = "<fill xml:space='preserve'>  unchanged  </fill>",
        Scene3D = "<!-- raw camera -->\r\n<camera />",
        Props3D = "<p:props3d xmlns:p='urn:source' p:material='m' />",
        ContextualAlternates = contextualAlternates,
    };
}
