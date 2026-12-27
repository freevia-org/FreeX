using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// The Data Validation dialog saves an empty error title and message when those boxes are left
/// blank. Excel treats them as unset; FreeX used to show a blank, untitled alert.
/// </summary>
public sealed class DataValidationBlankAlertTextTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void BlankErrorTitleAndMessage_UseExcelsDefaults(string? title, string? message)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var cell = new CellAddress(sheet.Id, 3, 2);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(cell, cell), Type = DvType.WholeNumber,
            Operator = DvOperator.Between, Formula1 = "1", Formula2 = "100",
            AlertStyle = DvAlertStyle.Stop, ShowErrorMessage = true,
            ErrorTitle = title, ErrorMessage = message,
        });
        session.SelectCell(cell);

        var result = session.CommitCellText("500", useR1C1ReferenceStyle: false);

        result.Success.Should().BeFalse();
        result.Failure!.Kind.Should().Be(WorkbookCellEditFailureKind.DataValidationBlocked);
        result.Failure.Title.Should().Be("FreeX");
        result.ErrorMessage.Should().Be("This value doesn't match the data validation restrictions defined for this cell.");
    }

    [Fact]
    public void CustomErrorTitleAndMessage_AreKept()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var cell = new CellAddress(sheet.Id, 3, 2);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(cell, cell), Type = DvType.WholeNumber,
            Operator = DvOperator.Between, Formula1 = "1", Formula2 = "100",
            AlertStyle = DvAlertStyle.Stop, ShowErrorMessage = true,
            ErrorTitle = "Qty", ErrorMessage = "1 to 100 only",
        });
        session.SelectCell(cell);

        var result = session.CommitCellText("500", useR1C1ReferenceStyle: false);

        result.Failure!.Title.Should().Be("Qty");
        result.ErrorMessage.Should().Be("1 to 100 only");
    }
}
