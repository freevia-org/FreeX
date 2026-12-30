using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Hyperlinks in .xls files, as Excel writes them: a ScreenTip in an HLINKTOOLTIP record after the
/// link, a place in another file as the link's text mark, and a link set on a range as one record
/// over the range. Saving used to leave out every link with a ScreenTip and the place in a file,
/// and opening read a range link on its first cell only, and a link to a place in this workbook
/// as 'Views'!B5#'Views'!B5.
/// </summary>
public sealed class XlsHyperlinkTests
{
    [Fact]
    public void EveryKindOfLink_IsSavedAndReadBack()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        workbook.AddSheet("Views");
        Link(sheet, 1, 1, "https://example.com/a?b=1", new HyperlinkMetadata(ScreenTip: "Tip web"));
        Link(sheet, 2, 1, "Views!B5", new HyperlinkMetadata(HyperlinkTargetKind.PlaceInThisDocument, "Tip internal", "Views!B5"));
        Link(sheet, 3, 1, "../Data/report.xlsx", new HyperlinkMetadata());
        Link(sheet, 4, 1, "other.xlsx", new HyperlinkMetadata(Bookmark: "Sheet1!A1"));
        Link(sheet, 5, 1, "mailto:someone@example.com?subject=Hello%20there",
            new HyperlinkMetadata(HyperlinkTargetKind.EmailAddress, "Mail tip"));

        var saved = Save(workbook, out var warnings);

