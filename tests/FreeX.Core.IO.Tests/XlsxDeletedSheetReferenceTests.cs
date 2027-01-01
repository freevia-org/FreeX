using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A reference into a deleted sheet shows as #REF!A1 in Excel, but an .xlsx file stores it as a bare
/// #REF!: Excel refuses to open a workbook whose cell formula or defined name holds #REF!A1. Checked
/// in Excel 365 by deleting a sheet and saving as .xlsx, and by opening files with each form.
/// </summary>
public sealed class XlsxDeletedSheetReferenceTests
{
    [Theory]
    [InlineData("#REF!A1+1", "#REF!+1")]
    [InlineData("SUM(#REF!$A$1:$A$3)", "SUM(#REF!)")]
    [InlineData("#REF!$A$1+SUM(#REF!$B:$B)", "#REF!+SUM(#REF!)")]
    [InlineData("SUM(#ref!1:3)", "SUM(#ref!)")]
    [InlineData("Sheet1!#REF!+1", "Sheet1!#REF!+1")]
    [InlineData("\"#REF!A1\"&'x #REF!A1'!B2", "\"#REF!A1\"&'x #REF!A1'!B2")]
    [InlineData("#REF!A1B", "#REF!A1B")]
    public void StoredFormula_DropsTheDeletedSheetsCellPart(string formula, string stored) =>
        XlsxFutureFunctionPrefixer.AddPrefixes(formula).Should().Be(stored);

    [Fact]
    public void SheetDeletedInFreeX_SavesFormulasAndNamesExcelOpens()
    {
        var workbook = new Workbook("T");
        var gone = workbook.AddSheet("Gone");
        var kept = workbook.AddSheet("Kept");
        gone.SetCell(new CellAddress(gone.Id, 1, 1), Cell.FromValue(new NumberValue(5)));
        kept.SetCell(new CellAddress(kept.Id, 1, 1), Cell.FromFormula("'Gone'!A1+1"));
        kept.SetCell(new CellAddress(kept.Id, 2, 1), Cell.FromFormula("SUM('Gone'!$A$1:$A$3)"));
        workbook.NamedFormulas["NmA"] = "'Gone'!$A$1+1";
        new RemoveSheetCommand(gone.Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var (sheetXml, workbookXml) = SavedXml(workbook);

        sheetXml.Should().Contain("<x:f>#REF!+1</x:f>").And.Contain("<x:f>SUM(#REF!)</x:f>").And.NotContain("#REF!A").And.NotContain("#REF!$");
        workbookXml.Should().NotContain("#REF!$").And.NotContain("#REF!A");
    }

    [Fact]
    public void NameIntoADeletedSheet_AsAnXlsFileGivesIt_IsStoredAsABareRef()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Keep");
        workbook.NamedFormulas["Loc"] = "#REF!$A$1:$A$3";
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromFormula("SUM(Loc)"));

        var (_, workbookXml) = SavedXml(workbook);

        workbookXml.Should().Contain(">#REF!</x:definedName>").And.NotContain("#REF!$");
    }

    private static (string Sheet, string Workbook) SavedXml(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read);
        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }
        return (Read("xl/worksheets/sheet1.xml"), Read("xl/workbook.xml"));
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
