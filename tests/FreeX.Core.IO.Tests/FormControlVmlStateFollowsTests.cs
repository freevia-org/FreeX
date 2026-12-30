using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A control's state is written twice, in its ctrlProp part and in the sheet's VML. A file that
/// already had the VML kept its old state there: a box cleared in FreeX still read as checked to
/// anything reading the VML. Checked in Excel: it writes <c>x:Checked</c> 1 (2 for mixed, none
/// for a clear box), <c>x:Val</c> for a spinner and <c>x:Sel</c> for a list, and it opens FreeX's
/// saved files with the edited states.
/// </summary>
public sealed class FormControlVmlStateFollowsTests
{
    private static readonly XNamespace ExcelVml = "urn:schemas-microsoft-com:office:excel";

    [Fact]
    public void StatesChangedAfterOpening_AreWrittenToTheVmlToo()
    {
        var workbook = new Workbook("controls");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 8), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 8), new TextValue("b"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 8), new TextValue("c"));
        sheet.FormControls.Add(new FormControlModel { Kind = FormControlKind.CheckBox, Name = "On", Anchor = GridRange.Parse("B2:C3", sheet.Id), IsChecked = true, LinkedCell = "$E$1" });
        sheet.FormControls.Add(new FormControlModel { Kind = FormControlKind.CheckBox, Name = "Off", Anchor = GridRange.Parse("B5:C6", sheet.Id) });
        sheet.FormControls.Add(new FormControlModel { Kind = FormControlKind.CheckBox, Name = "Mixed", Anchor = GridRange.Parse("B8:C9", sheet.Id), Value = 2 });
        sheet.FormControls.Add(new FormControlModel { Kind = FormControlKind.Spinner, Name = "Spin", Anchor = GridRange.Parse("E2:E4", sheet.Id), Value = 5, Min = 0, Max = 50 });
        sheet.FormControls.Add(new FormControlModel { Kind = FormControlKind.ListBox, Name = "List", Anchor = GridRange.Parse("F2:G6", sheet.Id), ListFillRange = "$H$1:$H$3", SelectedIndex = 2 });
        var opened = SaveAndLoad(workbook, out _);
        var controls = opened.GetSheetAt(0).FormControls;

        controls.Single(c => c.Name == "On").IsChecked = false;
        controls.Single(c => c.Name == "Off").IsChecked = true;
        var mixed = controls.Single(c => c.Name == "Mixed");
        mixed.Value = null;
        mixed.IsChecked = true;
        controls.Single(c => c.Name == "Spin").Value = 7;
        controls.Single(c => c.Name == "List").SelectedIndex = 3;
        SaveAndLoad(opened, out var vml);

        var clientData = vml.Descendants(ExcelVml + "ClientData").ToList();
        clientData.Should().HaveCount(5);
        clientData[0].Element(ExcelVml + "Checked").Should().BeNull();
        clientData[0].Element(ExcelVml + "FmlaLink")!.Value.Should().Be("$E$1");
        clientData[1].Element(ExcelVml + "Checked")!.Value.Should().Be("1");
        clientData[2].Element(ExcelVml + "Checked")!.Value.Should().Be("1");
        clientData[3].Element(ExcelVml + "Val")!.Value.Should().Be("7");
        clientData[4].Element(ExcelVml + "Sel")!.Value.Should().Be("3");
    }

    private static Workbook SaveAndLoad(Workbook workbook, out XDocument vml)
    {
        var adapter = new XlsxFileAdapter();
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            var entry = archive.Entries.Single(e => e.FullName.StartsWith("xl/drawings/vmlDrawing", StringComparison.Ordinal));
            using var stream = entry.Open();
            vml = XDocument.Load(stream);
        }

        saved.Position = 0;
        return adapter.Load(saved);
    }
}
