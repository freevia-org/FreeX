using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxPrintResolutionRoundTripTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string WorksheetPath = "xl/worksheets/sheet1.xml";

    [Theory]
    [InlineData(300, 300)]
    [InlineData(600, 300)]
    [InlineData(null, 300)]
    [InlineData(300, null)]
    public void EditingCellPreservesIndependentlyAuthoredPrintResolutions(int? horizontal, int? vertical)
    {
        var adapter = new XlsxFileAdapter();
        var workbook = new Workbook("Print resolution");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Before"));
        using var source = new MemoryStream();
        adapter.Save(workbook, source);
        source.Position = 0;
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry(WorksheetPath)!;
            XDocument xml;
            using (var input = entry.Open())
                xml = XDocument.Load(input);
            var setup = xml.Root!.Element(Ns + "pageSetup") ?? new XElement(Ns + "pageSetup");
            if (setup.Parent is null)
                xml.Root.Add(setup);
            setup.SetAttributeValue("horizontalDpi", horizontal);
            setup.SetAttributeValue("verticalDpi", vertical);
            entry.Delete();
            using var output = archive.CreateEntry(WorksheetPath).Open();
            xml.Save(output);
        }

        source.Position = 0;
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.GetSheetAt(0);
        loadedSheet.PrintQualityDpi.Should().Be(horizontal);
        loadedSheet.PrintQualityVerticalDpi.Should().Be(vertical);
        loadedSheet.SetCell(new CellAddress(loadedSheet.Id, 1, 1), new TextValue("After"));

        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        using (var input = archive.GetEntry(WorksheetPath)!.Open())
        {
            var setup = XDocument.Load(input).Root!.Element(Ns + "pageSetup")!;
            ((int?)setup.Attribute("horizontalDpi")).Should().Be(horizontal);
            ((int?)setup.Attribute("verticalDpi")).Should().Be(vertical);
        }

        saved.Position = 0;
        var reloaded = adapter.Load(saved).GetSheetAt(0);
        reloaded.PrintQualityDpi.Should().Be(horizontal);
        reloaded.PrintQualityVerticalDpi.Should().Be(vertical);
    }
}
