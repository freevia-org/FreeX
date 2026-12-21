namespace FreeW.Core.Model.Tests;

public sealed class CitationFieldEditingTests
{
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
