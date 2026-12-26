namespace FreeW.Core.Model.Tests;

public sealed class CitationFieldEditingTests
{
    [Fact]
    public void VolumeSwitch_ReadsAttachedAndSeparateValues_AndEditsOnlySelectedSource()
    {
        var field = new ComplexField(@" CITATION Smith \v3 \m Jones \v ""IV"" \p 12 ");
        CitationFieldEditing.TryRead(field, out var options).Should().BeTrue();
        options[0].Volume.Should().Be("3");
        options[1].Volume.Should().Be("IV");
        var changed = options[0] with { Volume = "2" };
        CitationFieldEditing.TryUpdate(field, 0, changed, out var updated).Should().BeTrue();
        CitationFieldEditing.TryRead(updated, out var reread).Should().BeTrue();
        reread[0].Should().Be(changed);
        reread[1].Should().Be(options[1]);
    }

    [Fact]
    public void Update_PreservesOtherSourcesAndGlobalSwitches()
    {
        var field = new ComplexField(@" CITATION \l 1033 Smith \p 12 \m Jones \f ""see "" \* MERGEFORMAT ");
        CitationFieldEditing.TryRead(field, out var options).Should().BeTrue();
        options.Should().HaveCount(2);
        var changed = options[1] with { Pages = "20-22", Prefix = "see \"also\" ", SuppressYear = true };
        CitationFieldEditing.TryUpdate(field, 1, changed, out var updated).Should().BeTrue();
        CitationFieldEditing.TryRead(updated, out var reread).Should().BeTrue();
        reread[0].Should().Be(options[0]);
        reread[1].Should().Be(changed);
        updated.Instruction.Should().Contain(@"\l 1033").And.Contain(@"\* MERGEFORMAT");
    }

    [Theory]
    [InlineData(@" CITATION Smith \z unknown ")]
    [InlineData(@" CITATION Smith \p ")]
    [InlineData(@" REF Smith ")]
    public void Read_RejectsUnsupportedInstructionsWithoutRewriting(string instruction)
    {
        CitationFieldEditing.TryRead(new ComplexField(instruction), out _).Should().BeFalse();
    }

    [Fact]
    public void Update_RejectsChangingSourceIdentityAndLockedFields()
    {
        var field = new ComplexField(@" CITATION Smith ");
        CitationFieldEditing.TryUpdate(field, 0, new CitationFieldOptions("Other"), out _).Should().BeFalse();
        CitationFieldEditing.TryRead(field.WithLock(true), out _).Should().BeFalse();
    }
}
