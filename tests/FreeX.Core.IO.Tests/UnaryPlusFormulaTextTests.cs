using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel keeps a unary + in the formula text (it shows =+A1 and =SUM(N(+A1:A3)) as typed), and
/// the + changes the result: N(+A1:A3) takes the three values one by one. FreeX dropped it when a
/// formula was rewritten, so inserting a row turned =SUM(N(+A1:A3)) into =SUM(N(A2:A4)), which is
/// the first value only.
/// </summary>
public sealed class UnaryPlusFormulaTextTests
{
    [Theory]
    [InlineData("+A1", "+A2")]
    [InlineData("SUM(N(+A1:A3))", "SUM(N(+A2:A4))")]
    [InlineData("-+A1", "-+A2")]
    [InlineData("+(A1+A2)", "+(A2+A3)")]
    [InlineData("ISREF(+A1)", "ISREF(+A2)")]
    public void InsertingARow_KeepsThePlus(string formula, string shifted)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromFormula(formula));

        new InsertRowsCommand(sheet.Id, 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sheet.GetCell(new CellAddress(sheet.Id, 2, 3))!.FormulaText.Should().Be(shifted);
    }

    [Theory]
    [InlineData(".xlsx")]
    [InlineData(".xlsb")]
    [InlineData(".xls")]
    public void ASavedFile_KeepsThePlus(string extension)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new NumberValue(row * 10)));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromFormula("SUM(N(+A1:A3))"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), Cell.FromFormula("+A1"));

        var reloaded = RoundTrip(workbook, extension).Sheets[0];

        reloaded.GetCell(new CellAddress(reloaded.Id, 1, 3))!.FormulaText.Should().Be("SUM(N(+A1:A3))");
        reloaded.GetCell(new CellAddress(reloaded.Id, 2, 3))!.FormulaText.Should().Be("+A1");
    }

    private static Workbook RoundTrip(Workbook workbook, string extension)
    {
        using var stream = new MemoryStream();
        switch (extension)
        {
            case ".xlsb": new XlsbFileAdapter().Save(workbook, stream); break;
            case ".xls": new LegacyXlsFileAdapter().Save(workbook, stream); break;
            default: new XlsxFileAdapter().Save(workbook, stream); break;
        }
        var bytes = new MemoryStream(stream.ToArray());
        return extension switch
        {
            ".xlsb" => new XlsbFileAdapter().Load(bytes),
            ".xls" => new LegacyXlsFileAdapter().Load(bytes),
            _ => new XlsxFileAdapter().Load(bytes),
        };
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
