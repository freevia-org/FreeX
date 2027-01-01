using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A workbook opened from .xlsx and saved as .xls keeps its form controls: each is written as an
/// Excel 97-2003 control with its kind, caption, linked cell, list and values, and an .xls opened
/// in FreeX shows them all. Before, saving to .xls left them out with a warning, and FreeX showed
/// only an .xls file's drop-downs.
/// </summary>
public sealed class LegacyXlsFormControlWriteTests
{
    [Fact]
    public void SavingEveryKindToXls_WritesControlsThatReadBackTheSame()
    {
        var workbook = WorkbookWithControls();

        var (saved, warnings) = SaveXls(workbook);
        var controls = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(saved));

        warnings.Should().NotContain(warning => warning.Contains("form control", StringComparison.Ordinal));
        controls.Warnings.Should().NotContain(warning => warning.Contains("form control", StringComparison.Ordinal));
        var read = controls.Workbook.Sheets[0].FormControls.ToDictionary(control => control.Name!);
        read.Keys.Should().BeEquivalentTo(workbook.Sheets[0].FormControls.Select(control => control.Name));

        read["btnGo"].Kind.Should().Be(FormControlKind.Button);
        read["btnGo"].Caption.Should().Be("Go");
        read["Check Box 2"].Kind.Should().Be(FormControlKind.CheckBox);
        read["Check Box 2"].Caption.Should().Be("Check me");
        read["Check Box 2"].LinkedCell.Should().Be("C1");
        read["Check Box 2"].IsChecked.Should().BeTrue();
        read["Drop Down 5"].Kind.Should().Be(FormControlKind.DropDown);
        read["Drop Down 5"].LinkedCell.Should().Be("C3");
        read["Drop Down 5"].ListFillRange.Should().Be("$A$1:$A$3");
        read["Drop Down 5"].SelectedIndex.Should().Be(2);
        read["List Box 6"].Kind.Should().Be(FormControlKind.ListBox);
        read["List Box 6"].ListFillRange.Should().Be("A1:A3");
        read["List Box 6"].SelectedIndex.Should().Be(3);
        read["Spinner 7"].Kind.Should().Be(FormControlKind.Spinner);
        (read["Spinner 7"].Value, read["Spinner 7"].Min, read["Spinner 7"].Max, read["Spinner 7"].Increment, read["Spinner 7"].PageChange)
            .Should().Be((10, 0, 50, 2, 10));
        read["Scroll Bar 8"].Kind.Should().Be(FormControlKind.ScrollBar);
        (read["Scroll Bar 8"].Value, read["Scroll Bar 8"].Min, read["Scroll Bar 8"].Max, read["Scroll Bar 8"].LinkedCell)
            .Should().Be((40, 1, 100, "C6"));
        read["Group Box 9"].Kind.Should().Be(FormControlKind.GroupBox);
        read["Group Box 9"].Caption.Should().Be("Group");
        read["Label 10"].Kind.Should().Be(FormControlKind.Label);
        read["Label 10"].Caption.Should().Be("A label");
        read["Spinner 7"].AnchorOffsets!.From.Should().Be(new DrawingAnchorPoint(6, 0, 0, 0));
    }

    [Fact]
    public void OptionButtonsInOneGroup_NameEachOther_AndTheFirstCarriesTheLinkedCell()
    {
        var workbook = WorkbookWithControls();

        var (saved, _) = SaveXls(workbook);

        var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var options = ((HSSFPatriarch)hssf.GetSheetAt(0).DrawingPatriarch).Children
            .OfType<HSSFSimpleShape>()
            .Select(shape => LegacyXlsFileAdapter.TryGetObjRecord(shape)!)
            .Where(obj => obj.SubRecords.OfType<CommonObjectDataSubRecord>().First().ObjectType == CommonObjectType.OptionButton)
            .ToList();
        options.Should().HaveCount(2);
        var ids = options.Select(obj => (int)obj.SubRecords.OfType<CommonObjectDataSubRecord>().First().ObjectId).ToList();
        var links = options.Select(obj => SubRecordData(obj, 0x0011)).ToList();
        BitConverter.ToUInt16(links[0], 0).Should().Be((ushort)ids[1]);
        BitConverter.ToUInt16(links[0], 2).Should().Be(1, "the first button starts the group");
        BitConverter.ToUInt16(links[1], 0).Should().Be((ushort)ids[0]);
        BitConverter.ToUInt16(links[1], 2).Should().Be(0);
        SubRecordData(options[0], 0x0014).Should().NotBeEmpty("the first button carries the group's linked cell");
        SubRecordData(options[1], 0x0014).Should().BeEmpty();

        var read = new LegacyXlsFileAdapter().Load(new MemoryStream(saved)).Sheets[0].FormControls
            .Where(control => control.Kind == FormControlKind.OptionButton).ToList();
        read.Select(control => control.IsChecked).Should().Equal(false, true);
    }

    [Fact]
    public void ADropDownExcelMadeForItself_IsNotAControl_NorNamedInTheWarning()
    {
        using var source = new HSSFWorkbook();
        var sheet = source.CreateSheet("Sheet1");
        var patriarch = (HSSFPatriarch)sheet.CreateDrawingPatriarch();
        var arrow = patriarch.CreateComboBox(new HSSFClientAnchor(0, 0, 0, 0, 1, 3, 2, 4));
        // A PivotTable field's arrow, as Excel 97 writes it: fUIObj set.
        var common = LegacyXlsFileAdapter.TryGetObjRecord(arrow)!.SubRecords.OfType<CommonObjectDataSubRecord>().First();
        common.Option = 0x2101;
        using var file = new MemoryStream();
        source.Write(file);

        var loaded = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(file.ToArray()));

        loaded.Workbook.Sheets[0].FormControls.Should().BeEmpty();
        loaded.Warnings.Should().NotContain(warning => warning.Contains("form control", StringComparison.Ordinal));
    }

    [Fact]
    public void AControlsHiddenStandInShapeFromXlsx_IsNotWrittenAsAShape()
    {
        var workbook = WorkbookWithControls();
        var sheet = workbook.Sheets[0];
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Kind = DrawingShapeKind.Rectangle,
            Anchor = new CellAddress(sheet.Id, 1, 5),
            SourceDrawingObjectId = 1025,
            ShapeText = "Go",
            IsVisible = false,
        });

        var (saved, _) = SaveXls(workbook);

        var loaded = new LegacyXlsFileAdapter().Load(new MemoryStream(saved)).Sheets[0];
        loaded.DrawingShapes.Should().BeEmpty();
        loaded.FormControls.Should().HaveCount(sheet.FormControls.Count);
    }

    [Fact]
    public void ACaptionOfSeveralLines_IsWrittenToXlsxVmlAsOneDivEachLine()
    {
        var workbook = new Workbook("Controls");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.FormControls.Add(new FormControlModel
        {
            Kind = FormControlKind.Button,
            Caption = "First line\nSecond line",
            Anchor = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 4, 4)),
        });

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);

        using var archive = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read);
        var vml = archive.Entries.Single(entry => entry.FullName.EndsWith(".vml", StringComparison.OrdinalIgnoreCase));
        using var stream = vml.Open();
        var textbox = XDocument.Load(stream).Descendants(XName.Get("textbox", "urn:schemas-microsoft-com:vml")).Single();
        textbox.Elements().Select(div => div.Value).Should().Equal("First line", "Second line");
    }

    // The ten controls of an Excel-made test sheet, as FreeX reads them from its .xlsx.
    private static Workbook WorkbookWithControls()
    {
        var workbook = new Workbook("Controls");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new TextValue("a") });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { Value = new TextValue("b") });
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new Cell { Value = new TextValue("c") });
        uint id = 1025;
        void Add(FormControlKind kind, string name, (uint Col, uint Row, uint ToCol, uint ToRow) at, Action<FormControlModel>? set = null)
        {
            var control = new FormControlModel
            {
                Kind = kind,
                Name = name,
                ShapeId = id++,
                Anchor = new GridRange(new CellAddress(sheet.Id, at.Row + 1, at.Col + 1), new CellAddress(sheet.Id, at.ToRow + 1, at.ToCol + 1)),
                AnchorOffsets = new DrawingAnchorRange(
                    new DrawingAnchorPoint(at.Col, 0, at.Row, 0),
                    new DrawingAnchorPoint(at.ToCol, 0, at.ToRow, 0)),
            };
            set?.Invoke(control);
            sheet.FormControls.Add(control);
        }

        Add(FormControlKind.Button, "btnGo", (4, 0, 5, 2), control => control.Caption = "Go");
        Add(FormControlKind.CheckBox, "Check Box 2", (4, 2, 6, 4), control =>
        {
            control.Caption = "Check me";
            control.LinkedCell = "C1";
            control.IsChecked = true;
            control.Value = 1;
        });
        Add(FormControlKind.OptionButton, "Option Button 3", (4, 4, 6, 6), control =>
        {
            control.Caption = "Opt A";
            control.LinkedCell = "C2";
        });
        Add(FormControlKind.OptionButton, "Option Button 4", (4, 6, 6, 7), control =>
        {
            control.Caption = "Opt B";
            control.IsChecked = true;
            control.Value = 1;
        });
        Add(FormControlKind.DropDown, "Drop Down 5", (4, 8, 6, 9), control =>
        {
            control.LinkedCell = "C3";
            control.ListFillRange = "$A$1:$A$3";
            control.SelectedIndex = 2;
        });
        Add(FormControlKind.ListBox, "List Box 6", (4, 10, 6, 14), control =>
        {
            control.LinkedCell = "C4";
            control.ListFillRange = "A1:A3";
            control.SelectedIndex = 3;
        });
        Add(FormControlKind.Spinner, "Spinner 7", (6, 0, 7, 2), control =>
        {
            control.LinkedCell = "C5";
            (control.Value, control.Min, control.Max, control.Increment, control.PageChange) = (10, 0, 50, 2, 10);
        });
        Add(FormControlKind.ScrollBar, "Scroll Bar 8", (6, 3, 9, 4), control =>
        {
            control.LinkedCell = "C6";
            (control.Value, control.Min, control.Max, control.Increment, control.PageChange) = (40, 1, 100, 1, 10);
        });
        Add(FormControlKind.GroupBox, "Group Box 9", (3, 14, 6, 18), control => control.Caption = "Group");
        Add(FormControlKind.Label, "Label 10", (6, 5, 8, 6), control => control.Caption = "A label");
        return workbook;
    }

    private static (byte[] Bytes, IReadOnlyList<string> Warnings) SaveXls(Workbook workbook)
    {
        using var output = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, output);
        return (output.ToArray(), result.Warnings);
    }

    private static byte[] SubRecordData(ObjRecord obj, int sid)
    {
        foreach (var subRecord in obj.SubRecords)
        {
            if (subRecord is CommonObjectDataSubRecord or LbsDataSubRecord or EndSubRecord)
                continue;
            var bytes = subRecord.Serialize();
            if (BitConverter.ToUInt16(bytes, 0) == sid)
                return bytes[4..];
        }
        return [];
    }
}
