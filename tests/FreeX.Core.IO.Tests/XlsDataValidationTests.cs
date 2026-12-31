using System.Reflection;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula;
using NPOI.SS.Formula.PTG;
using NPOI.SS.Util;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Data validation in the Excel 97-2003 format. A DV formula keeps its relative references as
/// offsets from the rule's top-left cell, wrapped at 65,536 rows and 256 columns, so Excel's
/// =A10&gt;B12 on A11 is stored as A65536&gt;B2. The reader showed those offsets as addresses,
/// lost a number limit such as 0.5, and read a list from cells as an inline list whose only item
/// was its address. The writer wrote no validations: they were lost from a workbook made in FreeX,
/// and edits to an opened .xls were not saved.
/// </summary>
public sealed class XlsDataValidationTests
{
    [Fact]
    public void ExcelsStoredOffsets_AreReadAsTheCellsTheyMean()
    {
        var sheet = Load(XlsWith(
            Record(7, 0, "A65536>B2", null, explicitList: false, "A11"),
            Record(1, 0, "$A$1+B65536", "D1*2", explicitList: false, "A12"),
            Record(2, 6, "0.5", null, explicitList: false, "A2"),
            Record(3, 0, "$H$1:$H$3", null, explicitList: false, "A4"),
            Record(3, 0, null, null, explicitList: true, "A3")));

        Rules(sheet).Should().Equal(
            "A11 Custom A10>B12 -",
            "A12 WholeNumber $A$1+B11 D12*2",
            "A2 Decimal 0.5 -",
            "A4 List =$H$1:$H$3 -",
            "A3 List a,b,c -");
    }

    [Fact]
    public void AWorkbookMadeInFreeX_SavesItsRules()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        workbook.DefineNamedRange("Opts", GridRange.Parse("H1:H3", sheet.Id));
        Add(sheet, "A11", DvType.Custom, "A10>B12");
        Add(sheet, "D20:E22", DvType.Custom, "AND(D20>0,E19<>\"x\")");
        Add(sheet, "A12", DvType.WholeNumber, "$A$1+B11", "D12*2");
        Add(sheet, "A2", DvType.Decimal, "0.5", op: DvOperator.GreaterThanOrEqual);
        Add(sheet, "A3", DvType.List, "a,b,c");
        Add(sheet, "A4", DvType.List, "=$H$1:$H$3");
        Add(sheet, "A5", DvType.List, "=Opts");
        Add(sheet, "A6", DvType.Date, "DATE(2020,1,1)", "TODAY()");
        var full = Add(sheet, "C1:C3", DvType.TextLength, "5", op: DvOperator.LessThanOrEqual);
        full.AdditionalRanges.Add(GridRange.Parse("E5:F6", sheet.Id));
        full.AllowBlank = false;
        full.ShowDropdown = false;
        full.AlertStyle = DvAlertStyle.Warning;
        full.ShowInputMessage = false;
        full.PromptTitle = "In";
        full.PromptMessage = "Up to five";
        full.ErrorTitle = "Err";
        full.ErrorMessage = "Too long";

        var (saved, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        Rules(Load(saved)).Should().Equal(Rules(sheet));
        var reloadedSheet = Load(saved);
        var reloaded = reloadedSheet.DataValidations.Last();
        reloaded.AdditionalRanges.Should().Equal(GridRange.Parse("E5:F6", reloadedSheet.Id));
        (reloaded.AllowBlank, reloaded.ShowDropdown, reloaded.AlertStyle, reloaded.ShowInputMessage, reloaded.ShowErrorMessage)
            .Should().Be((false, false, DvAlertStyle.Warning, false, true));
        (reloaded.PromptTitle, reloaded.PromptMessage, reloaded.ErrorTitle, reloaded.ErrorMessage)
            .Should().Be(("In", "Up to five", "Err", "Too long"));
    }

