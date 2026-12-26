using System.Globalization;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class WildcardCultureCacheTests
{
    [Theory]
    [InlineData("en-US", "tr-TR", "i_culturecacheA")]
    [InlineData("tr-TR", "en-US", "i_culturecacheB")]
    public void SearchUsesTheCurrentCultureAfterThePatternWasCached(
        string firstCulture, string secondCulture, string pattern)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var evaluator = new FormulaEvaluator();
        var sheet = new Sheet(SheetId.New(), "S");
        var formula = $"=SEARCH(\"{pattern}\",\"{pattern.ToUpperInvariant()}\")";
        try
        {
            foreach (var culture in new[] { firstCulture, secondCulture, firstCulture })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var result = evaluator.Evaluate(formula, sheet);
                if (culture == "en-US")
                    result.Should().Be(new NumberValue(1));
                else
                    result.Should().Be(ErrorValue.Value);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
