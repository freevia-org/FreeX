using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A table column's dataDxfId points into styles.xml's &lt;dxfs&gt;. A save that rebuilds that list
/// for conditional formats used to keep the old index, which pointed past the end of the list, so
/// Excel repaired the table on open. The format must be carried and the index repointed.
/// </summary>
public sealed class StructuredTableDxfIdSaveTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void TableColumnDxf_SurvivesASaveThatRebuildsTheDxfList()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Name"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("x" + row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 3));
        }

        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "T",
            DisplayName = "T",
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            HasAutoFilter = true,
            HeaderRowCount = 1,
            Columns = { new StructuredTableColumnModel(1, "Name"), new StructuredTableColumnModel(2, "Value") }
        });
        foreach (var range in new[] { "B2:B4", "A2:A4" })
        {
            sheet.ConditionalFormats.Add(new ConditionalFormat
            {
                AppliesTo = GridRange.Parse(range, sheet.Id), RuleType = CfRuleType.CellValue,
                Operator = CfOperator.GreaterThan, Value1 = "5",
                FormatIfTrue = new CellStyle { Bold = true }, Priority = 1
            });
        }

        var adapter = new XlsxFileAdapter();
        using var first = new MemoryStream();
        adapter.Save(workbook, first);

        // As Excel writes it: the table's own format sits after the conditional-format dxfs.
        using (var archive = new ZipArchive(first, ZipArchiveMode.Update, leaveOpen: true))
        {
            var styles = Load(archive, "xl/styles.xml");
            var dxfs = styles.Root!.Element(Ns + "dxfs")!;
            var index = dxfs.Elements(Ns + "dxf").Count();
            dxfs.Add(new XElement(Ns + "dxf", new XElement(Ns + "numFmt", new XAttribute("numFmtId", "4"), new XAttribute("formatCode", "#,##0.00"))));
            dxfs.SetAttributeValue("count", (index + 1).ToString(CultureInfo.InvariantCulture));
            Replace(archive, "xl/styles.xml", styles);

            var tablePath = archive.Entries.First(e => e.FullName.StartsWith("xl/tables/", StringComparison.Ordinal)).FullName;
            var table = Load(archive, tablePath);
            table.Root!.Element(Ns + "tableColumns")!.Elements(Ns + "tableColumn").ElementAt(1)
                .SetAttributeValue("dataDxfId", index.ToString(CultureInfo.InvariantCulture));
            Replace(archive, tablePath, table);
        }

        first.Position = 0;
        var loaded = adapter.Load(first);
        using var second = new MemoryStream();
        adapter.Save(loaded, second);

        using var result = new ZipArchive(second, ZipArchiveMode.Read);
        var savedDxfs = Load(result, "xl/styles.xml").Root!.Element(Ns + "dxfs")!.Elements(Ns + "dxf").ToList();
        var savedTable = Load(result, result.Entries.First(e => e.FullName.StartsWith("xl/tables/", StringComparison.Ordinal)).FullName);
        var dataDxfId = savedTable.Root!.Element(Ns + "tableColumns")!.Elements(Ns + "tableColumn").ElementAt(1).Attribute("dataDxfId");

        dataDxfId.Should().NotBeNull();
        var id = int.Parse(dataDxfId!.Value, CultureInfo.InvariantCulture);
        id.Should().BeLessThan(savedDxfs.Count);
        var numFmt = savedDxfs[id].Element(Ns + "numFmt");
        numFmt.Should().NotBeNull();
        numFmt!.Attribute("formatCode")!.Value.Should().Be("#,##0.00");
    }

    private static XDocument Load(ZipArchive archive, string path)
    {
        using var stream = archive.GetEntry(path)!.Open();
        return XDocument.Load(stream);
    }

    private static void Replace(ZipArchive archive, string path, XDocument xml)
    {
        archive.GetEntry(path)!.Delete();
        using var stream = archive.CreateEntry(path).Open();
        xml.Save(stream);
    }
}
