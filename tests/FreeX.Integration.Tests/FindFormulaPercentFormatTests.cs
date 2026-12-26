using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Integration.Tests;

public class FindFormulaPercentFormatTests
{
    // Measured with Excel Range.Find (xlFormulas, xlWhole). Literal percent signs
    // and sections with multiple operative percent signs use the stored number.
    [Theory]
    [InlineData(@"0\%")]
    [InlineData("0\"%\"")]
    [InlineData("0_%")]
    [InlineData("0*%")]
    [InlineData("0%%")]
    [InlineData("0%0%")]
    [InlineData("0%%;0%%;0")]
    public void LiteralOrRepeatedPercent_SearchesStoredNumber(string format)
    {
        var (workbook, address, _) = CreateNumber(format);
        var options = new FindOptions(LookIn: FindLookIn.Formulas);

        FindReplaceService.Find(workbook, "0.5", options, matchEntireCell: true)
            .Should().ContainSingle().Which.Address.Should().Be(address);
        FindReplaceService.Find(workbook, "50%", options, matchEntireCell: true).Should().BeEmpty();
    }

    [Theory]
    [InlineData("0%")]
    [InlineData("0.00%")]
    [InlineData(@"0%\%")]
    [InlineData("0%\"%\"")]
    [InlineData("0%_%")]
    [InlineData("0%%;0%;0")]
    [InlineData("0;0%;0")]
    public void SingleOperativePercent_SearchesPercentageEntry(string format)
    {
        var (workbook, address, _) = CreateNumber(format);
        var options = new FindOptions(LookIn: FindLookIn.Formulas);

        FindReplaceService.Find(workbook, "50%", options, matchEntireCell: true)
            .Should().ContainSingle().Which.Address.Should().Be(address);
        FindReplaceService.Find(workbook, "0.5", options, matchEntireCell: true).Should().BeEmpty();
    }

    [Fact]
    public void Replace_FormulasMode_WithEscapedPercent_UsesTheStoredNumber()
    {
        var (workbook, address, bus) = CreateNumber(@"0\%");
        FindReplaceService.ReplaceAll(workbook, bus, "0.5", "0.75",
            new FindOptions(LookIn: FindLookIn.Formulas), matchEntireCell: true).Should().Be(1);
        workbook.Sheets.Single().GetCell(address)!.Value.Should().Be(new NumberValue(0.75));
    }

    private static (Workbook Workbook, CellAddress Address, ICommandBus Bus) CreateNumber(string format)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new Cell
        {
            Value = new NumberValue(0.5),
            StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = format })
        });
        return (workbook, address, new CommandBus(_ => new TestCommandContext(workbook)));
    }
}
