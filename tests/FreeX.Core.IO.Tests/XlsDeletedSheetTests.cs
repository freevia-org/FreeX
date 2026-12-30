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

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        Enumerable.Range(0, hssf.NumberOfNames).Select(index => hssf.GetNameAt(index))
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
    public void ChangedConditionalFormatOnAKeptSheet_StillWarns()
    {
        var workbook = Load(ThreeSheetFile());
        new RemoveSheetCommand(workbook.Sheets[1].Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        workbook.Sheets[0].ConditionalFormats.Clear();

        Save(workbook, out var warnings);

        warnings.Should().ContainSingle(warning => warning.StartsWith("[xls-save]:", StringComparison.Ordinal));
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