    [Fact]
    public void ARowInsertedInAnOpenedXls_MovesTheRulesInTheFile()
    {
        var workbook = Load(XlsWith(Record(7, 0, "A65536>B2", null, explicitList: false, "A11")), out _);
        var sheet = workbook.Sheets[0];
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var (saved, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        Rules(Load(saved)).Should().Equal("A12 Custom A11>B13 -");
    }

    [Fact]
    public void RulesDeletedInAnOpenedXls_AreGoneFromTheFile()
    {
        var workbook = Load(XlsWith(Record(1, 0, "1", "10", explicitList: false, "A1")), out _);
        workbook.Sheets[0].DataValidations.Clear();

        Load(Save(workbook).Bytes).DataValidations.Should().BeEmpty();
    }

    [Fact]
    public void AnUnchangedSheet_KeepsItsRecords()
    {
        // Bits the model does not hold (here the IME mode) stay when the rules are not edited.
        var record = Record(1, 0, "1", "10", explicitList: false, "A1");
        typeof(DVRecord).GetField("_option_flags", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(record, record.OptionFlags | (3 << 10));
        var workbook = Load(XlsWith(record), out _);
        workbook.Sheets[0].SetCell(CellAddress.Parse("B1", workbook.Sheets[0].Id), new NumberValue(5));

        using var saved = new HSSFWorkbook(new MemoryStream(Save(workbook).Bytes));

        RecordsOf((HSSFSheet)saved.GetSheetAt(0)).Should().ContainSingle()
            .Which.OptionFlags.Should().Be(record.OptionFlags);
    }

    [Fact]
    public void ARuleOnAnotherSheet_IsLeftOutWithAWarning_AsExcelDoes()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        Add(sheet, "A1", DvType.List, "=Sheet2!$A$1:$A$2");
        Add(sheet, "A2", DvType.WholeNumber, "1", "3");

        var (saved, warnings) = Save(workbook);

        warnings.Should().ContainSingle().Which.Should().StartWith("[xls-limits]: 1 data validation rule refers to another sheet");
        Rules(Load(saved)).Should().Equal("A2 WholeNumber 1 3");
    }

    [Theory]
    // Excel refused the whole file for these ("Office has detected a problem with this file").
    [InlineData("OR(A1={1,2})")]
    [InlineData("SUM((A1,B1))>1")]
    [InlineData("A1>'[ext.xls]Sheet1'!$A$1")]
    public void AFormulaExcelWouldRefuse_LeavesOutOnlyItsRule_WithAWarning(string formula)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        Add(sheet, "C1", DvType.Custom, formula);
        Add(sheet, "A2", DvType.WholeNumber, "1", "3");

        var (saved, warnings) = Save(workbook);

        warnings.Should().ContainSingle().Which.Should().StartWith("[xls-limits]: 1 data validation rule is");
        Rules(Load(saved)).Should().Equal("A2 WholeNumber 1 3");
    }

    [Fact]
    public void AFunctionNewerThanTheFormat_IsCalledThroughAHiddenName_AsExcelWritesIt()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        Add(sheet, "C1", DvType.Custom, "AGGREGATE(9,6,A1:A5)>0");

        var (saved, _) = Save(workbook);

