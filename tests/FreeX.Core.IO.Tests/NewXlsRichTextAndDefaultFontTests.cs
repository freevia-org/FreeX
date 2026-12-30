using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A new .xls (FreeX's own, or an .xlsx saved as .xls) dropped a cell's rich text runs, and drew
/// every unformatted cell in NPOI's Arial 10 rather than the workbook's font. Checked in Excel
/// over COM on an Excel-made .xlsx with bold, red, Courier New 16, italic double-underlined and
/// superscript runs: FreeX's .xls now shows every character in the font Excel showed, and plain
/// cells and the Normal style in Aptos Narrow 11.
/// </summary>
public sealed class NewXlsRichTextAndDefaultFontTests
{
    [Fact]
    public void RichTextRuns_AreWritten_OverTheCellsFont()
    {
        var workbook = new Workbook("rich");
        var sheet = workbook.AddSheet("S");
        var address = new ModelCellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("plain bold red"));
        sheet.RichTextRuns[address] =
        [
            new CellTextRun("plain ", null, null, null, null, null, null, null),
            new CellTextRun("bold", true, null, null, null, null, null, null),
            new CellTextRun(" ", null, null, null, null, null, null, null),
            new CellTextRun("red", null, null, null, null, "Courier New", 16, CellRunColor.FromRgb(new CellColor(0xFF, 0, 0))),
        ];

        var hssf = SaveAndOpen(workbook);

        var rich = (HSSFRichTextString)hssf.GetSheetAt(0).GetRow(0).GetCell(0).RichStringCellValue;
        rich.String.Should().Be("plain bold red");
        var bold = FontAt(hssf, rich, 6);
        bold.IsBold.Should().BeTrue();
        var red = FontAt(hssf, rich, 11);
        red.FontName.Should().Be("Courier New");
        red.FontHeightInPoints.Should().Be(16);
        red.IsBold.Should().BeFalse();
        hssf.GetCustomPalette().GetColor(red.Color).GetTriplet().Should().Equal((byte)255, (byte)0, (byte)0);
        FontAt(hssf, rich, 0).IsBold.Should().BeFalse();

        var reloaded = new LegacyXlsFileAdapter().Load(Save(workbook));
        var runs = reloaded.GetSheetAt(0).RichTextRuns[new ModelCellAddress(reloaded.GetSheetAt(0).Id, 1, 1)];
        string.Concat(runs.Select(run => run.Text)).Should().Be("plain bold red");
        runs.Single(run => run.Text == "bold").Bold.Should().BeTrue();
        runs.Single(run => run.Text == "red").FontColor.Should().Be(CellRunColor.FromRgb(new CellColor(0xFF, 0, 0)));
    }

    [Fact]
    public void ANewXls_UsesTheWorkbooksDefaultFont_ForUnformattedCells()
    {
        var workbook = new Workbook("font");
        var defaultStyle = workbook.GetStyle(StyleId.Default);
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("plain"));

        var hssf = SaveAndOpen(workbook);

        var font = hssf.GetFontAt(hssf.GetSheetAt(0).GetRow(0).GetCell(0).CellStyle.FontIndex);
        font.FontName.Should().Be(defaultStyle.ResolveEffectiveFontName(workbook.Theme));
        font.FontHeightInPoints.Should().Be(defaultStyle.FontSize);
        hssf.GetFontAt(0).FontName.Should().NotBe("Arial");
    }

    [Theory]
    [InlineData("kept")]
    [InlineData("cleared")]
    [InlineData("changed")]
    public void AnOpenedXls_SavesTheRunsTheModelHas(string edit)
    {
        var source = new HSSFWorkbook();
        var boldFont = source.CreateFont();
        boldFont.IsBold = true;
        var sourceText = new HSSFRichTextString("abc");
        sourceText.ApplyFont(1, 2, boldFont);
        source.CreateSheet("S").CreateRow(0).CreateCell(0).SetCellValue(sourceText);
        var opened = new MemoryStream();
        source.Write(opened);
        opened.Position = 0;
        var workbook = new LegacyXlsFileAdapter().Load(opened);
        var sheet = workbook.GetSheetAt(0);
        var address = new ModelCellAddress(sheet.Id, 1, 1);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 3, 3), new NumberValue(5)); // some edit, so the file is rewritten
        if (edit == "cleared")
            sheet.RichTextRuns.Remove(address);
        else if (edit == "changed")
            sheet.RichTextRuns[address] =
            [
                new CellTextRun("a", null, null, null, null, null, null, null),
                new CellTextRun("bc", null, true, null, null, null, null, null),
            ];

        var reloaded = new LegacyXlsFileAdapter().Load(Save(workbook));

        var reloadedSheet = reloaded.GetSheetAt(0);
        reloadedSheet.RichTextRuns.TryGetValue(new ModelCellAddress(reloadedSheet.Id, 1, 1), out var runs);
        switch (edit)
        {
            case "kept":
                runs!.Single(run => run.Text == "b").Bold.Should().BeTrue();
                break;
            case "cleared":
                runs.Should().BeNull("the formatting was cleared in FreeX");
                break;
            default:
                runs!.Single(run => run.Text == "bc").Italic.Should().BeTrue();
                runs.Should().NotContain(run => run.Bold == true);
                break;
        }
    }

    // Checked in Excel: 700 run fonts show as written, but text in a font past about the 1,024th
    // shows in the default font. Runs that would need more keep the cell's font, with a warning.
    [Fact]
    public void RunsPastTheFontLimit_KeepTheCellsFont_AndWarn()
    {
        var workbook = new Workbook("fonts");
        var sheet = workbook.AddSheet("S");
        for (var row = 1u; row <= 1100; row++)
        {
            var address = new ModelCellAddress(sheet.Id, row, 1);
            sheet.SetCell(address, new TextValue("ab"));
            sheet.RichTextRuns[address] =
            [
                new CellTextRun("a", null, null, null, null, null, null, null),
                new CellTextRun("b", null, null, null, null, "Arial", 6 + row / 4.0, null),
            ];
        }

        var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        stream.Position = 0;
        var hssf = new HSSFWorkbook(stream);

        hssf.NumberOfFonts.Should().BeLessThanOrEqualTo(1000);
        var early = (HSSFRichTextString)hssf.GetSheetAt(0).GetRow(9).GetCell(0).RichStringCellValue;
        FontAt(hssf, early, 1).FontHeightInPoints.Should().Be(6 + 10 / 4.0);
        hssf.GetSheetAt(0).GetRow(1099).GetCell(0).RichStringCellValue.NumFormattingRuns.Should().Be(0);
        result.Warnings.Should().ContainSingle(warning => warning.Contains("fonts", StringComparison.Ordinal));
    }

    private static IFont FontAt(HSSFWorkbook hssf, HSSFRichTextString rich, int index)
    {
        short fontIndex = 0;
        for (var run = 0; run < rich.NumFormattingRuns; run++)
        {
            if (rich.GetIndexOfFormattingRun(run) <= index)
                fontIndex = rich.GetFontOfFormattingRun(run);
        }

        return hssf.GetFontAt(fontIndex);
    }

    private static MemoryStream Save(Workbook workbook)
    {
        var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return stream;
    }

    private static HSSFWorkbook SaveAndOpen(Workbook workbook) => new(Save(workbook));
}
