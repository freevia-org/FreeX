using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

// Excel's Group on columns B:C writes one <col min="2" max="3" outlineLevel="1"> at the sheet's
// default width, with no customWidth and nothing for column A. ClosedXML's Column() stamped its own
// default width with customWidth on the grouped columns and on column A, so the file reopened with
// custom-width columns Excel never had.
public sealed class GroupedColumnsDefaultWidthSaveTests
{
    [Fact]
    public void GroupedColumns_WithoutExplicitWidths_SaveOnlyTheOutlineRunAtDefaultWidth()
    {
        var wb = new Workbook("T");
        var sheet = wb.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Item"));
        sheet.ColOutlineLevels[2] = 1;
        sheet.ColOutlineLevels[3] = 1;

        using var ms = new MemoryStream();
        new XlsxFileAdapter().Save(wb, ms);

        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true))
        {
            var entry = archive.Entries.First(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal));
            using var stream = entry.Open();
            var cols = XDocument.Load(stream).Descendants().Where(e => e.Name.LocalName == "col").ToList();

            cols.Should().ContainSingle();
            var col = cols[0];
            ((string?)col.Attribute("min")).Should().Be("2");
            ((string?)col.Attribute("max")).Should().Be("3");
            ((string?)col.Attribute("outlineLevel")).Should().Be("1");
            col.Attribute("customWidth").Should().BeNull();
            col.Attribute("width").Should().NotBeNull();
        }

        ms.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(ms).Sheets[0];
        reloaded.ColumnWidths.Should().BeEmpty();
        reloaded.ColOutlineLevels.Should().ContainKey(2u).And.ContainKey(3u);
    }
}
