using System.Text.Json.Nodes;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An Excel 5.0/95 workbook (BIFF5) opens with its formulas, names, formatting, rich text, hidden
/// sheets and notes: FreeX rewrites its records in the Excel 97-2003 layout before reading them.
/// Before, it opened as values only. The fixtures were made in Excel: Excel95Workbook.xls saved as
/// "Microsoft Excel 5.0/95 Workbook", and Excel95Workbook_SavedAs97.xls, the same file opened and
/// saved as "Excel 97-2003 Workbook" by Excel.
/// </summary>
public sealed class Excel95WorkbookTests
{
    [Fact]
    public void AnExcel95Workbook_OpensToTheSameWorkbookAsExcelsOwn97Copy()
    {
        var excel95 = Load("Excel95Workbook.xls");
        var excel97 = Load("Excel95Workbook_SavedAs97.xls");

        excel95.Warnings.Should().ContainSingle().Which.Should().StartWith("[excel-95]:");
        Native(excel95.Workbook).Should().Be(Native(excel97.Workbook));
    }

    [Fact]
    public void AnExcel95Workbook_KeepsItsFormulasNamesAndFormatting()
    {
        var workbook = Load("Excel95Workbook.xls").Workbook;
        var data = workbook.GetSheet("Data")!;

        Formula(data, "E3").Should().Be("'Other Sheet'!A1*2");
        Formula(data, "E4").Should().Be("SUM('Other Sheet':Hidden!A1:B2)");
        Formula(data, "E5").Should().Be("CHOOSE(2,\"a\",\"bb\",\"ccc\")&\"!\"");
        Formula(data, "E6").Should().Be("SUM({1,2;3,4})+INDEX({\"x\",\"y\"},1,2)&\"z\"");
        Formula(data, "E9").Should().Be("Hidden!$B$2+$B$2+B$3+$B4");
        Formula(data, "E10").Should().Be("AVERAGE(Prices)*COUNT(B:B)");
        Formula(data, "D6").Should().Be("SUM(Prices)*Rate+OtherA1");
        workbook.NamedRanges.Keys.Should().Contain(["Prices", "OtherA1"]);
        workbook.GetSheet("Hidden")!.IsHidden.Should().BeTrue();
        data.Comments.Values.Should().ContainSingle().Which.Should().Contain("A note");

        var header = workbook.GetStyle(Cell(data, "A1").StyleId);
        (header.FontName, header.Bold).Should().Be(("Courier New", true));
        workbook.GetStyle(Cell(data, "C2").StyleId).NumberFormat.Should().Be("\"$\"#,##0.00");
        Cell(data, "A11").Value.Should().Be(new TextValue("Müller straße café"));
    }

    [Fact]
    public void WhatTheConversionCannotKeep_IsNamedWhenTheWorkbookOpensAndWhenItIsSaved()
    {
        var result = Load("Excel95Objects.xls");

        result.Warnings.Should().ContainSingle().Which.Should()
            .Contain("embedded charts").And.Contain("chart sheets").And.Contain("AutoFilter")
            .And.Contain("drawing objects, pictures and controls");
        var data = result.Workbook.GetSheet("Data")!;
        Formula(data, "C2").Should().Be("SUM(B2:B6)");

        using var unchanged = new MemoryStream();
        var copy = new LegacyXlsFileAdapter().SaveWithWarnings(result.Workbook, unchanged);
        data.SetCell(new CellAddress(data.Id, 20, 1), new NumberValue(1));
        using var edited = new MemoryStream();
        var written = new LegacyXlsFileAdapter().SaveWithWarnings(result.Workbook, edited);

        foreach (var warnings in new[] { copy.Warnings, written.Warnings })
        {
            warnings.Should().Contain(warning => warning.StartsWith("[excel-95]:", StringComparison.Ordinal) &&
                                                 warning.Contains("saved without: embedded charts", StringComparison.Ordinal));
        }
        Formula(new LegacyXlsFileAdapter().Load(new MemoryStream(edited.ToArray())).GetSheet("Data")!, "C2").Should().Be("SUM(B2:B6)");
    }

    [Fact]
    public void AnExcel95Original_IsNotSavedOverWhenFreeXLeftSomethingOut()
    {
        var folder = Directory.CreateTempSubdirectory("freex-excel95-");
        try
        {
            var original = Path.Combine(folder.FullName, "Objects.xls");
            File.Copy(Fixture("Excel95Objects.xls"), original);
            var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(File.ReadAllBytes(original)));

            LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, original).Should()
                .Contain("\"Objects.xls\" is an Excel 5.0/95 workbook").And.Contain("embedded charts")
                .And.Contain("chart sheets").And.Contain("Use Save As");

            // Another file, new or in the Excel 97-2003 format, may be written.
            LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, Path.Combine(folder.FullName, "Copy.xls")).Should().BeNull();
            var excel97 = Path.Combine(folder.FullName, "Excel97.xls");
            File.Copy(Fixture("Excel95Workbook_SavedAs97.xls"), excel97);
            LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, excel97).Should().BeNull();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnExcel95Original_ThatFreeXReadWhole_MayBeSavedOver()
    {
        var workbook = Load("Excel95Workbook.xls").Workbook;

        LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, Fixture("Excel95Workbook.xls")).Should().BeNull();
    }

    [Fact]
    public void AnExcel97Workbook_IsNotConverted()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Excel95Workbook_SavedAs97.xls"));

        Biff5WorkbookConverter.TryConvert(bytes).Should().BeNull();
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(4096)]
    [InlineData(9000)]
    public void ACutOffExcel95File_IsRefusedAsDamaged_AsBefore(int length)
    {
        // A cut-off file makes NPOI's container reader throw IndexOutOfRangeException ("Block not
        // found"); the converter must pass it on to the reader that refuses a damaged file.
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Excel95Workbook.xls"))[..length];

        Biff5WorkbookConverter.TryConvert(bytes).Should().BeNull();
        var load = () => new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes));
        load.Should().Throw<InvalidDataException>();
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static XlsxLoadResult Load(string name) =>
        new LegacyXlsFileAdapter().LoadWithWarnings(
            new MemoryStream(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name))));

    // The workbook as FreeX's own format has it, less what Excel adds on a save (who last saved it).
    private static string Native(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, stream);
        var json = JsonNode.Parse(stream.ToArray())!.AsObject();
        json.Remove("FileSharing");
        return json.ToJsonString();
    }

    private static Cell Cell(Sheet sheet, string address)
    {
        var at = CellAddress.Parse(address, sheet.Id);
        return sheet.GetCell(at) ?? throw new InvalidOperationException($"No cell at {address}.");
    }

    private static string? Formula(Sheet sheet, string address) => Cell(sheet, address).FormulaText;
}
