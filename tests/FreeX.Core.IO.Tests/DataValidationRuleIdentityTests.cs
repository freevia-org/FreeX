using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class DataValidationRuleIdentityTests
{
    [Theory]
    [InlineData("allowBlank")]
    [InlineData("dropdown")]
    [InlineData("alertStyle")]
    [InlineData("inputMessage")]
    [InlineData("errorMessage")]
    public void SameFormulaAndRange_DifferentBehaviorIsNotADuplicate(string setting)
    {
        var original = new DataValidation { Type = DvType.List, Formula1 = "Yes,No" };
        var other = original.Clone();
        XlsxDataValidationClosedXmlMapper.HasSameRuleContent(original, other).Should().BeTrue();

        switch (setting)
        {
            case "allowBlank": other.AllowBlank = false; break;
            case "dropdown": other.ShowDropdown = false; break;
            case "alertStyle": other.AlertStyle = DvAlertStyle.Warning; break;
            case "inputMessage": other.ShowInputMessage = false; break;
            case "errorMessage": other.ShowErrorMessage = false; break;
        }

        XlsxDataValidationClosedXmlMapper.HasSameRuleContent(original, other).Should().BeFalse();
        XlsxDataValidationClosedXmlMapper.HasSameRuleContent(other, original).Should().BeFalse();
    }
}
