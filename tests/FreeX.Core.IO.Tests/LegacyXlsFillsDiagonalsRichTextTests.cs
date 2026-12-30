using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using ModelBorderStyle = FreeX.Core.Model.BorderStyle;
using ModelCellAddress = FreeX.Core.Model.CellAddress;
using CellStyle = FreeX.Core.Model.CellStyle;
using NPOIBorderStyle = NPOI.SS.UserModel.BorderStyle;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// What an .xls holds and FreeX misread, so an .xls saved as .xlsx (or shown) differed from
/// Excel. Checked in Excel over COM on Excel-made files, against Excel's own .xlsx of the same
/// workbook:
/// - A BIFF fill pattern is the OOXML patternType at the same position (2 is mediumGray, 17
///   gray125); NPOI's names led the mapping astray. A pattern is the foreground color over the
///   background color; FreeX took the foreground as the fill and dropped the pattern color.
/// - Diagonal borders were not read or written.
/// - Rich text runs were not read.
/// - A conditional format's solid fill is its background color, with no pattern; it was lost.
/// </summary>
public sealed class LegacyXlsFillsDiagonalsRichTextTests
{
    private static readonly CellColor Red = new(0xFF, 0x00, 0x00);
    private static readonly CellColor Yellow = new(0xFF, 0xFF, 0x00);
    private static readonly CellColor Green = new(0x00, 0x80, 0x00);
    private static readonly CellColor Salmon = new(0xFF, 0x80, 0x80);

    [Theory]
    [InlineData(FillPattern.FineDots, CellFillPatternStyle.MediumGray)]
    [InlineData(FillPattern.AltBars, CellFillPatternStyle.DarkGray)]
    [InlineData(FillPattern.SparseDots, CellFillPatternStyle.LightGray)]
    [InlineData(FillPattern.ThickBackwardDiagonals, CellFillPatternStyle.DarkDown)]
    [InlineData(FillPattern.BigSpots, CellFillPatternStyle.DarkGrid)]
    [InlineData(FillPattern.Bricks, CellFillPatternStyle.DarkTrellis)]
    [InlineData(FillPattern.Diamonds, CellFillPatternStyle.LightTrellis)]
    [InlineData(FillPattern.LessDots, CellFillPatternStyle.Gray125)]
    [InlineData(FillPattern.LeastDots, CellFillPatternStyle.Gray0625)]
    public void PatternFill_LoadsAsExcelShowsIt_AndIsWrittenBack(FillPattern biff, CellFillPatternStyle expected)
    {
        var source = new HSSFWorkbook();
        var sheet = source.CreateSheet("S");
        var style = source.CreateCellStyle();
        style.FillPattern = biff;
        style.FillForegroundColor = 17; // green: the pattern
        style.FillBackgroundColor = 29; // salmon: the cell
        var cell = sheet.CreateRow(0).CreateCell(0);
        cell.SetCellValue("p");
        cell.CellStyle = style;

        var loaded = Load(source).Style(1, 1);
        loaded.FillPatternStyle.Should().Be(expected);
        loaded.FillPatternColor.Should().Be(Green);
        loaded.FillColor.Should().Be(Salmon);

        var written = SaveFresh(loaded);
        written.FillPattern.Should().Be(biff);
    }

    [Fact]
    public void SolidFill_IsItsForegroundColor()
    {
        var source = new HSSFWorkbook();
        var style = source.CreateCellStyle();
        style.FillPattern = FillPattern.SolidForeground;
        style.FillForegroundColor = 13;
        var cell = source.CreateSheet("S").CreateRow(0).CreateCell(0);
        cell.SetCellValue("s");
        cell.CellStyle = style;

        var loaded = Load(source).Style(1, 1);
        loaded.FillPatternStyle.Should().Be(CellFillPatternStyle.Solid);
        loaded.FillColor.Should().Be(Yellow);
    }

