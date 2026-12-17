using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Model.Tests;

public sealed class ValidationQuotedEqualsListTests
{
    [Fact]
    public void QuotedInlineListStartingWithEquals_RemainsLiteral()
    {
        var workbook = new Workbook("Validation");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(address, address),
            Type = DvType.List,
            Formula1 = "\"=Ready,Done\""
        };

        DataValidationService.GetListItems(rule, sheet, workbook)
            .Should().Equal("=Ready", "Done");
        DataValidationService.Validate(rule, new TextValue("Done"), sheet, address, workbook)
            .Should().BeNull();
    }

    [Fact]
    public void QuotedInlineListStartingWithEquals_PreservesEscapedQuotes()
    {
        var workbook = new Workbook("Validation");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(address, address),
            Type = DvType.List,
            Formula1 = "\"=A\"\"B,Done\""
        };

        DataValidationService.GetListItems(rule, sheet, workbook)
            .Should().Equal("=A\"B", "Done");
    }
}
