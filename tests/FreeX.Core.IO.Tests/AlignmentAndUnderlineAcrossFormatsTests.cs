using FluentAssertions;
using FreeX.Core.Model;
using ModelHorizontalAlignment = FreeX.Core.Model.HorizontalAlignment;
using ModelVerticalAlignment = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Alignments and underlines that every Excel format holds must survive a save in each of them.
/// Center across selection, fill and the accounting and double underlines became general and
/// single underline whenever a workbook went through .xls, from either side; checked in Excel.
/// </summary>
public sealed class AlignmentAndUnderlineAcrossFormatsTests
{
    public static TheoryData<string> Formats => new() { "xls", "xlsx", "xlsb", "freex" };

    private static IFileAdapter Adapter(string format) => format switch
    {
        "xls" => new LegacyXlsFileAdapter(),
        "xlsx" => new XlsxFileAdapter(),
        "xlsb" => new XlsbFileAdapter(),
        _ => new NativeJsonAdapter(),
    };

    private static readonly (string Text, Action<CellStyle> Set)[] Cells =
    [
        ("Across", style => style.HorizontalAlignment = ModelHorizontalAlignment.CenterAcrossSelection),
        ("Fill", style => style.HorizontalAlignment = ModelHorizontalAlignment.Fill),
        ("Justify", style => style.HorizontalAlignment = ModelHorizontalAlignment.Justify),
        ("Distributed", style => { style.HorizontalAlignment = ModelHorizontalAlignment.Distributed; style.IndentLevel = 1; }),
        ("Left 2", style => { style.HorizontalAlignment = ModelHorizontalAlignment.Left; style.IndentLevel = 2; }),
        ("Right 1", style => { style.HorizontalAlignment = ModelHorizontalAlignment.Right; style.IndentLevel = 1; }),
        ("Vertical justify", style => style.VerticalAlignment = ModelVerticalAlignment.Justify),
        ("Vertical distributed", style => style.VerticalAlignment = ModelVerticalAlignment.Distributed),
        ("Single", style => style.Underline = true),
        ("Double", style => { style.Underline = true; style.DoubleUnderline = true; }),
        ("Single accounting", style => { style.Underline = true; style.AccountingUnderline = true; }),
        ("Double accounting", style => { style.Underline = true; style.DoubleUnderline = true; style.AccountingUnderline = true; }),
    ];

    private static Workbook Build()
    {
        var workbook = new Workbook("Formats");
        var sheet = workbook.AddSheet("Data");
        for (var i = 0; i < Cells.Length; i++)
        {
            var style = new CellStyle { FontName = "Arial" };
            Cells[i].Set(style);
            var cell = Cell.FromValue(new TextValue(Cells[i].Text));
            cell.StyleId = workbook.RegisterStyle(style);
            sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 1, 1), cell);
        }
        return workbook;
    }

    private static string Describe(Workbook workbook, uint row)
    {
        var sheet = workbook.Sheets[0];
        var style = workbook.GetStyle(sheet.GetCell(row, 1)!.StyleId);
        return $"{style.HorizontalAlignment} {style.VerticalAlignment} indent {style.IndentLevel} " +
               $"underline {style.Underline} double {style.DoubleUnderline} accounting {style.AccountingUnderline}";
    }

    private static Workbook RoundTrip(Workbook workbook, string format)
    {
        using var stream = new MemoryStream();
        Adapter(format).Save(workbook, stream);
        return Adapter(format).Load(new MemoryStream(stream.ToArray()));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void EachAlignmentAndUnderline_SurvivesASave(string format)
    {
        var workbook = Build();
        var loaded = RoundTrip(workbook, format);

        for (uint row = 1; row <= Cells.Length; row++)
            Describe(loaded, row).Should().Be(Describe(workbook, row), $"{Cells[row - 1].Text} saved as {format}");
    }

    [Theory]
    [InlineData("xls", "xlsx")]
    [InlineData("xlsx", "xls")]
    [InlineData("xls", "xlsb")]
    [InlineData("xlsb", "xls")]
    public void EachAlignmentAndUnderline_SurvivesAChangeOfFormat(string from, string to)
    {
        var workbook = Build();
        var loaded = RoundTrip(RoundTrip(workbook, from), to);

        for (uint row = 1; row <= Cells.Length; row++)
            Describe(loaded, row).Should().Be(Describe(workbook, row), $"{Cells[row - 1].Text} from {from} to {to}");
    }

    [Fact]
    public void AnAccountingUnderlineInARichTextRun_SurvivesAnXlsSave()
    {
        var workbook = new Workbook("Runs");
        var sheet = workbook.AddSheet("Data");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, Cell.FromValue(new TextValue("Plain Total")));
        sheet.RichTextRuns[address] =
        [
            new CellTextRun("Plain ", null, null, null, null, null, null, null),
            new CellTextRun("Total", null, null, true, null, null, null, null, DoubleUnderline: true, AccountingUnderline: true),
        ];

        var loaded = RoundTrip(workbook, "xls").Sheets[0];

        var run = loaded.RichTextRuns[new CellAddress(loaded.Id, 1, 1)][1];
        (run.Underline, run.DoubleUnderline, run.AccountingUnderline).Should().Be((true, true, true));
    }
}
