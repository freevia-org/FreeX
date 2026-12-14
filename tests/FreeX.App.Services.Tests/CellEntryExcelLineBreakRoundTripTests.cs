using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.App.Presentation.FormulaBar;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class CellEntryExcelLineBreakRoundTripTests
{
    [Fact]
    public void AltEnterLineBreak_RemainsLfThroughCommitAndXlsxRoundTrip()
    {
        const string expectedText = "alpha\nbeta";
        var workbook = new Workbook("LineBreakRoundTrip");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var edit = ExcelTextEditorPlanner.InsertLineBreak("alphabeta", selectionStart: 5, selectionLength: 0);
        edit.Text.Should().Be(expectedText);

        var plan = CellEntryCommitPlanner.BuildSingle(
            edit.Text,
            address,
            useR1C1ReferenceStyle: false,
            workbook);
        plan.Success.Should().BeTrue();
        sheet.SetCell(address, plan.Edits.Single().NewCell);
        workbook.GetStyle(sheet.GetCell(1, 1)!.StyleId).WrapText.Should().BeTrue();

        var adapter = new XlsxFileAdapter();
        using var package = new MemoryStream();
        adapter.Save(workbook, package);
        var packageBytes = package.ToArray();

        using (var archive = new ZipArchive(new MemoryStream(packageBytes), ZipArchiveMode.Read))
        {
            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var sharedStrings = archive.GetEntry("xl/sharedStrings.xml");
            sharedStrings.Should().NotBeNull();

            using var xmlStream = sharedStrings!.Open();
            var document = XDocument.Load(xmlStream);
            document.Descendants(spreadsheet + "t")
                .Select(element => element.Value)
                .Should()
                .Contain(expectedText);
        }

        using var savedPackage = new MemoryStream(packageBytes);
        var reloaded = adapter.Load(savedPackage);
        reloaded.GetSheetAt(0).GetCell(1, 1)!.Value.Should().Be(new TextValue(expectedText));
        reloaded.GetStyle(reloaded.GetSheetAt(0).GetCell(1, 1)!.StyleId).WrapText.Should().BeTrue();
    }
}
