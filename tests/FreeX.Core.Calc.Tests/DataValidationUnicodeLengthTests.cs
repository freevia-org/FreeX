using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class DataValidationUnicodeLengthTests
{
    [Theory]
    [InlineData("😀", 1)]
    [InlineData("😀😀", 2)]
    [InlineData("a😀", 2)]
    [InlineData("👩‍💻", 3)]
    [InlineData("❤️", 2)]
    [InlineData("e\u0301", 2)]
    [InlineData("𐐀x", 2)]
    public void TextLength_CountsSurrogatePairsAsOneCharacter(string text, int length)
    {
        var rule = new DataValidation
        {
            Type = DvType.TextLength,
            Operator = DvOperator.Equal,
            Formula1 = length.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };

        DataValidationService.Validate(rule, new TextValue(text)).Should().BeNull();
        rule.Formula1 = (length + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        DataValidationService.Validate(rule, new TextValue(text)).Should().NotBeNull();
    }
}
