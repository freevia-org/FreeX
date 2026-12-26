using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class AdvancedFilterStaticExtractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopyToLocation_ExtractsFormulaResultsAsValuesAndPreservesFormattingAndUndo(bool anotherSheet)
    {
        var (workbook, source, context) = TestWorkbookFixture.CreateContext("Source");
        var destination = anotherSheet ? workbook.AddSheet("Results") : source;
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
        static void Set(Sheet sheet, uint row, uint col, string text) =>
            sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(text));

        Set(source, 1, 1, "Name");
        Set(source, 1, 2, "Total");
        Set(source, 2, 1, "Alpha");
        source.SetCell(new CellAddress(source.Id, 2, 2), new Cell
        {
            FormulaText = "1+2", Value = new NumberValue(3), StyleId = style
        });
        Set(source, 1, 5, "Name");
        Set(source, 2, 5, "Alpha");
        destination.SetCell(new CellAddress(destination.Id, 2, 9), new Cell
        {
            FormulaText = "4+4", Value = new NumberValue(8)
        });
        var list = new GridRange(new CellAddress(source.Id, 1, 1), new CellAddress(source.Id, 2, 2));
        var criteria = new GridRange(new CellAddress(source.Id, 1, 5), new CellAddress(source.Id, 2, 5));
        var command = new AdvancedFilterCommand(list, criteria, new CellAddress(destination.Id, 1, 8), false);

        Assert.True(command.Apply(context).Success);
        var extracted = destination.GetCell(2, 9)!;
        Assert.Null(extracted.FormulaText);
        Assert.Equal(new NumberValue(3), extracted.Value);
        Assert.Equal(style, extracted.StyleId);
        Assert.Equal("1+2", source.GetCell(2, 2)!.FormulaText);
        command.Revert(context);
        Assert.Equal("4+4", destination.GetCell(2, 9)!.FormulaText);
        Assert.Equal(new NumberValue(8), destination.GetValue(2, 9));
    }
}
