using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel does not re-evaluate an AutoFilter when it opens a file, so rows a filter hides must be
/// saved with hidden="1", as Excel saves them.
/// </summary>
public sealed class FilteredRowsSavedHiddenTests
{
    [Fact]
    public void ValueFilteredRows_AreSavedHidden_AndReloadAsFilterHidden()
    {
        var workbook = new Workbook("Filters");
        var sheet = workbook.AddSheet("Sheet1");
        string[] items = ["Item", "Pear", "Apple", "Pear", "Fig", "Pear"];
        for (uint row = 1; row <= 6; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(items[row - 1]));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A6", null);
        var range = GridRange.Parse("A1:A6", sheet.Id);
        new FilterCommand(sheet.Id, range, 0, ["Pear"]).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().BeEquivalentTo([3u, 5u]);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var reader = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
            var hiddenRows = XDocument.Load(reader).Descendants(ns + "row")
                .Where(row => (string?)row.Attribute("hidden") is "1" or "true")
                .Select(row => (uint)row.Attribute("r")!)
                .ToArray();
            hiddenRows.Should().BeEquivalentTo([3u, 5u]);
        }

        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream).GetSheet("Sheet1")!;
        loaded.FilterHiddenRows.Should().BeEquivalentTo([3u, 5u]);
        loaded.HiddenRows.Should().BeEmpty("filter-hidden rows reload as filter-owned, not manually hidden");
    }
}
