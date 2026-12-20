using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxRichRunAccountingUnderlineTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(false, false, "single")]
    [InlineData(true, false, "double")]
    [InlineData(false, true, "singleAccounting")]
    [InlineData(true, true, "doubleAccounting")]
    public void UnderlineVariantsSurviveFullSaveAndEditingLoadedRun(bool doubleLine, bool accounting, string expected)
    {
        var workbook = new Workbook("Underline variants");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Before"));
        sheet.RichTextRuns[address] = [new CellTextRun("Before", null, null, true, null, null, null, null,
            DoubleUnderline: doubleLine, AccountingUnderline: accounting ? true : null)];

        var adapter = new XlsxFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);
        ReadUnderline(first, "Before").Should().Be(expected);

        first.Position = 0;
        var loaded = adapter.Load(first);
        var loadedSheet = loaded.GetSheetAt(0);
        var loadedAddress = new CellAddress(loadedSheet.Id, 1, 1);
        var run = loadedSheet.RichTextRuns[loadedAddress].Should().ContainSingle().Subject;
        run.DoubleUnderline.Should().Be(doubleLine);
        (run.AccountingUnderline == true).Should().Be(accounting);

        loadedSheet.SetCell(loadedAddress, new TextValue("After"));
        loadedSheet.RichTextRuns[loadedAddress] = [run with { Text = "After" }];
        using var second = new MemoryStream();
        adapter.Save(loaded, second);
        ReadUnderline(second, "After").Should().Be(expected);

        second.Position = 0;
        var reloadedSheet = adapter.Load(second).GetSheetAt(0);
        var reloadedRun = reloadedSheet.RichTextRuns[new CellAddress(reloadedSheet.Id, 1, 1)][0];
        reloadedRun.DoubleUnderline.Should().Be(doubleLine);
        (reloadedRun.AccountingUnderline == true).Should().Be(accounting);
    }

    [Fact]
    public void ChangingOnlyAccountingVariantDoesNotRestoreSourceUnderlineOnSave()
    {
        var workbook = new Workbook("Underline edit");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Text"));
        sheet.RichTextRuns[address] = [new CellTextRun("Text", null, null, true, null, null, null, null,
            DoubleUnderline: true, AccountingUnderline: true)];

        var adapter = new XlsxFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);
        first.Position = 0;
        var loaded = adapter.Load(first);
        var loadedSheet = loaded.GetSheetAt(0);
        var loadedAddress = new CellAddress(loadedSheet.Id, 1, 1);
        var run = loadedSheet.RichTextRuns[loadedAddress][0];
        run.AccountingUnderline.Should().BeTrue();
        loadedSheet.RichTextRuns[loadedAddress] = [run with { AccountingUnderline = null }];

        using var second = new MemoryStream();
        adapter.Save(loaded, second);
        ReadUnderline(second, "Text").Should().Be("double", "save diagnostics are {0}", adapter.LastSaveDiagnostics);
    }

    [Fact]
    public void AccountingVariantSurvivesNativeJson()
    {
        var workbook = new Workbook("Underline JSON");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Text"));
        sheet.RichTextRuns[address] = [new CellTextRun("Text", null, null, true, null, null, null, null,
            DoubleUnderline: true, AccountingUnderline: true)];

        var adapter = new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loadedSheet = adapter.Load(stream).GetSheetAt(0);
        var run = loadedSheet.RichTextRuns[new CellAddress(loadedSheet.Id, 1, 1)][0];
        run.DoubleUnderline.Should().BeTrue();
        run.AccountingUnderline.Should().BeTrue();
    }

    private static string ReadUnderline(Stream stream, string text)
    {
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var path in new[] { "xl/worksheets/sheet1.xml", "xl/sharedStrings.xml" })
        {
            var entry = archive.GetEntry(path);
            if (entry is null)
                continue;
            using var input = entry.Open();
            var xml = XDocument.Load(input);
            var run = xml.Descendants(Ns + "r").SingleOrDefault(r => (string?)r.Element(Ns + "t") == text);
            if (run?.Element(Ns + "rPr")?.Element(Ns + "u") is { } underline)
                return (string?)underline.Attribute("val") ?? "single";
        }

        throw new InvalidDataException("Expected a formatted rich-text run.");
    }
}