    [Theory]
    [InlineData(BorderDiagonal.Backward, true, false)]
    [InlineData(BorderDiagonal.Forward, false, true)]
    [InlineData(BorderDiagonal.Both, true, true)]
    public void DiagonalBorders_AreReadAndWritten(BorderDiagonal biff, bool down, bool up)
    {
        var source = new HSSFWorkbook();
        var style = source.CreateCellStyle();
        style.BorderDiagonal = biff;
        style.BorderDiagonalLineStyle = NPOIBorderStyle.Thin;
        style.BorderDiagonalColor = 10;
        var cell = source.CreateSheet("S").CreateRow(0).CreateCell(0);
        cell.SetCellValue("d");
        cell.CellStyle = style;

        var loaded = Load(source).Style(1, 1);
        var expectedLine = new CellBorder(ModelBorderStyle.Thin, Red);
        (loaded.BorderDiagonalDown == expectedLine).Should().Be(down);
        (loaded.BorderDiagonalUp == expectedLine).Should().Be(up);

        var written = SaveFresh(loaded);
        written.BorderDiagonal.Should().Be(biff);
        written.BorderDiagonalLineStyle.Should().Be(NPOIBorderStyle.Thin);
    }

    [Fact]
    public void RichTextRuns_AreRead()
    {
        var source = new HSSFWorkbook();
        var redFont = source.CreateFont();
        redFont.Color = 10;
        redFont.IsBold = true;
        var rich = new HSSFRichTextString("abc");
        rich.ApplyFont(1, 2, redFont);
        source.CreateSheet("S").CreateRow(0).CreateCell(0).SetCellValue(rich);

        var workbook = new LegacyXlsFileAdapter().Load(Save(source));
        var sheet = workbook.GetSheetAt(0);

        sheet.RichTextRuns.Should().ContainKey(new ModelCellAddress(sheet.Id, 1, 1));
        var runs = sheet.RichTextRuns[new ModelCellAddress(sheet.Id, 1, 1)];
        string.Concat(runs.Select(run => run.Text)).Should().Be("abc");
        var b = runs.Single(run => run.Text == "b");
        b.Bold.Should().BeTrue();
        b.FontColor.Should().Be(CellRunColor.FromRgb(Red));
        runs.First().Text.Should().Be("a");
        runs.First().FontColor.Should().BeNull("text before the first run keeps the cell's font");
    }

    [Fact]
    public void ConditionalFormatSolidFill_IsItsBackgroundColor()
    {
        var source = new HSSFWorkbook();
        var sheet = source.CreateSheet("S");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(9);
        var rule = sheet.SheetConditionalFormatting.CreateConditionalFormattingRule(ComparisonOperator.GreaterThan, "0");
        var pattern = rule.CreatePatternFormatting();
        // As Excel writes a rule's solid fill: no pattern, an automatic foreground, the color as background.
        pattern.FillForegroundColor = 64;
        pattern.FillBackgroundColor = 13;
        sheet.SheetConditionalFormatting.AddConditionalFormatting([new CellRangeAddress(0, 0, 0, 0)], rule);

        var workbook = new LegacyXlsFileAdapter().Load(Save(source));

        var format = workbook.GetSheetAt(0).ConditionalFormats.Should().ContainSingle().Subject;
        format.FormatIfTrue!.FillColor.Should().Be(Yellow);
        format.FormatIfTrue.FillPatternColor.Should().BeNull();
    }

    private static MemoryStream Save(HSSFWorkbook source)
    {
        var stream = new MemoryStream();
        source.Write(stream);
        stream.Position = 0;
        return stream;
    }

    private static (Workbook Workbook, Func<uint, uint, CellStyle> Style) LoadWithStyle(HSSFWorkbook source)
    {
        var workbook = new LegacyXlsFileAdapter().Load(Save(source));
        var sheet = workbook.GetSheetAt(0);
        return (workbook, (row, col) => workbook.GetStyle(sheet.GetCell(new ModelCellAddress(sheet.Id, row, col))!.StyleId));
    }

    private static Loaded Load(HSSFWorkbook source)
    {
        var (workbook, style) = LoadWithStyle(source);
        return new Loaded(workbook, style);
    }

    private sealed record Loaded(Workbook Workbook, Func<uint, uint, CellStyle> Style);

    // A FreeX-made .xls (no source file to copy from) with one cell in the given style.
    private static ICellStyle SaveFresh(CellStyle style)
    {
        var workbook = new Workbook("fresh");
        var sheet = workbook.AddSheet("S");
        var cell = Cell.FromValue(new TextValue("x"));
        cell.StyleId = workbook.RegisterStyle(style);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), cell);
        using var saved = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        var reopened = new HSSFWorkbook(saved);
        return reopened.GetSheetAt(0).GetRow(0).GetCell(0).CellStyle;
    }
}
