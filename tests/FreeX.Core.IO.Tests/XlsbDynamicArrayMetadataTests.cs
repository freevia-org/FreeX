using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel marks every dynamic-array formula, spilled or not, with the one XLDAPR entry
/// fDynamic="1" fCollapsed="0". FreeX added a second, collapsed entry for a formula whose result
/// was a single cell (a LAMBDA call, a #SPILL!-blocked SEQUENCE). Excel refused to open an .xlsb
/// whose cells point at any XLDAPR entry but the first, so editing and saving an Excel-made .xlsb
/// with such a formula gave a file Excel could not open.
/// </summary>
public sealed class XlsbDynamicArrayMetadataTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xda = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";

    private static Workbook SpilledAndBlockedArrays()
    {
        var workbook = new Workbook("Arrays");
        var sheet = workbook.AddSheet("Sheet1");
        var spilled = Cell.FromFormula("SEQUENCE(3)");
        spilled.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), spilled);
        var blocked = Cell.FromFormula("SEQUENCE(3)");
        blocked.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), blocked);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(5));
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        return workbook;
    }

    [Fact]
    public void XlsxSave_MarksSpilledAndSingleCellArraysWithExcelsOneEntry_AndBothStayDynamic()
    {
        var workbook = SpilledAndBlockedArrays();
        workbook.GetSheetAt(0).GetValue(1, 3).Should().BeOfType<ErrorValue>("C2 blocks the spill");

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var metadataReader = new StreamReader(archive.GetEntry("xl/metadata.xml")!.Open());
            var metadata = XDocument.Parse(metadataReader.ReadToEnd());
            var properties = metadata.Descendants(Xda + "dynamicArrayProperties").ToList();
            properties.Should().ContainSingle();
            properties[0].Attribute("fCollapsed")!.Value.Should().Be("0");
            metadata.Root!.Element(Main + "cellMetadata")!.Elements(Main + "bk").Should().ContainSingle();

            using var sheetReader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var cells = XDocument.Parse(sheetReader.ReadToEnd()).Descendants(Main + "c")
                .ToDictionary(cell => (string)cell.Attribute("r")!, cell => (string?)cell.Attribute("cm"));
            cells["A1"].Should().Be("1");
            cells["C1"].Should().Be("1");
        }

        stream.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(stream);
        var sheet = reloaded.GetSheetAt(0);
        sheet.GetCell(1, 3)!.LegacyArrayRows.Should().Be(0u, "the blocked formula is still a dynamic array");
        sheet.ClearCell(new CellAddress(sheet.Id, 2, 3));
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(reloaded);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(3), "it spills once C2 is cleared");
    }

    [Fact]
    public void XlsbSave_PointsEveryArrayCellAtTheFirstXldaprEntry_AndBothStayDynamic()
    {
        var workbook = SpilledAndBlockedArrays();

        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var metadataStream = new MemoryStream();
            archive.GetEntry("xl/metadata.bin")!.Open().CopyTo(metadataStream);
            var metadata = XlsbCellMetadata.ToXml(metadataStream.ToArray())!;
            metadata.Descendants(Xda + "dynamicArrayProperties").Should().ContainSingle();
            metadata.Root!.Element(Main + "cellMetadata")!.Descendants(Main + "rc")
                .Select(rc => (string)rc.Attribute("v")!).Should().OnlyContain(v => v == "0");
        }

        stream.Position = 0;
        var reloaded = new XlsbFileAdapter().Load(stream);
        var sheet = reloaded.GetSheetAt(0);
        sheet.GetCell(1, 3)!.LegacyArrayRows.Should().Be(0u);
        sheet.ClearCell(new CellAddress(sheet.Id, 2, 3));
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(reloaded);
        sheet.GetValue(3, 3).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void AnXlsbWithVolatileDependencies_OpensWithoutAWarning_AndSavesBackToXlsb()
    {
        // Excel adds xl/volatileDependencies.bin when a workbook has NOW, RAND, OFFSET or the like.
        // Like calcChain.bin, it is a list Excel rebuilds on open; FreeX treated it as unknown
        // content and refused to save the workbook back to .xlsb.
        var workbook = new Workbook("Volatile");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(2));
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 2), "RAND()*A1");
        using var plain = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, plain);

        using var withVolatile = new MemoryStream();
        plain.Position = 0;
        plain.CopyTo(withVolatile);
        using (var archive = new ZipArchive(withVolatile, ZipArchiveMode.Update, leaveOpen: true))
        {
            using (var part = new BinaryWriter(archive.CreateEntry("xl/volatileDependencies.bin").Open()))
                part.Write(new byte[] { 0x00, 0x00 }); // FreeX drops the part unread, so its bytes do not matter.
            Rewrite(archive, "[Content_Types].xml", xml => xml.Replace("</Types>",
                "<Override PartName=\"/xl/volatileDependencies.bin\" ContentType=\"application/vnd.ms-excel.volatileDependencies\"/></Types>", StringComparison.Ordinal));
            Rewrite(archive, "xl/_rels/workbook.bin.rels", xml => xml.Replace("</Relationships>",
                "<Relationship Id=\"rIdVolatile\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/volatileDependencies\" Target=\"volatileDependencies.bin\"/></Relationships>", StringComparison.Ordinal));
        }

        withVolatile.Position = 0;
        var loaded = new XlsbFileAdapter().LoadWithWarnings(withVolatile);
        loaded.Warnings.Should().NotContain(warning => warning.Contains("[xlsb]", StringComparison.Ordinal));
        var loadedSheet = loaded.Workbook.GetSheetAt(0);
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 1, 1), new NumberValue(3));

        using var saved = new MemoryStream();
        new XlsbFileAdapter().Save(loaded.Workbook, saved);
        saved.Position = 0;
        var reloaded = new XlsbFileAdapter().Load(saved).GetSheetAt(0);
        reloaded.GetValue(1, 1).Should().Be(new NumberValue(3));
        reloaded.GetCell(1, 2)!.FormulaText.Should().Be("RAND()*A1");
    }

    private static void Rewrite(ZipArchive archive, string path, Func<string, string> change)
    {
        var entry = archive.GetEntry(path)!;
        string text;
        using (var reader = new StreamReader(entry.Open()))
            text = reader.ReadToEnd();
        entry.Delete();
        using var writer = new StreamWriter(archive.CreateEntry(path).Open());
        writer.Write(change(text));
    }

    [Fact]
    public void ToBinary_FoldsAnOlderFreeXSavesCollapsedEntryIntoTheFirst()
    {
        // The metadata.xml FreeX wrote before: a spilled entry, a collapsed one, and a cell entry for each.
        var metadata = XDocument.Parse(
            "<metadata xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:xda=\"http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray\">" +
            "<metadataTypes count=\"1\"><metadataType name=\"XLDAPR\" minSupportedVersion=\"120000\" cellMeta=\"1\"/></metadataTypes>" +
            "<futureMetadata name=\"XLDAPR\" count=\"2\">" +
            "<bk><extLst><ext uri=\"{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}\"><xda:dynamicArrayProperties fDynamic=\"1\" fCollapsed=\"0\"/></ext></extLst></bk>" +
            "<bk><extLst><ext uri=\"{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}\"><xda:dynamicArrayProperties fDynamic=\"1\" fCollapsed=\"1\"/></ext></extLst></bk>" +
            "</futureMetadata>" +
            "<cellMetadata count=\"2\"><bk><rc t=\"1\" v=\"0\"/></bk><bk><rc t=\"1\" v=\"1\"/></bk></cellMetadata></metadata>");

        var binary = XlsbCellMetadata.ToBinary(metadata)!;

        var written = XlsbCellMetadata.ToXml(binary)!;
        var properties = written.Descendants(Xda + "dynamicArrayProperties").ToList();
        properties.Should().ContainSingle();
        properties[0].Attribute("fCollapsed")!.Value.Should().Be("0");
        written.Root!.Element(Main + "cellMetadata")!.Descendants(Main + "rc")
            .Select(rc => (string)rc.Attribute("v")!).Should().Equal("0", "0");
        XlsbCellMetadata.DynamicArrayIndexes(binary).Should().BeEquivalentTo([1, 2], "both cell entries still mark dynamic arrays");
    }
}
