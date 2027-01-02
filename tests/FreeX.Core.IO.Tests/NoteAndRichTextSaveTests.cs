using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

// Notes, threaded comments and rich text across .xlsx, .xlsb and .xls saves, each checked in
// Excel 365 with an Excel-made workbook.
public class NoteAndRichTextSaveTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace ExcelVml = "urn:schemas-microsoft-com:office:excel";

    [Fact]
    public void XlsbSharedString_TextBeforeTheFirstFormattedRun_KeepsTheCellFont()
    {
        // Excel writes the first run of "Bold red plain" with no run properties: that text takes the
        // cell's (bold) font. Its own .xlsb has no StrRun for it, where FreeX wrote one with font 0,
        // so the first word lost its bold.
        var si = XElement.Parse(
            "<si xmlns=\"" + Main.NamespaceName + "\"><r><t>Bold</t></r>" +
            "<r><rPr><sz val=\"11\"/><color rgb=\"FFFF0000\"/><rFont val=\"Arial\"/></rPr><t xml:space=\"preserve\"> red</t></r></si>");

        var rich = XlsbSharedStringTable.ReadRichString(si, new XlsbStylesWriter(null));

        rich.Text.Should().Be("Bold red");
        rich.Runs.Should().ContainSingle().Which.Start.Should().Be(4);
    }

    [Fact]
    public void XlsbSharedString_LeadingPlainText_KeepsTheCellFont()
    {
        var si = XElement.Parse(
            "<si xmlns=\"" + Main.NamespaceName + "\"><t>Plain</t>" +
            "<r><rPr><b/><sz val=\"11\"/><rFont val=\"Arial\"/></rPr><t xml:space=\"preserve\"> bold</t></r></si>");

        var rich = XlsbSharedStringTable.ReadRichString(si, new XlsbStylesWriter(null));

        rich.Text.Should().Be("Plain bold");
        rich.Runs.Should().ContainSingle().Which.Start.Should().Be(5);
    }

    [Fact]
    public void ShownNoteFromXls_StaysShownWhenSavedAsXlsx()
    {
        // Excel shows a note set to "always show" in an .xls, and keeps it shown when it saves the
        // file as .xlsx (<x:Visible/>). FreeX wrote <x:Visible>False</x:Visible>, which Excel reads
        // as hidden.
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(BuildXlsWithNotes()));
        var sheet = workbook.Sheets[0];
        sheet.ShownComments.Should().Contain(new CellAddress(sheet.Id, 3, 3));

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);

        using var archive = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read);
        var vmlEntry = archive.Entries.Single(entry => entry.FullName.EndsWith(".vml", StringComparison.OrdinalIgnoreCase));
        XDocument vml;
        using (var stream = vmlEntry.Open())
            vml = XDocument.Load(stream);
        var notes = vml.Descendants(ExcelVml + "ClientData")
            .ToDictionary(data => data.Element(ExcelVml + "Row")!.Value, data => data.Element(ExcelVml + "Visible"));
        notes["2"].Should().NotBeNull();
        notes["2"]!.Value.Should().BeEmpty();
        notes["0"].Should().BeNull();
    }

    [Fact]
    public void XlsSave_NamesThreadedCommentsItLeavesOut()
    {
        // The Excel 97-2003 format has no threaded comments: Excel leaves them out of an .xls.
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.ThreadedComments[new CellAddress(sheet.Id, 1, 5)] = new ThreadedComment("First thread message");
        sheet.ThreadedComments[new CellAddress(sheet.Id, 4, 5)] = new ThreadedComment("Resolved thread");

        using var saved = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, saved);

        result.Warnings.Should().ContainSingle(warning => warning.Contains("threaded comments")).Which
            .Should().Be("[Sheet1]: The Excel 97-2003 format has no threaded comments, so 2 threaded comments (E1, E4) are left out. Save as .xlsx to keep them.");
    }

    private static byte[] BuildXlsWithNotes()
    {
        using var workbook = new HSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var drawing = sheet.CreateDrawingPatriarch();
        var hidden = drawing.CreateCellComment(new HSSFClientAnchor(0, 0, 0, 0, 3, 0, 5, 3));
        hidden.String = new HSSFRichTextString("Hidden note");
        sheet.CreateRow(0).CreateCell(2).CellComment = hidden;
        var shown = drawing.CreateCellComment(new HSSFClientAnchor(0, 0, 0, 0, 3, 2, 5, 5));
        shown.String = new HSSFRichTextString("Visible note");
        shown.Visible = true;
        sheet.CreateRow(2).CreateCell(2).CellComment = shown;
        using var stream = new MemoryStream();
        workbook.Write(stream);
        return stream.ToArray();
    }
}
