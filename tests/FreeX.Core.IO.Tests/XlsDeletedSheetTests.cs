using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Deleting a sheet of an .xls file, as Excel does it: the names local to the sheet (its filter
/// range, print area, and the user's names of that sheet) go with it, and its conditional formats,
/// charts and pictures go with it without a warning that changes were not saved.
/// </summary>
public sealed class XlsDeletedSheetTests
{
    [Fact]
    public void DeletedSheet_TakesItsLocalNamesWithIt()
    {
        var workbook = Load(ThreeSheetFile());
        new RemoveSheetCommand(workbook.Sheets[1].Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var saved = Save(workbook, out _);

        // A name with names after it keeps its place as a hidden name (see the test below).
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        Enumerable.Range(0, hssf.NumberOfNames).Where(index => !hssf.Workbook.GetNameRecord(index).IsHiddenName)
            .Select(index => hssf.GetNameAt(index))
            .Select(name => $"{name.SheetIndex}:{name.NameName}={name.RefersToFormula}")
            .Should().BeEquivalentTo(
                "0:Local='S1'!$A$1",
                "1:Local='S3'!$A$1",
                "0:Print_Area='S1'!$A$1:$A$6",
                "1:Print_Area='S3'!$A$1:$A$6");
    }

    [Fact]
    public void DeletedSheet_WithConditionalFormats_GivesNoWarning()
    {
        var workbook = Load(ThreeSheetFile());
        workbook.Sheets[1].ConditionalFormats.Should().NotBeEmpty();
        new RemoveSheetCommand(workbook.Sheets[1].Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        Save(workbook, out var warnings);

        warnings.Should().BeEmpty();
    }

    [Fact]
    public void ChangedConditionalFormatOnAKeptSheet_IsSaved()
    {
        var workbook = Load(ThreeSheetFile());
        new RemoveSheetCommand(workbook.Sheets[1].Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        workbook.Sheets[0].ConditionalFormats.Should().NotBeEmpty();
        workbook.Sheets[0].ConditionalFormats.Clear();

        var saved = Save(workbook, out var warnings);

        warnings.Should().NotContain(warning => warning.StartsWith("[xls-save]:", StringComparison.Ordinal));
        Load(saved).Sheets[0].ConditionalFormats.Should().BeEmpty();
    }

    [Fact]
    public void NamesAfterTheDeletedSheetsNames_KeepTheirPlace()
    {
        // Validations, conditional formats and charts kept from the file name a name by its place in
        // the NAME table. Removing a name from the middle of the table moved Glob's place to ToGone.
        var hssf = new HSSFWorkbook();
        foreach (var sheetName in new[] { "Keep", "Gone", "After" })
        {
            var sheet = hssf.CreateSheet(sheetName);
            for (var row = 0; row < 3; row++)
                sheet.CreateRow(row).CreateCell(0).SetCellValue(row + 1);
        }

        AddName(hssf, "Loc", 1, "Gone!$A$1");
        AddName(hssf, "Glob", -1, "Keep!$A$1:$A$3");
        AddName(hssf, "ToGone", -1, "Gone!$A$1");
        AddName(hssf, "ALoc", 2, "After!$A$1:$A$2");
        var keep = (HSSFSheet)hssf.GetSheetAt(0);
        var helper = keep.GetDataValidationHelper();
        keep.AddValidationData(helper.CreateValidation(
            helper.CreateFormulaListConstraint("Glob"),
            new NPOI.SS.Util.CellRangeAddressList(0, 2, 1, 1)));
        var formatting = keep.SheetConditionalFormatting;
        var rule = formatting.CreateConditionalFormattingRule("COUNT(Glob)>1");
        rule.CreateFontFormatting().FontColorIndex = NPOI.HSSF.Util.HSSFColor.Red.Index;
        formatting.AddConditionalFormatting([NPOI.SS.Util.CellRangeAddress.ValueOf("A1:A3")], rule);
        using var file = new MemoryStream();
        hssf.Write(file);

        var workbook = Load(file.ToArray());
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new NumberValue(9));
        new RemoveSheetCommand(workbook.Sheets[1].Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        var reloaded = Load(Save(workbook, out _)).Sheets[0];

        // A list from a name is "=Glob" in the model, as in .xlsx.
        reloaded.DataValidations.Single().Formula1.Should().Be("=Glob");
        reloaded.ConditionalFormats.Single().FormulaText.Should().Be("COUNT(Glob)>1");
    }

    private static void AddName(HSSFWorkbook hssf, string text, int sheetIndex, string formula)
    {
        var name = hssf.CreateName();
        name.NameName = text;
        name.SheetIndex = sheetIndex;
        name.RefersToFormula = formula;
    }

    // Three sheets S1..S3, each with a print area, a local name and a conditional format.
    private static byte[] ThreeSheetFile()
    {
        var hssf = new HSSFWorkbook();
        for (var index = 0; index < 3; index++)
        {
            var sheet = (HSSFSheet)hssf.CreateSheet($"S{index + 1}");
            for (var row = 0; row < 6; row++)
                sheet.CreateRow(row).CreateCell(0).SetCellValue(row == 0 ? "k" : "n" + (row % 2));
            hssf.SetPrintArea(index, "$A$1:$A$6");
            var name = hssf.CreateName();
            name.NameName = "Local";
            name.SheetIndex = index;
            name.RefersToFormula = $"'S{index + 1}'!$A$1";
            var formatting = sheet.SheetConditionalFormatting;
            var rule = formatting.CreateConditionalFormattingRule(NPOI.SS.UserModel.ComparisonOperator.Equal, "\"n0\"");
            rule.CreateFontFormatting().FontColorIndex = NPOI.HSSF.Util.HSSFColor.Red.Index;
            formatting.AddConditionalFormatting([NPOI.SS.Util.CellRangeAddress.ValueOf("A2:A6")], rule);
        }

        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook, out IReadOnlyList<string> warnings)
    {
        using var stream = new MemoryStream();
        warnings = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        return stream.ToArray();
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
