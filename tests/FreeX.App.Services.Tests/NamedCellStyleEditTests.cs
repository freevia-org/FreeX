using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.IO;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Services.Tests;

/// <summary>
/// A cell remembers the named cell style it is based on (CellStyle.ParentStyleName). Like Excel,
/// Clear Formats and the Normal style make it Normal again, and a Cell Styles gallery pick or a
/// custom style makes it based on that style; Undo restores the previous one.
/// </summary>
public sealed class NamedCellStyleEditTests
{
    private static (WorkbookSession Session, Sheet Sheet, CellAddress A1) CreateGoodCell()
    {
        var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var a1 = new CellAddress(sheet.Id, 1, 1);
        session.SelectCell(a1);
        session.CommitCellText("x").Success.Should().BeTrue();
        session.SelectCell(a1);
        session.SetSelectedRangeCellStylePreset(CellStylePreset.Good).Success.Should().BeTrue();
        return (session, sheet, a1);
    }

    private static string? Parent(WorkbookSession session, Sheet sheet, CellAddress address) =>
        session.Workbook.GetStyle(WorkbookSession.GetCellStyleId(sheet, address)).ParentStyleName;

    [Fact]
    public void AGalleryStyleMakesTheCellBasedOnIt()
    {
        var (session, sheet, a1) = CreateGoodCell();
        using (session)
            Parent(session, sheet, a1).Should().Be("Good");
    }

    [Fact]
    public void ClearFormatsMakesTheCellNormalAgain_AndUndoRestoresIt()
    {
        var (session, sheet, a1) = CreateGoodCell();
        using (session)
        {
            session.ClearSelectedRangeFormats().Success.Should().BeTrue();
            Parent(session, sheet, a1).Should().BeNull();

            session.UndoLastEdit().Success.Should().BeTrue();
            Parent(session, sheet, a1).Should().Be("Good");
        }
    }

    [Fact]
    public void TheNormalStyleMakesTheCellNormalAgain()
    {
        var (session, sheet, a1) = CreateGoodCell();
        using (session)
        {
            session.SetSelectedRangeCellStylePreset(CellStylePreset.Normal).Success.Should().BeTrue();
            Parent(session, sheet, a1).Should().BeNull();
        }
    }

    [Fact]
    public void AnotherGalleryStyleReplacesTheParent_AndUndoRestoresIt()
    {
        var (session, sheet, a1) = CreateGoodCell();
        using (session)
        {
            session.SetSelectedRangeCellStylePreset(CellStylePreset.Bad).Success.Should().BeTrue();
            Parent(session, sheet, a1).Should().Be("Bad");

            session.UndoLastEdit().Success.Should().BeTrue();
            Parent(session, sheet, a1).Should().Be("Good");
        }
    }

    // Excel's Range.Style.Name and saved cellStyle name: "20% - Accent1", "Heading 1", "Comma [0]".
    [Theory]
    [InlineData(CellStylePreset.Accent1_20, "20% - Accent1")]
    [InlineData(CellStylePreset.Accent6_60, "60% - Accent6")]
    [InlineData(CellStylePreset.Heading1, "Heading 1")]
    [InlineData(CellStylePreset.Comma0, "Comma [0]")]
    [InlineData(CellStylePreset.CheckCell, "Check Cell")]
    public void GalleryStylesUseExcelsStyleNames(CellStylePreset preset, string excelName)
    {
        CellStyleDiffPlanner.GetCellStylePresetExcelName(preset).Should().Be(excelName);
        CellStyleDiffPlanner.GetCellStylePresetDiff(preset).ParentStyleName.Should().Be(excelName);
    }

    [Fact]
    public void ACustomStyleMakesTheCellBasedOnIt()
    {
        var (session, sheet, a1) = CreateGoodCell();
        using (session)
        {
            session.DefineCustomCellStyleFromActiveCell("Big Number", CustomCellStyleParts.Font).Success.Should().BeTrue();
            var b1 = new CellAddress(sheet.Id, 1, 2);
            session.SelectCell(b1);
            session.ApplyCustomCellStyle("big number").Success.Should().BeTrue();

            Parent(session, sheet, b1).Should().Be("Big Number");
        }
    }

    // A new workbook has no Bad style; Excel adds <cellStyle name="Bad" builtinId="27"/> when the
    // style is applied, and the cell's xf points at it.
    [Fact]
    public void AGalleryStyleTheFileDoesNotHaveYetIsSavedAsExcelsBuiltInStyle()
    {
        var (session, sheet, a1) = CreateGoodCell();
        using (session)
        {
            session.SetSelectedRangeCellStylePreset(CellStylePreset.Bad).Success.Should().BeTrue();

            using var saved = new MemoryStream();
            new XlsxFileAdapter().Save(session.Workbook, saved);
            saved.Position = 0;
            using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XDocument Load(string path)
            {
                using var stream = archive.GetEntry(path)!.Open();
                return XDocument.Load(stream);
            }

            var styles = Load("xl/styles.xml").Root!;
            var bad = styles.Element(ns + "cellStyles")!.Elements(ns + "cellStyle")
                .Single(style => (string?)style.Attribute("name") == "Bad");
            bad.Attribute("builtinId")!.Value.Should().Be("27");
            var s = int.Parse(Load("xl/worksheets/sheet1.xml").Descendants(ns + "c")
                .Single(cell => (string?)cell.Attribute("r") == "A1").Attribute("s")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            styles.Element(ns + "cellXfs")!.Elements(ns + "xf").ElementAt(s).Attribute("xfId")!.Value
                .Should().Be(bad.Attribute("xfId")!.Value);
        }
    }
}
