using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An indexed color is Excel's ColorIndex + 7: indexed 13 is ColorIndex 6 (yellow), and a custom
/// palette's rgbColor[13]. Cell formats read through ClosedXML used index + 1, so Excel's yellow
/// fill loaded (and saved) as teal, and a custom palette was read and written eight places off.
/// Checked in Excel over COM: on FreeX's saves of Excel-made files, with the default palette and
/// a custom one, the fonts, solid and pattern fills, every border side, rich text, conditional
/// formats, table styles and tab colors show the colors Excel showed in its own file.
/// </summary>
public sealed class IndexedColorsAsExcelShowsThemTests
{
    private static readonly CellColor Red = new(0xFF, 0x00, 0x00);
    private static readonly CellColor Yellow = new(0xFF, 0xFF, 0x00);
    private static readonly CellColor Blue = new(0x00, 0x00, 0xFF);
    private static readonly CellColor Green = new(0x00, 0x80, 0x00);
    private static readonly CellColor Salmon = new(0xFF, 0x80, 0x80);

    [Fact]
    public void DefaultPalette_IndexedColorsLoadAsExcelShowsThem_AndSurviveASave()
    {
        var workbook = Load(IndexedPackage(customPalette: null));
        AssertColors(workbook, Red, Yellow, Green, Salmon, Blue);

        var reopened = SaveAndLoad(workbook);
        AssertColors(reopened, Red, Yellow, Green, Salmon, Blue);
    }

    [Fact]
    public void CustomPalette_IsReadAtExcelsPositions_AndWrittenBackThere()
    {
        // Excel's custom palette: ColorIndex 3, 6, 10 and 22 changed, at rgbColor[10], [13], [17] and [29].
        var palette = DefaultPaletteArgb();
        palette[10] = "00C04020";
        palette[13] = "00204080";
        palette[17] = "00F0A000";
        palette[29] = "00806040";
        var workbook = Load(IndexedPackage(palette));

        workbook.IndexedColors.Colors[6].Should().Be(new CellColor(0x20, 0x40, 0x80));
        AssertColors(workbook, new CellColor(0xC0, 0x40, 0x20), new CellColor(0x20, 0x40, 0x80),
            new CellColor(0xF0, 0xA0, 0x00), new CellColor(0x80, 0x60, 0x40), Blue);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        var written = ReadPalette(saved.ToArray());
        written.Should().HaveCount(64);
        written[13].Should().Be("204080");
        written[17].Should().Be("F0A000");

        saved.Position = 0;
        var reopened = new XlsxFileAdapter().Load(saved);
        reopened.IndexedColors.Colors[6].Should().Be(new CellColor(0x20, 0x40, 0x80));

        AssertColors(reopened, new CellColor(0xC0, 0x40, 0x20), new CellColor(0x20, 0x40, 0x80),
            new CellColor(0xF0, 0xA0, 0x00), new CellColor(0x80, 0x60, 0x40), Blue);
    }

    [Fact]
    public void APaletteFreeXWrites_PutsColorIndexNAtPositionNPlus7()
    {
        var workbook = new Workbook("palette");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        workbook.IndexedColors.SetColor(6, new CellColor(0x20, 0x40, 0x80));
        workbook.IndexedColors.SetColor(10, new CellColor(0x11, 0x22, 0x33));

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);

