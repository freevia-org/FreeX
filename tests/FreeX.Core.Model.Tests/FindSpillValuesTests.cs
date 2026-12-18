using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class FindSpillValuesTests
{
    [Fact]
    public void ValuesSearchIncludesFormattedSpillMembersAndSkipsHiddenRows()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 2, 1);
        sheet.SetFormula(anchor, "SEQUENCE(3)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,]
        {
            { new NumberValue(1) }, { new NumberValue(0.75) }, { new NumberValue(0.75) }
        }));
        sheet.SetStyleOnly(2, 1, workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" }));
        sheet.SetStyleOnly(3, 1, workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" }));
        sheet.HiddenRows.Add(3);

        var options = new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Values);
        FindReplaceService.Find(workbook, "75%", options)
            .Should().ContainSingle().Which.Address.Should().Be(member);
        FindReplaceService.Find(workbook, "SEQUENCE", options with { LookIn = FindLookIn.Formulas })
            .Should().ContainSingle().Which.Address.Should().Be(anchor);
        FindReplaceService.Find(workbook, "75%", options with { LookIn = FindLookIn.Formulas })
            .Should().BeEmpty();
        FindReplaceService.Find(workbook, "", options with { RequiredFormat = new StyleDiff(NumberFormat: "0%") })
            .Should().ContainSingle().Which.Address.Should().Be(member);
    }
}
