using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Two rules with the same definition on different ranges are two rules in Excel (one
/// conditionalFormatting element each); saving must not fold them into one rule over both ranges.
/// </summary>
public sealed class ConditionalFormatSeparateRulesSaveTests
{
    [Fact]
    public void IdenticalRulesOnDifferentRanges_StaySeparateRules()
    {
        var workbook = new Workbook("cf");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 3));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row));
        }
        foreach (var (range, priority) in new[] { ("B2:B4", 2), ("C2:C4", 1) })
        {
            sheet.ConditionalFormats.Add(new ConditionalFormat
            {
                AppliesTo = GridRange.Parse(range, sheet.Id), RuleType = CfRuleType.CellValue,
                Operator = CfOperator.GreaterThan, Value1 = "5",
                FormatIfTrue = new CellStyle { Bold = true }, Priority = priority
            });
        }

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single();

        reopened.ConditionalFormats.Select(rule => string.Join(" ", rule.AllRanges.Select(r => r.ToString())))
            .Should().BeEquivalentTo(["B2:B4", "C2:C4"]);
    }
}