        var written = ReadPalette(saved.ToArray());
        written.Should().HaveCount(64);
        written.Take(8).Should().Equal("000000", "FFFFFF", "FF0000", "00FF00", "0000FF", "FFFF00", "FF00FF", "00FFFF");
        written[8].Should().Be("000000", "ColorIndex 1");
        written[13].Should().Be("204080");
        written[17].Should().Be("112233");
        written[63].Should().Be("333333", "ColorIndex 56");
        saved.Position = 0;
        var reopened = new XlsxFileAdapter().Load(saved);
        reopened.IndexedColors.Colors[6].Should().Be(new CellColor(0x20, 0x40, 0x80));
        reopened.IndexedColors.Colors[10].Should().Be(new CellColor(0x11, 0x22, 0x33));
    }

    private static void AssertColors(Workbook workbook, CellColor font, CellColor fill, CellColor patternColor, CellColor patternFill, CellColor border)
    {
        var sheet = workbook.GetSheetAt(0);
        var a1 = workbook.GetStyle(sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.StyleId);
        a1.FontColor.Should().Be(font);
        a1.FillColor.Should().Be(fill);
        var a2 = workbook.GetStyle(sheet.GetCell(new CellAddress(sheet.Id, 2, 1))!.StyleId);
        a2.FillPatternColor.Should().Be(patternColor);
        a2.FillColor.Should().Be(patternFill);
        var a3 = workbook.GetStyle(sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.StyleId);
        a3.BorderTop.Color.Should().Be(border);
        sheet.TabColor.Should().Be(patternColor);
    }

    // A FreeX-made file whose styles are then written with indexed colors, as Excel writes them:
    // A1 font indexed 10 and fill 13, A2 a gray pattern in 17 on 29, A3 a top border in 12, the tab 17.
    private static byte[] IndexedPackage(string[]? customPalette)
    {
        var workbook = new Workbook("indexed");
        var sheet = workbook.AddSheet("S");
        var solid = workbook.RegisterStyle(new CellStyle { FontColor = new CellColor(0x01, 0x02, 0x03), FillColor = new CellColor(0x04, 0x05, 0x06) });
        var pattern = workbook.RegisterStyle(new CellStyle { FillPatternStyle = CellFillPatternStyle.MediumGray, FillPatternColor = new CellColor(0x07, 0x08, 0x09), FillColor = new CellColor(0x0A, 0x0B, 0x0C) });
        var bordered = workbook.RegisterStyle(new CellStyle { BorderTop = new CellBorder(BorderStyle.Thin, new CellColor(0x0D, 0x0E, 0x0F)) });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), WithStyle(Cell.FromValue(new TextValue("x")), solid));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), WithStyle(Cell.FromValue(new TextValue("p")), pattern));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), WithStyle(Cell.FromValue(new TextValue("b")), bordered));
        sheet.TabColor = new CellColor(0x10, 0x11, 0x12);
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);

        var rewrites = new Dictionary<string, string>
        {
            ["010203"] = "10", ["040506"] = "13", ["070809"] = "17", ["0A0B0C"] = "29", ["0D0E0F"] = "12", ["101112"] = "17",
        };
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(saved.ToArray()), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var reader = new StreamReader(entry.Open());
                var text = reader.ReadToEnd();
                if (entry.FullName is "xl/styles.xml" or "xl/worksheets/sheet1.xml")
                {
                    foreach (var (rgb, index) in rewrites)
                        text = Regex.Replace(text, $"rgb=\"FF{rgb}\"", $"indexed=\"{index}\"", RegexOptions.IgnoreCase);
                    if (customPalette is not null && entry.FullName == "xl/styles.xml")
                        text = AddPalette(text, customPalette);
                }

                using var writer = new StreamWriter(target.CreateEntry(entry.FullName).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }

        return output.ToArray();
    }

    private static Cell WithStyle(Cell cell, StyleId styleId)
    {
        cell.StyleId = styleId;
        return cell;
    }

    private static string AddPalette(string styles, string[] palette)
    {
        var prefix = Regex.Match(styles, "<(\\w+:)?styleSheet").Groups[1].Value;
        var colors = $"<{prefix}colors><{prefix}indexedColors>" +
            string.Concat(palette.Select(rgb => $"<{prefix}rgbColor rgb=\"{rgb}\"/>")) +
            $"</{prefix}indexedColors></{prefix}colors>";
        var dxfs = Regex.Match(styles, $"<{prefix}(dxfs|tableStyles|extLst)\\b");
        return dxfs.Success
            ? styles.Insert(dxfs.Index, colors)
            : styles.Replace($"</{prefix}styleSheet>", colors + $"</{prefix}styleSheet>");
    }

    private static string[] DefaultPaletteArgb() =>
    [
        "00000000", "00FFFFFF", "00FF0000", "0000FF00", "000000FF", "00FFFF00", "00FF00FF", "0000FFFF",
        "00000000", "00FFFFFF", "00FF0000", "0000FF00", "000000FF", "00FFFF00", "00FF00FF", "0000FFFF",
        "00800000", "00008000", "00000080", "00808000", "00800080", "00008080", "00C0C0C0", "00808080",
        "009999FF", "00993366", "00FFFFCC", "00CCFFFF", "00660066", "00FF8080", "000066CC", "00CCCCFF",
        "00000080", "00FF00FF", "00FFFF00", "0000FFFF", "00800080", "00800000", "00008080", "000000FF",
        "0000CCFF", "00CCFFFF", "00CCFFCC", "00FFFF99", "0099CCFF", "00FF99CC", "00CC99FF", "00FFCC99",
        "003366FF", "0033CCCC", "0099CC00", "00FFCC00", "00FF9900", "00FF6600", "00666699", "00969696",
        "00003366", "00339966", "00003300", "00333300", "00993300", "00993366", "00333399", "00333333",
    ];

    private static List<string> ReadPalette(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry("xl/styles.xml")!.Open());
        var styles = reader.ReadToEnd();
        var indexed = Regex.Match(styles, "<(\\w+:)?indexedColors>(.*?)</(\\w+:)?indexedColors>", RegexOptions.Singleline).Groups[2].Value;
        return Regex.Matches(indexed, "rgb=\"(\\w+)\"").Select(match => match.Groups[1].Value[^6..]).ToList();
    }

    private static Workbook Load(byte[] package) => new XlsxFileAdapter().Load(new MemoryStream(package));

    private static Workbook SaveAndLoad(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        return new XlsxFileAdapter().Load(saved);
    }
}
