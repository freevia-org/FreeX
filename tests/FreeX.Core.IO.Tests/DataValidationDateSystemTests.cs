using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class DataValidationDateSystemTests
{
    [Theory]
    [InlineData(false, 45292, 45293)]
    [InlineData(true, 43830, 43831)]
    public void DateBounds_UseWorkbookEpochDuringValidationAndSave(bool uses1904, double first, double last)
    {
        var workbook = new Workbook("Dates") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Data");
        var address = new CellAddress(sheet.Id, 1, 1);
        var rule = new DataValidation
        {
            AppliesTo = new GridRange(address, address),
            Type = DvType.Date,
            Operator = DvOperator.Between,
            Formula1 = "2024-01-01",
            Formula2 = "2024-01-02"
        };
        sheet.DataValidations.Add(rule);

        DataValidationService.Validate(rule, new NumberValue(first), sheet, address, workbook).Should().BeNull();
        DataValidationService.Validate(rule, new NumberValue(last), sheet, address, workbook).Should().BeNull();
        DataValidationService.Validate(rule, new NumberValue(first - 1), sheet, address, workbook).Should().NotBeNull();
        DataValidationService.Validate(rule, new NumberValue(last + 1), sheet, address, workbook).Should().NotBeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedSheet = loaded.GetSheetAt(0);
        var loadedRule = loadedSheet.DataValidations.Should().ContainSingle().Subject;
        loaded.Uses1904DateSystem.Should().Be(uses1904);
        loadedRule.Formula1.Should().Be(first.ToString(System.Globalization.CultureInfo.InvariantCulture));
        loadedRule.Formula2.Should().Be(last.ToString(System.Globalization.CultureInfo.InvariantCulture));
        DataValidationService.Validate(loadedRule, new NumberValue(first), loadedSheet,
            new CellAddress(loadedSheet.Id, 1, 1), loaded).Should().BeNull();
    }

    [Theory]
    [InlineData("43830", "43830")]
    [InlineData("=B1", "=B1")]
    public void DateBoundNormalization_DoesNotShiftExistingSerialsOrFormulas(string input, string expected) =>
        XlsxDataValidationClosedXmlMapper.NormalizeNumericFormulaForSave(DvType.Date, input, true)
            .Should().Be(expected);
}
