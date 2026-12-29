using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class CustomFilterTrailingTildeTests
{
    [Theory]
    [InlineData("contains", "*a~~*")]
    [InlineData("notContains", "*a~~*")]
    [InlineData("begins", "a~~*")]
    public void TrailingTilde_PreservesLiveMatchesAfterFilterIsReconstructed(string kind, string expectedPattern)
    {
        var workbook = new Workbook("Filter");
        var sheet = workbook.AddSheet("Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        IFilterCriterion criterion = kind switch
        {
            "contains" => new TextContainsFilterCriterion("a~"),
            "notContains" => new TextDoesNotContainFilterCriterion("a~"),
            _ => new TextBeginsWithFilterCriterion("a~")
        };

        new FilterConditionCommand(sheet.Id, range, 0, criterion)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        var filters = sheet.AutoFilter.FilterColumns.Single().CustomFilters;
        filters.Single().Value.Should().Be(expectedPattern);
        var restored = CustomFilterModelReconstructor.Reconstruct(filters, useAnd: false)!;
        foreach (var text in new[] { "a~", "a~suffix", "prefixa~suffix", "a*", "a~*", "other" })
        {
            var value = new TextValue(text);
            restored.Matches(value).Should().Be(criterion.Matches(value), text);
        }
    }
}
