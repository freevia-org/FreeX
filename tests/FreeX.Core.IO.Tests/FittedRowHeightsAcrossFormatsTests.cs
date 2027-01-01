using System.IO.Compression;
using System.Runtime.InteropServices;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A row Excel fitted to its contents keeps the height stored in the file, in every format. An
/// .xlsb left such rows at the default height, and an .xlsx read a wrapped row's 58pt as 42pt,
/// which a save to .xls (where Excel does not fit rows again) then kept.
/// </summary>
public sealed class FittedRowHeightsAcrossFormatsTests
{
    private static Workbook Build()
    {
        var workbook = new Workbook("Rows");
        var sheet = workbook.AddSheet("Data");
        for (uint row = 1; row <= 5; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), Cell.FromValue(new TextValue($"Row {row}")));
        sheet.DefaultRowHeight = 20;
        sheet.RowHeights[2] = 77; // fitted by Excel to 58pt, a wrapped row
        sheet.AutoFitRowHeights.Add(2);
        sheet.RowHeights[3] = 24; // fitted to 18pt, a larger font
        sheet.AutoFitRowHeights.Add(3);
        sheet.RowHeights[4] = 40; // set by the user
        sheet.HiddenRows.Add(5);
        return workbook;
    }

    private static Workbook RoundTrip(Workbook workbook, IFileAdapter adapter)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        return adapter.Load(new MemoryStream(stream.ToArray()));
    }

    // FreeX writes every height as one the user set; Excel marks a fitted row by leaving out
    // fUnsynced (0x2000) in BrtRowHdr, as here for rows 2 and 3.
    private static byte[] XlsbWithFittedRows()
    {
        using var saved = new MemoryStream();
        new XlsbFileAdapter().Save(Build(), saved);
        var zip = new MemoryStream();
        zip.Write(saved.ToArray());
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.bin")!;
            byte[] sheet;
            using (var input = entry.Open())
            using (var buffer = new MemoryStream())
            {
                input.CopyTo(buffer);
                sheet = buffer.ToArray();
            }
            foreach (var record in XlsbRecordReader.ReadAll(sheet).Where(record => record.Type == XlsbRecordType.RowHdr))
            {
                MemoryMarshal.TryGetArray(record.Data, out var segment).Should().BeTrue();
                if (BitConverter.ToInt32(sheet, segment.Offset) is 1 or 2)
                    sheet[segment.Offset + 11] &= 0xDF;
            }
            entry.Delete();
            using var output = archive.CreateEntry("xl/worksheets/sheet1.bin").Open();
            output.Write(sheet);
        }
        return zip.ToArray();
    }

    [Fact]
    public void AnXlsb_KeepsFittedAndSetRowHeights_HiddenRowsAndTheDefault()
    {
        var sheet = new XlsbFileAdapter().Load(new MemoryStream(XlsbWithFittedRows())).Sheets[0];

        (sheet.RowHeights[2], sheet.RowHeights[3], sheet.RowHeights[4]).Should().Be((77, 24, 40));
        sheet.AutoFitRowHeights.Should().Contain([2u, 3u]).And.NotContain(4u);
        sheet.HiddenRows.Should().Equal(5u);
        sheet.DefaultRowHeight.Should().Be(20);
    }

    // The same in an .xlsx: a fitted row is ht without customHeight.
    private static byte[] XlsxWithFittedRows()
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(Build(), saved);
        var zip = new MemoryStream();
        zip.Write(saved.ToArray());
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            System.Xml.Linq.XDocument sheet;
            using (var input = entry.Open())
                sheet = System.Xml.Linq.XDocument.Load(input);
            var rows = sheet.Descendants().Where(e => e.Name.LocalName == "row" && (string?)e.Attribute("r") is "2" or "3").ToList();
            rows.Should().HaveCount(2);
            rows.ForEach(row => row.Attribute("customHeight")?.Remove());
            entry.Delete();
            using var output = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            sheet.Save(output);
        }
        return zip.ToArray();
    }

    [Fact]
    public void AnXlsx_KeepsAWrappedRowsFittedHeight()
    {
        var sheet = new XlsxFileAdapter().Load(new MemoryStream(XlsxWithFittedRows())).Sheets[0];

        (sheet.RowHeights[2], sheet.RowHeights[3]).Should().Be((77, 24));
        sheet.AutoFitRowHeights.Should().Contain([2u, 3u]);
    }

    [Theory]
    [InlineData("xlsx")]
    [InlineData("xlsb")]
    public void FittedRowHeights_SurviveASaveToXls(string from)
    {
        var loaded = from == "xlsx"
            ? new XlsxFileAdapter().Load(new MemoryStream(XlsxWithFittedRows()))
            : new XlsbFileAdapter().Load(new MemoryStream(XlsbWithFittedRows()));
        var sheet = RoundTrip(loaded, new LegacyXlsFileAdapter()).Sheets[0];

        (sheet.RowHeights[2], sheet.RowHeights[3], sheet.RowHeights[4]).Should().Be((77, 24, 40));
    }
}
