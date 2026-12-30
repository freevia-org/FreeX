using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer never wrote the calculation settings or the Allow Users to Edit Ranges list:
/// a manual workbook came back automatic, iteration was lost (so a workbook relying on it showed
/// circular reference errors), and new editable ranges were dropped, locking people out of cells
/// they were meant to edit.
/// </summary>
public sealed class XlsCalculationAndEditRangeTests
{
    [Theory]
    [InlineData(WorkbookCalculationMode.Manual)]
    [InlineData(WorkbookCalculationMode.AutomaticExceptDataTables)]
    [InlineData(WorkbookCalculationMode.Automatic)]
    public void CalculationSettings_AreSaved(WorkbookCalculationMode mode)
    {
        var workbook = NewWorkbook();
        workbook.AddSheet("Second");
        workbook.CalculationMode = mode;
        workbook.IterativeCalculation = true;
        workbook.MaxCalculationIterations = 50;
        workbook.MaxCalculationChange = 0.01;

        var saved = Save(workbook);
        var loaded = Load(saved);

        loaded.CalculationMode.Should().Be(mode);
        loaded.IterativeCalculation.Should().BeTrue();
        loaded.MaxCalculationIterations.Should().Be(50);
        loaded.MaxCalculationChange.Should().Be(0.01);
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        for (var index = 0; index < hssf.NumberOfSheets; index++)
        {
            var records = ((HSSFSheet)hssf.GetSheetAt(index)).Sheet.Records;
            records.OfType<IterationRecord>().Single().Iteration.Should().BeTrue();
            records.OfType<CalcCountRecord>().Single().Iterations.Should().Be(50);
        }
    }

    [Fact]
    public void CalculationSettingsChangedOnAnXls_AreSaved()
    {
        var workbook = NewWorkbook();
        workbook.CalculationMode = WorkbookCalculationMode.Manual;
        workbook.IterativeCalculation = true;
        var loaded = Load(Save(workbook));
        loaded.CalculationMode = WorkbookCalculationMode.Automatic;
        loaded.IterativeCalculation = false;
        loaded.MaxCalculationIterations = null;

        var reloaded = Load(Save(loaded));

        reloaded.CalculationMode.Should().Be(WorkbookCalculationMode.Automatic);
        reloaded.IterativeCalculation.Should().BeFalse();
        reloaded.MaxCalculationIterations.Should().BeNull();
    }

    [Fact]
    public void EditRanges_AreSavedWithTheirPasswords()
    {
        var workbook = NewWorkbook();
        var sheet = workbook.Sheets[0];
        var budget = Range(sheet, 2, 2, 5, 3);
        sheet.AllowEditRanges.Add(budget);
        sheet.AllowEditRangePasswords[budget] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("pw");
        sheet.AllowEditRanges.Add(Range(sheet, 1, 5, 3, 5));
        sheet.IsProtected = true;

        var saved = Save(workbook);
        var loaded = Load(saved).Sheets[0];

        loaded.AllowEditRanges.Should().BeEquivalentTo([Range(loaded, 2, 2, 5, 3), Range(loaded, 1, 5, 3, 5)]);
        loaded.AllowEditRangePasswords[Range(loaded, 2, 2, 5, 3)].Should().Be(ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("pw"));
        loaded.AllowEditRangePasswords.Should().NotContainKey(Range(loaded, 1, 5, 3, 5));
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var records = ((HSSFSheet)hssf.GetSheetAt(0)).Sheet.Records;
        records.OfType<FeatHdrRecord>().Should().ContainSingle();
        records.OfType<FeatRecord>().Select(record => ((NPOI.HSSF.Record.Common.FeatProtection)record.SharedFeature).GetTitle())
            .Should().Equal("Range1", "Range2");
    }

    [Fact]
    public void EditRangesChangedOnAnXls_KeepTheTitlesOfTheRest()
    {
        var workbook = NewWorkbook();
        var sheet = workbook.Sheets[0];
        sheet.AllowEditRanges.Add(Range(sheet, 1, 1, 1, 1));
        sheet.AllowEditRanges.Add(Range(sheet, 2, 2, 2, 2));
        var loaded = Load(Save(workbook));
        var loadedSheet = loaded.Sheets[0];
        loadedSheet.AllowEditRanges.Remove(Range(loadedSheet, 1, 1, 1, 1));
        loadedSheet.AllowEditRanges.Add(Range(loadedSheet, 3, 3, 4, 4));

        var saved = Save(loaded);

        var reloaded = Load(saved).Sheets[0];
        reloaded.AllowEditRanges.Should().BeEquivalentTo([Range(reloaded, 2, 2, 2, 2), Range(reloaded, 3, 3, 4, 4)]);
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var titles = ((HSSFSheet)hssf.GetSheetAt(0)).Sheet.Records.OfType<FeatRecord>()
            .Select(record => ((NPOI.HSSF.Record.Common.FeatProtection)record.SharedFeature).GetTitle());
        titles.Should().Equal("Range2", "Range1");
    }

    [Fact]
    public void EditRangePasswordExcel97CannotHold_IsLeftOffWithAWarning()
    {
        // Excel does the same when it saves an .xlsx with such a range as .xls.
        var workbook = NewWorkbook();
        var sheet = workbook.Sheets[0];
        var range = Range(sheet, 2, 2, 3, 3);
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.EncodeIso29500Hash("SHA-512", "100000", "c2FsdA==", "aGFzaA==");

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        var loaded = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().Contain(warning => warning.Contains("editable ranges B2:C3 could not be saved"));
        loaded.AllowEditRanges.Should().ContainSingle();
        loaded.AllowEditRangePasswords.Should().BeEmpty();
    }

    private static GridRange Range(Sheet sheet, uint firstRow, uint firstColumn, uint lastRow, uint lastColumn) =>
        new(new CellAddress(sheet.Id, firstRow, firstColumn), new CellAddress(sheet.Id, lastRow, lastColumn));

    private static Workbook NewWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        return workbook;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
