using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel: it draws buttons and labels to move and size with cells
/// (moveWithCells="1" sizeWithCells="1"), and check boxes, option buttons, drop-downs, list boxes,
/// spinners and scroll bars to move but not size (moveWithCells="1" only, with
/// &lt;x:SizeWithCells/&gt; in the VML). FreeX gave every new control the sizing behaviour and
/// wrote neither attribute, which Excel reads as "don't move or size with cells".
/// </summary>
public sealed class NewFormControlsSizeLikeExcelTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(FormControlKind.Button, true)]
    [InlineData(FormControlKind.CheckBox, false)]
    [InlineData(FormControlKind.OptionButton, false)]
    [InlineData(FormControlKind.DropDown, false)]
    [InlineData(FormControlKind.ListBox, false)]
    [InlineData(FormControlKind.Spinner, false)]
    [InlineData(FormControlKind.ScrollBar, false)]
    public void NewControl_IsSavedWithExcelsCellBehaviour(FormControlKind kind, bool sizes)
    {
        var workbook = new Workbook("controls");
        var sheet = workbook.AddSheet("Sheet1");
        new AddFormControlCommand(sheet.Id, new CellAddress(sheet.Id, 2, 2), kind)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.FormControls.Single().SizesWithCells.Should().Be(sizes);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            XElement worksheet;
            using (var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
                worksheet = XDocument.Load(stream).Root!;
            var anchor = worksheet.Descendants(Ns + "anchor").Single();
            ((string?)anchor.Attribute("moveWithCells")).Should().Be("1");
            ((string?)anchor.Attribute("sizeWithCells")).Should().Be(sizes ? "1" : null);
            var vml = archive.Entries.Single(e => e.FullName.EndsWith(".vml", StringComparison.Ordinal));
            using var reader = new StreamReader(vml.Open());
            reader.ReadToEnd().Contains("SizeWithCells", StringComparison.Ordinal).Should().Be(!sizes);
        }

        saved.Position = 0;
        new XlsxFileAdapter().Load(saved).GetSheetAt(0).FormControls.Single().SizesWithCells.Should().Be(sizes);

        using var native = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, native);
        native.Position = 0;
        new NativeJsonAdapter().Load(native).GetSheetAt(0).FormControls.Single().SizesWithCells.Should().Be(sizes);
    }
}
