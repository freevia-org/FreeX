using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// A List validation whose source is a range ("=$A$2:$A$13") keeps its leading '=' when a row or
/// column edit shifts the range, so it stays a range source instead of becoming one literal item.
/// </summary>
public sealed class ListValidationSourceShiftTests
{
    [Theory]
    [InlineData("insert-rows", "=$A$2:$A$14")]
    [InlineData("delete-rows", "=$A$2:$A$12")]
    [InlineData("insert-cols", "=$B$2:$B$13")]
    public void RangeListSource_KeepsItsLeadingEquals(string edit, string expected)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        var validation = new DataValidation
        {
            AppliesTo = new GridRange(new CellAddress(sheet.Id, 2, 8), new CellAddress(sheet.Id, 2, 8)),
            Type = DvType.List,
            Formula1 = "=$A$2:$A$13",
        };
        sheet.DataValidations.Add(validation);

        IWorkbookCommand command = edit switch
        {
            "insert-rows" => new InsertRowsCommand(sheet.Id, beforeRow: 5, count: 1),
            "delete-rows" => new DeleteRowsCommand(sheet.Id, 5, 1),
            _ => new InsertColumnsCommand(sheet.Id, 1, 1),
        };
        var ctx = new TestCommandContext(workbook);
        command.Apply(ctx).Success.Should().BeTrue();

        sheet.DataValidations.Single().Formula1.Should().Be(expected);
        command.Revert(ctx);
        sheet.DataValidations.Single().Formula1.Should().Be("=$A$2:$A$13");
    }
}
