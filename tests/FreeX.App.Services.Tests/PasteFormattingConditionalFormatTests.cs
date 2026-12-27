using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel's Paste Formatting copies a conditional-format rule to the destination as a rule of its
/// own: the source rule keeps its own range.
/// </summary>
public sealed class PasteFormattingConditionalFormatTests
{
    [Fact]
    public void PasteFormattingNextToTheSourceRule_AddsASeparateRule()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 3));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row));
        }
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = GridRange.Parse("B2:B4", sheet.Id), RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan, Value1 = "5", FormatIfTrue = new CellStyle { Bold = true }, Priority = 1
        });
        session.SelectCell(new CellAddress(sheet.Id, 2, 2));
        var clipboard = session.CopySelectedRangeText();
        session.SelectRange(GridRange.Parse("C2:C4", sheet.Id));

        session.PasteSpecialClipboardAtActiveCell(clipboard, PasteCellsMode.Formats, new PasteSpecialOptions())
            .Success.Should().BeTrue();

        sheet.ConditionalFormats.Select(rule => string.Join(",", rule.AllRanges.Select(r => r.ToString())))
            .Should().BeEquivalentTo(["B2:B4", "C2:C4"]);
    }
}
