using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

// Checked in Excel 365 with Excel-made .xls, .xlsx and .xlsb files whose notes have a bold
// author line and a word in blue: Excel keeps that formatting when it saves the file in either
// of the other formats. FreeX kept it between .xlsx and .xlsb only; a save from .xls, or to
// .xls, wrote the notes as plain text.
public class NoteFormattingAcrossFormatsTests
{
    private static readonly CellColor Blue = new(0, 0, 255);

    private static (Workbook Workbook, CellAddress Address) NoteWorkbook()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 3);
        sheet.Comments[address] = "Author:\nbody blue";
        sheet.CommentAuthors[address] = "Author";
        sheet.CommentRuns[address] =
        [
            new CellTextRun("Author:", true, null, null, null, "Tahoma", 9, null),
            new CellTextRun("\nbody ", false, null, null, null, "Tahoma", 9, null),
            new CellTextRun("blue", false, null, null, null, "Tahoma", 9, CellRunColor.FromRgb(Blue)),
        ];
        return (workbook, address);
    }

    private static Workbook SaveAndLoad(Workbook workbook, IFileAdapter adapter)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        return adapter.Load(new MemoryStream(stream.ToArray()));
    }

    private static void ShouldKeepFormatting(Workbook workbook)
    {
        var sheet = workbook.Sheets[0];
        var address = new CellAddress(sheet.Id, 1, 3);
        sheet.Comments[address].Should().Be("Author:\nbody blue");
        var runs = sheet.GetCommentRuns(address);
        runs.Should().NotBeNull();
        var bold = string.Concat(runs!.Where(run => run.Bold == true).Select(run => run.Text));
        bold.Should().Be("Author:");
        var blue = string.Concat(runs!.Where(run => run.FontColor is { Kind: CellRunColorKind.Rgb } color && color.Rgb == Blue)
            .Select(run => run.Text));
        blue.Should().Be("blue");
    }

    [Fact]
    public void NoteFormatting_IsKeptFromXlsToXlsxAndXlsb()
    {
        var (workbook, _) = NoteWorkbook();
        var fromXls = SaveAndLoad(workbook, new LegacyXlsFileAdapter());
        ShouldKeepFormatting(fromXls);

        ShouldKeepFormatting(SaveAndLoad(fromXls, new XlsxFileAdapter()));
        ShouldKeepFormatting(SaveAndLoad(fromXls, new XlsbFileAdapter()));
    }

    [Fact]
    public void NoteFormatting_IsKeptFromXlsxAndXlsbToXls()
    {
        var (workbook, _) = NoteWorkbook();
        foreach (IFileAdapter adapter in new IFileAdapter[] { new XlsxFileAdapter(), new XlsbFileAdapter() })
        {
            var loaded = SaveAndLoad(workbook, adapter);
            ShouldKeepFormatting(loaded);
            ShouldKeepFormatting(SaveAndLoad(loaded, new LegacyXlsFileAdapter()));
        }
    }

    [Fact]
    public void EditedNote_IsWrittenAsPlainText()
    {
        var (workbook, address) = NoteWorkbook();
        workbook.Sheets[0].Comments[address] = "Author:\nnew text";
        workbook.Sheets[0].GetCommentRuns(address).Should().BeNull();

        foreach (IFileAdapter adapter in new IFileAdapter[] { new LegacyXlsFileAdapter(), new XlsxFileAdapter() })
        {
            var reloaded = SaveAndLoad(workbook, adapter).Sheets[0];
            var reloadedAddress = new CellAddress(reloaded.Id, 1, 3);
            reloaded.Comments[reloadedAddress].Should().Be("Author:\nnew text");
            var runs = reloaded.GetCommentRuns(reloadedAddress);
            (runs is null || runs.All(run => run.Bold != true)).Should().BeTrue();
        }
    }
}