        warnings.Should().BeEmpty();
        var links = Load(saved).Sheets[0];
        Target(links, 1, 1).Should().Be(("https://example.com/a?b=1", new HyperlinkMetadata(ScreenTip: "Tip web")));
        Target(links, 2, 1).Should().Be(("Views!B5", new HyperlinkMetadata(HyperlinkTargetKind.PlaceInThisDocument, "Tip internal", "Views!B5")));
        Target(links, 3, 1).Should().Be(("../Data/report.xlsx", new HyperlinkMetadata()));
        Target(links, 4, 1).Should().Be(("other.xlsx", new HyperlinkMetadata(Bookmark: "Sheet1!A1")));
        Target(links, 5, 1).Should().Be(("mailto:someone@example.com?subject=Hello%20there",
            new HyperlinkMetadata(HyperlinkTargetKind.EmailAddress, "Mail tip")));
    }

    [Theory]
    [InlineData(@"Папка\Отчёт.xlsx")]
    [InlineData(@"..\Данные\Отчёт.xlsx")]
    [InlineData(@"C:\Данные\Папка\Отчёт.xlsx")]
    public void FileLinkWithNonLatinLetters_KeepsItsPath(string path)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        Link(sheet, 1, 1, path, new HyperlinkMetadata());
        Link(sheet, 2, 1, path, new HyperlinkMetadata(Bookmark: "Sheet1!A1"));

        var saved = Save(workbook, out var warnings);

        warnings.Should().BeEmpty();
        // Excel writes the 8-bit path with ? for each such letter, and the whole path in the file
        // moniker's Unicode part: its size, the byte count, 0x0003, then UTF-16 with no NUL.
        var link = SheetRecords(saved).OfType<HyperlinkRecord>().First();
        var unicode = System.Text.Encoding.Unicode.GetBytes(path);
        byte[] part = [.. BitConverter.GetBytes(unicode.Length + 6), .. BitConverter.GetBytes(unicode.Length), 3, 0, .. unicode];
        link.Serialize().AsSpan().IndexOf(part).Should().BePositive();
        var links = Load(saved).Sheets[0];
        Target(links, 1, 1).Should().Be((path, new HyperlinkMetadata()));
        Target(links, 2, 1).Should().Be((path, new HyperlinkMetadata(Bookmark: "Sheet1!A1")));
    }

    [Fact]
    public void ScreenTip_IsWrittenAfterItsLink()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        Link(sheet, 2, 1, "https://example.com/", new HyperlinkMetadata(ScreenTip: "Tip"));

        var records = SheetRecords(Save(workbook, out _));

        var link = records.OfType<HyperlinkRecord>().Single();
        var tooltip = records[records.IndexOf(link) + 1].Should().BeOfType<UnknownRecord>().Subject;
        tooltip.Sid.Should().Be(0x0800);
        // rt, then rows 1 to 1 and columns 0 to 0, then the text and a NUL, in UTF-16.
        tooltip.Serialize()[4..].Should().Equal(
            [0x00, 0x08, 1, 0, 1, 0, 0, 0, 0, 0, (byte)'T', 0, (byte)'i', 0, (byte)'p', 0, 0, 0]);
    }

    [Fact]
    public void LinkOnARange_IsOneRecordAndCoversEveryCell()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        var metadata = new HyperlinkMetadata(ScreenTip: "Range tip");
        foreach (var (row, col) in new[] { (1u, 2u), (1u, 3u), (2u, 2u), (2u, 3u) })
            Link(sheet, row, col, "https://example.com/range", metadata);

        var saved = Save(workbook, out _);

        var link = SheetRecords(saved).OfType<HyperlinkRecord>().Single();
        (link.FirstRow, link.LastRow, link.FirstColumn, link.LastColumn).Should().Be((0, 1, 1, 2));
        var links = Load(saved).Sheets[0];
        links.Hyperlinks.Should().HaveCount(4);
        Target(links, 2, 3).Should().Be(("https://example.com/range", metadata));
    }

    [Fact]
    public void ChangingOneCellOfARangeLink_KeepsTheLinkOnTheOthers()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        Link(sheet, 1, 1, "https://example.com/", new HyperlinkMetadata());
        Link(sheet, 2, 1, "https://example.com/", new HyperlinkMetadata());
        var opened = Load(Save(workbook, out _));
        var links = opened.Sheets[0];
        links.Hyperlinks[new CellAddress(links.Id, 1, 1)] = "https://example.org/";

        var saved = Save(opened, out var warnings);

        warnings.Should().BeEmpty();
        var reloaded = Load(saved).Sheets[0];
        Target(reloaded, 1, 1).Target.Should().Be("https://example.org/");
        Target(reloaded, 2, 1).Target.Should().Be("https://example.com/");
    }

    [Fact]
    public void LinkTooLongForXls_IsLeftOutWithAWarningThatSaysWhere()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Links");
        Link(sheet, 1, 1, "https://example.com/", new HyperlinkMetadata());
        Link(sheet, 7, 2, "https://example.com/" + new string('x', 5000), new HyperlinkMetadata());

        var saved = Save(workbook, out var warnings);

        warnings.Should().ContainSingle().Which.Should()
            .Contain("sheet 'Links'").And.Contain("the hyperlink in B7 (its address is too long for Excel 97-2003)");
        var links = Load(saved).Sheets[0];
        links.Hyperlinks.Keys.Should().Equal(new CellAddress(links.Id, 1, 1));
    }

    [Fact]
    public void OpeningAnXls_ReadsScreenTipsRangesAndPlaces()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Links");
        hssf.CreateSheet("Views");
        var place = new HSSFHyperlink(HyperlinkType.Document) { Address = "'Views'!B5" };
        sheet.CreateRow(0).CreateCell(0).Hyperlink = place;
        var range = new HSSFHyperlink(HyperlinkType.Url) { Address = "https://example.com/" };
        sheet.CreateRow(1).CreateCell(0).Hyperlink = range;
        range.LastRow = 2;
        range.LastColumn = 1;
        var records = sheet.Sheet.Records;
        var rangeRecord = records.OfType<HyperlinkRecord>().Last();
        records.Insert(records.IndexOf(rangeRecord) + 1, new UnknownRecord(0x0800,
            [0x00, 0x08, 1, 0, 2, 0, 0, 0, 1, 0, (byte)'H', 0, (byte)'i', 0, 0, 0]));
        using var stream = new MemoryStream();
        hssf.Write(stream);

        var links = Load(stream.ToArray()).Sheets[0];

        Target(links, 1, 1).Should().Be(("'Views'!B5", new HyperlinkMetadata(HyperlinkTargetKind.PlaceInThisDocument, "", "'Views'!B5")));
        foreach (var (row, col) in new[] { (2u, 1u), (2u, 2u), (3u, 1u), (3u, 2u) })
            Target(links, row, col).Should().Be(("https://example.com/", new HyperlinkMetadata(ScreenTip: "Hi")));
    }

    private static void Link(Sheet sheet, uint row, uint col, string target, HyperlinkMetadata metadata)
    {
        var address = new CellAddress(sheet.Id, row, col);
        sheet.Hyperlinks[address] = target;
        sheet.HyperlinkMetadata[address] = metadata;
    }

    private static (string Target, HyperlinkMetadata Metadata) Target(Sheet sheet, uint row, uint col)
    {
        var address = new CellAddress(sheet.Id, row, col);
        return (sheet.Hyperlinks[address], sheet.HyperlinkMetadata[address]);
    }

    private static List<RecordBase> SheetRecords(byte[] file) =>
        [.. ((HSSFSheet)new HSSFWorkbook(new MemoryStream(file)).GetSheetAt(0)).Sheet.Records];

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook, out IReadOnlyList<string> warnings)
    {
        using var stream = new MemoryStream();
        warnings = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        return stream.ToArray();
    }
}
