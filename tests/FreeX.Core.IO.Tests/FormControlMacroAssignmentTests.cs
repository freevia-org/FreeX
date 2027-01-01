using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The macro assigned to a form control (Excel's Assign Macro) is read from .xlsx, .xlsm and .xls
/// and written back to each, so a button still runs its macro after a save in another format.
/// Before, the model had no place for it and every save dropped it with no warning.
/// </summary>
public sealed class FormControlMacroAssignmentTests
{
    private static readonly FormControlKind[] EveryKind =
    [
        FormControlKind.Button, FormControlKind.CheckBox, FormControlKind.OptionButton, FormControlKind.ListBox,
        FormControlKind.DropDown, FormControlKind.Spinner, FormControlKind.ScrollBar, FormControlKind.GroupBox,
        FormControlKind.Label,
    ];

    [Fact]
    public void EveryKindSavedToXls_ReadsBackWithItsMacro()
    {
        var workbook = WorkbookWithControls(kind => "Run_" + kind);

        var (saved, warnings) = SaveXls(workbook);

        warnings.Should().BeEmpty();
        var read = new LegacyXlsFileAdapter().Load(new MemoryStream(saved)).Sheets[0].FormControls;
        read.Select(control => (control.Kind, control.Macro))
            .Should().BeEquivalentTo(EveryKind.Select(kind => (kind, (string?)("Run_" + kind))));
    }

    [Fact]
    public void TheMacroSubRecord_ComesAfterTheControlsDataAndBeforeItsFormulas()
    {
        // Excel refuses to open a file whose ftMacro sits elsewhere (MS-XLS 2.4.181).
        var workbook = WorkbookWithControls(_ => "Run");
        foreach (var control in workbook.Sheets[0].FormControls)
            control.LinkedCell = control.Kind is FormControlKind.Button or FormControlKind.GroupBox or FormControlKind.Label ? null : "C1";

        var (saved, _) = SaveXls(workbook);

        var hssf = new HSSFWorkbook(new MemoryStream(saved));
        foreach (var shape in ((HSSFPatriarch)hssf.GetSheetAt(0).DrawingPatriarch).Children.OfType<HSSFSimpleShape>())
        {
            var sids = SubRecordIds(LegacyXlsFileAdapter.TryGetObjRecord(shape)!);
            var macro = sids.IndexOf(0x0004);
            macro.Should().BePositive();
            sids.Take(macro).Should().OnlyContain(sid => sid == 0x0015 || sid == 0x000A || sid == 0x000B || sid == 0x000C);
        }
    }

    [Fact]
    public void ControlsSharingAMacro_ReferToOneName_AndAMacroOfThisWorkbookLosesItsPrefix()
    {
        var workbook = WorkbookWithControls(kind => kind == FormControlKind.Label ? "[0]!Shared" : "Shared");

        var (saved, _) = SaveXls(workbook);

        var hssf = new HSSFWorkbook(new MemoryStream(saved));
        Enumerable.Range(0, hssf.NumberOfNames).Select(i => hssf.GetNameAt(i).NameName).Should().Equal("Shared");
        new LegacyXlsFileAdapter().Load(new MemoryStream(saved)).Sheets[0].FormControls
            .Select(control => control.Macro).Should().OnlyContain(macro => macro == "Shared");
    }

    [Fact]
    public void AMacroTheXlsFormatCannotName_IsNamedInTheSaveWarning()
    {
        var workbook = WorkbookWithControls(kind => kind == FormControlKind.Button ? "'Other Book.xls'!Run" : null);

        var (saved, warnings) = SaveXls(workbook);

        warnings.Should().ContainSingle(warning => warning.Contains("'Other Book.xls'!Run", StringComparison.Ordinal));
        new LegacyXlsFileAdapter().Load(new MemoryStream(saved)).Sheets[0].FormControls
            .Should().HaveCount(EveryKind.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryKindSavedToXlsx_WritesTheMacroToControlPrAndVml_AndReadsItBack(bool macroEnabled)
    {
        var workbook = WorkbookWithControls(kind => "Run_" + kind);

        using var saved = new MemoryStream();
        if (macroEnabled)
            new XlsmFileAdapter().Save(workbook, saved);
        else
            new XlsxFileAdapter().Save(workbook, saved);

        using (var archive = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read))
        {
            var vml = archive.Entries.Single(entry => entry.FullName.EndsWith(".vml", StringComparison.OrdinalIgnoreCase));
            using var stream = vml.Open();
            XDocument.Load(stream).Descendants(XName.Get("FmlaMacro", "urn:schemas-microsoft-com:office:excel"))
                .Select(element => element.Value)
                .Should().BeEquivalentTo(EveryKind.Select(kind => "Run_" + kind));
        }

        var read = macroEnabled
            ? new XlsmFileAdapter().Load(new MemoryStream(saved.ToArray()))
            : new XlsxFileAdapter().Load(new MemoryStream(saved.ToArray()));
        read.Sheets[0].FormControls.Select(control => (control.Kind, control.Macro))
            .Should().BeEquivalentTo(EveryKind.Select(kind => (kind, (string?)("Run_" + kind))));
    }

    [Fact]
    public void AMacroFromXls_IsKeptOnSaveToXlsx()
    {
        var (xls, _) = SaveXls(WorkbookWithControls(kind => "Run_" + kind));
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(xls));

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);

        new XlsxFileAdapter().Load(new MemoryStream(saved.ToArray())).Sheets[0].FormControls
            .Select(control => control.Macro)
            .Should().BeEquivalentTo(EveryKind.Select(kind => "Run_" + kind));
    }

    private static Workbook WorkbookWithControls(Func<FormControlKind, string?> macro)
    {
        var workbook = new Workbook("Macros");
        var sheet = workbook.AddSheet("Sheet1");
        uint row = 0;
        foreach (var kind in EveryKind)
        {
            sheet.FormControls.Add(new FormControlModel
            {
                Kind = kind,
                Name = kind + " 1",
                Caption = kind is FormControlKind.Button or FormControlKind.CheckBox or FormControlKind.OptionButton
                    or FormControlKind.GroupBox or FormControlKind.Label ? kind.ToString() : null,
                Anchor = new GridRange(new CellAddress(sheet.Id, row + 1, 5), new CellAddress(sheet.Id, row + 2, 7)),
                AnchorOffsets = new DrawingAnchorRange(new DrawingAnchorPoint(4, 0, row, 0), new DrawingAnchorPoint(6, 0, row + 1, 0)),
                Macro = macro(kind),
            });
            row += 3;
        }
        return workbook;
    }

    private static (byte[] Bytes, IReadOnlyList<string> Warnings) SaveXls(Workbook workbook)
    {
        using var output = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, output);
        return (output.ToArray(), result.Warnings);
    }

    private static List<int> SubRecordIds(ObjRecord obj)
    {
        var sids = new List<int>();
        foreach (var subRecord in obj.SubRecords)
        {
            switch (subRecord)
            {
                case CommonObjectDataSubRecord:
                    sids.Add(0x0015);
                    break;
                case LbsDataSubRecord:
                    sids.Add(0x0013);
                    break;
                case EndSubRecord:
                    break;
                default:
                    sids.Add(BitConverter.ToUInt16(subRecord.Serialize(), 0));
                    break;
            }
        }
        return sids;
    }
}