        // As an add-in call (NPOI's NameX) Excel showed the rule but never applied it.
        using var book = new HSSFWorkbook(new MemoryStream(saved));
        var tokens = RecordsOf((HSSFSheet)book.GetSheetAt(0)).Single().Formula1;
        var name = tokens.OfType<NamePtg>().Should().ContainSingle().Subject;
        var record = book.Workbook.GetNameRecord(name.Index);
        (record.NameText, record.OptionFlag).Should().Be(("_xlfn.AGGREGATE", (short)0x000B));
        tokens.OfType<AreaPtgBase>().Single().PtgClass.Should().Be(Ptg.CLASS_REF);
        Rules(Load(saved)).Should().Equal("C1 Custom AGGREGATE(9,6,A1:A5)>0 -");
    }

    [Theory]
    [InlineData("title")]
    [InlineData("prompt")]
    [InlineData("error title")]
    [InlineData("error")]
    public void ATextOverExcelsLimit_IsShortened_AndTheRuleIsKept(string which)
    {
        // Such texts come from .xlsx files made by other tools; the save failed on them.
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var rule = Add(sheet, "A1", DvType.WholeNumber, "1", "3");
        // An emoji (a surrogate pair) across the limit is not split.
        var limit = which is "title" or "error title" ? 32 : which == "prompt" ? 255 : 225;
        var text = new string('x', limit - 1) + "\U0001F600" + "tail";
        switch (which)
        {
            case "title": rule.PromptTitle = text; break;
            case "prompt": rule.PromptMessage = text; break;
            case "error title": rule.ErrorTitle = text; break;
            default: rule.ErrorMessage = text; break;
        }

        var (saved, warnings) = Save(workbook);

        warnings.Should().ContainSingle().Which.Should().StartWith("[xls-limits]: 1 data validation rule has a title or message longer");
        var reloaded = Load(saved).DataValidations.Should().ContainSingle().Subject;
        var kept = which switch
        {
            "title" => reloaded.PromptTitle,
            "prompt" => reloaded.PromptMessage,
            "error title" => reloaded.ErrorTitle,
            _ => reloaded.ErrorMessage,
        };
        kept.Should().Be(new string('x', limit - 1));
        reloaded.Formula1.Should().Be("1");
    }

    private static DataValidation Add(Sheet sheet, string range, DvType type, string formula1, string? formula2 = null,
        DvOperator op = DvOperator.Between)
    {
        var validation = new DataValidation
        {
            AppliesTo = GridRange.ParseCellOrRange(range, sheet.Id),
            Type = type,
            Operator = op,
            Formula1 = formula1,
            Formula2 = formula2,
        };
        sheet.DataValidations.Add(validation);
        return validation;
    }

    private static IEnumerable<string> Rules(Sheet sheet) =>
        sheet.DataValidations.Select(rule =>
            $"{Name(rule.AppliesTo)} {rule.Type} {rule.Formula1} {rule.Formula2 ?? "-"}");

    private static string Name(GridRange range) =>
        range.Start == range.End
            ? CellName(range.Start)
            : CellName(range.Start) + ":" + CellName(range.End);

    private static string CellName(CellAddress address) => CellAddress.NumberToColumnName(address.Col) + address.Row;

    // A DV record as Excel writes it: formulas with relative parts stored as offsets from the
    // rule's top-left cell (given here already as Excel stores them).
    private static DVRecord Record(int type, int op, string? formula1, string? formula2, bool explicitList, string range)
    {
        using var book = new HSSFWorkbook();
        book.CreateSheet("Sheet1");
        Ptg[]? Parse(string? text) => text is null ? null : HSSFFormulaParser.Parse(text, book, FormulaType.Cell, 0);
        var regions = new CellRangeAddressList();
        regions.AddCellRangeAddress(CellRangeAddress.ValueOf(range));
        return new DVRecord(type, op, 0, true, false, explicitList, true, null, null, true, null, null,
            explicitList ? [new StringPtg("a\0b\0c")] : Parse(formula1), Parse(formula2), regions);
    }

    private static byte[] XlsWith(params DVRecord[] records)
    {
        using var book = new HSSFWorkbook();
        var sheet = (HSSFSheet)book.CreateSheet("Sheet1");
        book.CreateSheet("Sheet2");
        var table = sheet.Sheet.GetOrCreateDataValidityTable();
        foreach (var record in records)
            table.AddDataValidation(record);
        using var stream = new MemoryStream();
        book.Write(stream);
        return stream.ToArray();
    }

    private static IReadOnlyList<DVRecord> RecordsOf(HSSFSheet sheet)
    {
        var table = typeof(InternalSheet).GetField("_dataValidityTable", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(sheet.Sheet) as DataValidityTable;
        return table is null
            ? []
            : (List<DVRecord>)typeof(DataValidityTable).GetField("_validationList", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(table)!;
    }

    private static Sheet Load(byte[] bytes) => Load(bytes, out _).Sheets[0];

    private static Workbook Load(byte[] bytes, out IReadOnlyList<string> warnings)
    {
        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes));
        warnings = result.Warnings;
        return result.Workbook;
    }

    private static (byte[] Bytes, IReadOnlyList<string> Warnings) Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        return (stream.ToArray(), result.Warnings);
    }
}
