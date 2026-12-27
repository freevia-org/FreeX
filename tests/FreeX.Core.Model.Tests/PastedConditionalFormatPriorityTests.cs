using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Excel gives a pasted conditional-format rule the top priority: copying B2:B4 (with a rule) to F2
/// saves the pasted copy with priority 1 and moves the original to priority 2.
/// </summary>
public sealed class PastedConditionalFormatPriorityTests
{
    [Fact]
    public void PastedRule_TakesTopPriority_AndUndoRestoresTheOriginalOrder()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var source = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 4, 2));
        var original = new ConditionalFormat
        {
            AppliesTo = source,
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "5",
            Priority = 1,
        };
        sheet.ConditionalFormats.Add(original);
        var context = new TestCommandContext(workbook);
        var command = new PasteConditionalFormatsCommand(sheet.Id, source, new CellAddress(sheet.Id, 2, 6), transpose: false);

        command.Apply(context).Success.Should().BeTrue();

        var pasted = sheet.ConditionalFormats.Single(rule => !ReferenceEquals(rule, original));
        pasted.AppliesTo.Should().Be(new GridRange(new CellAddress(sheet.Id, 2, 6), new CellAddress(sheet.Id, 4, 6)));
        pasted.Priority.Should().Be(1);
        original.Priority.Should().Be(2);

        command.Revert(context);

        sheet.ConditionalFormats.Should().ContainSingle().Which.Should().BeSameAs(original);
        original.Priority.Should().Be(1);
    }
}
