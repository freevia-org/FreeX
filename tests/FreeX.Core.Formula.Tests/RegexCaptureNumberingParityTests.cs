using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class RegexCaptureNumberingParityTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Regex");

    // PCRE2 numbers named and unnamed groups together in opening-parenthesis order.
    [Theory]
    [InlineData("(?<letters>[a-z]+)([0-9]+)")]
    [InlineData("(?P<letters>[a-z]+)([0-9]+)")]
    public void Extract_CapturesMixedGroupsInPatternOrder(string pattern)
    {
        var result = Assert.IsType<RangeValue>(_evaluator.Evaluate(
            $"=REGEXEXTRACT(\"ab12\",\"{pattern}\",2)", _sheet));

        Assert.Equal(1, result.RowCount);
        Assert.Equal(2, result.ColCount);
        Assert.Equal(new TextValue("ab"), result.At(1, 1));
        Assert.Equal(new TextValue("12"), result.At(1, 2));
    }

    [Theory]
    [InlineData("(?<letters>[a-z]+)([0-9]+)")]
    [InlineData("(?P<letters>[a-z]+)([0-9]+)")]
    public void Replace_NumericReferencesUsePatternOrder(string pattern)
    {
        Assert.Equal(new TextValue("ab:12"), _evaluator.Evaluate(
            $"=REGEXREPLACE(\"ab12\",\"{pattern}\",\"$1:$2\")", _sheet));
    }

    [Fact]
    public void Replace_NamedAndNumberedReferencesShareTheSameCapture()
    {
        Assert.Equal(new TextValue("12:ab:ab"), _evaluator.Evaluate(
            "=REGEXREPLACE(\"ab12\",\"(?P<letters>[a-z]+)([0-9]+)\",\"$2:$1:$letters\")", _sheet));
    }

    [Fact]
    public void Extract_UserGroupNamesDoNotCollideWithGeneratedNames()
    {
        var result = Assert.IsType<RangeValue>(_evaluator.Evaluate(
            "=REGEXEXTRACT(\"ab12\",\"(?<freexPcreCapture1>[a-z]+)([0-9]+)\",2)", _sheet));

        Assert.Equal(2, result.ColCount);
        Assert.Equal(new TextValue("ab"), result.At(1, 1));
        Assert.Equal(new TextValue("12"), result.At(1, 2));
    }

    [Fact]
    public void Replace_GeneratedNamesAreNotVisibleToTheReplacement()
    {
        Assert.Equal(new TextValue("ab:12:"), _evaluator.Evaluate(
            "=REGEXREPLACE(\"ab12\",\"(?<letters>[a-z]+)([0-9]+)\",\"$1:$2:$freexPcreCapture1\")", _sheet));
    }

    [Fact]
    public void Extract_ExplicitCaptureOptionDoesNotCreateAnUnnamedGroup()
    {
        var result = Assert.IsType<RangeValue>(_evaluator.Evaluate(
            "=REGEXEXTRACT(\"ab12\",\"(?n)([a-z]+)(?<digits>[0-9]+)\",2)", _sheet));

        Assert.Equal(1, result.ColCount);
        Assert.Equal(new TextValue("12"), result.At(1, 1));
    }

    [Fact]
    public void Extract_LookbehindAndScopedCaptureOptionsPreserveGroupOrder()
    {
        var result = Assert.IsType<RangeValue>(_evaluator.Evaluate(
            "=REGEXEXTRACT(\"xab12\",\"(?<=x)(?<letters>[a-z]+)(?n:([0-9])(?<last>[0-9]))\",2)", _sheet));

        Assert.Equal(2, result.ColCount);
        Assert.Equal(new TextValue("ab"), result.At(1, 1));
        Assert.Equal(new TextValue("2"), result.At(1, 2));
    }

    [Fact]
    public void Extract_NestedGroupsIgnoreNoncapturingEscapesAndCharacterClasses()
    {
        var result = Assert.IsType<RangeValue>(_evaluator.Evaluate(
            "=REGEXEXTRACT(\"((AB-12\",\"\\([()]*?(?<outer>([A-Z]+))(?:-)([0-9]+)\",2)", _sheet));

        Assert.Equal(1, result.RowCount);
        Assert.Equal(3, result.ColCount);
        Assert.Equal(new TextValue("AB"), result.At(1, 1));
        Assert.Equal(new TextValue("AB"), result.At(1, 2));
        Assert.Equal(new TextValue("12"), result.At(1, 3));
    }

    [Fact]
    public void Extract_NumericPatternBackreferenceUsesPatternOrder()
    {
        Assert.Equal(new TextValue("ab12ab"), _evaluator.Evaluate(
            "=REGEXEXTRACT(\"ab12ab\",\"(?<letters>[a-z]+)([0-9]+)\\1\")", _sheet));
    }
}
