using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An older FreeX saved a frozen pane with a zero split and the bottom-right pane active (after a
/// delete took every frozen column), which Excel refuses to open. Reopening such a file repairs
/// the pane, in the sheet view and in custom views, so saving it (edited or not) writes a pane
/// that names only the panes it makes. A valid zero split is left alone.
/// </summary>
public sealed class InconsistentFrozenPaneRepairTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void AFileSavedWithAZeroSplitAndTheBottomRightPaneActive_IsSavedAsExcelWritesIt(bool rowsFrozen, bool edit)
    {
        var broken = BrokenFile(rowsFrozen);
        var loaded = new XlsxFileAdapter().Load(new MemoryStream(broken));
        var sheet = loaded.GetSheet("Sheet1")!;
        (sheet.FrozenRows, sheet.FrozenCols).Should().Be(rowsFrozen ? (3u, 0u) : (0u, 2u));
        if (edit)
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(42));

        var saved = Save(loaded);
        var worksheet = Worksheet(saved);
        var expectedPane = rowsFrozen ? "bottomLeft" : "topRight";
        foreach (var view in worksheet.Descendants(S + "sheetView").Concat(worksheet.Descendants(S + "customSheetView")))
        {
            var pane = view.Element(S + "pane")!;
            ((string?)pane.Attribute(rowsFrozen ? "xSplit" : "ySplit")).Should().BeOneOf([null, "0"], $"a {view.Name.LocalName} freezes only one side");
            ((string?)pane.Attribute("activePane")).Should().BeOneOf([expectedPane, null], view.Name.LocalName);
            view.Elements(S + "selection").Select(selection => (string?)selection.Attribute("pane"))
                .Should().OnlyContain(name => name == null || name == expectedPane, $"a {view.Name.LocalName} keeps selections of its own panes only");
        }

        var reopened = new XlsxFileAdapter().Load(new MemoryStream(saved)).GetSheet("Sheet1")!;
        (reopened.FrozenRows, reopened.FrozenCols).Should().Be(rowsFrozen ? (3u, 0u) : (0u, 2u));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFrozenPaneThatFreezesNothing_IsDroppedWithItsPaneSelections(bool edit)
    {
        var loaded = new XlsxFileAdapter().Load(new MemoryStream(BrokenFile(rowsFrozen: true, bothSplitsZero: true)));
        var sheet = loaded.GetSheet("Sheet1")!;
        (sheet.FrozenRows, sheet.FrozenCols).Should().Be((0u, 0u));
        if (edit)
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(42));

        var worksheet = Worksheet(Save(loaded));
        foreach (var view in worksheet.Descendants(S + "sheetView").Concat(worksheet.Descendants(S + "customSheetView")))
        {
            view.Element(S + "pane").Should().BeNull(view.Name.LocalName);
            view.Elements(S + "selection").Select(selection => (string?)selection.Attribute("pane"))
                .Should().OnlyContain(name => name == null, $"a {view.Name.LocalName} with no pane has only the top-left pane");
        }
    }

    [Theory]
    [InlineData("0", "3", "A4", "bottomLeft")]
    [InlineData("2", "0", "C1", "topRight")]
    public void AValidFrozenPane_WithAZeroSplit_IsSavedUnchanged(string xSplit, string ySplit, string topLeftCell, string activePane)
    {
        // An earlier FreeX wrote xSplit="0" (or ySplit="0") for a freeze on one side only, and Excel opens it.
        var original = FileWithPane(xSplit, ySplit, topLeftCell, activePane, [activePane]);

        var resaved = Save(new XlsxFileAdapter().Load(new MemoryStream(original)));

        SheetBytes(resaved).Should().Equal(SheetBytes(original));
    }

    /// <summary>The file an older FreeX wrote: one side frozen, its zero split written, bottom-right active.</summary>
    private static byte[] BrokenFile(bool rowsFrozen, bool bothSplitsZero = false) =>
        FileWithPane(
            rowsFrozen || bothSplitsZero ? "0" : "2",
            rowsFrozen && !bothSplitsZero ? "3" : "0",
            rowsFrozen ? "A4" : "C1",
            "bottomRight",
            ["topRight", "bottomLeft", "bottomRight"]);

    /// <summary>A sheet (and one custom view) with this frozen pane and a selection in each of these panes.</summary>
    private static byte[] FileWithPane(string xSplit, string ySplit, string topLeftCell, string activePane, string[] selectionPanes)
    {
        var workbook = new Workbook("frozen");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 10; row++)
            for (uint col = 1; col <= 6; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * col));
        sheet.FrozenRows = ySplit == "0" ? 0u : uint.Parse(ySplit);
        sheet.FrozenCols = xSplit == "0" ? 0u : uint.Parse(xSplit);
        if (sheet.FrozenRows == 0 && sheet.FrozenCols == 0) sheet.FrozenRows = 3;
        new SaveCustomViewCommand("View").Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var file = Save(workbook);
        var output = new MemoryStream();
        output.Write(file);
        using (var archive = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using (var stream = entry.Open())
                document = XDocument.Load(stream);
            var views = document.Descendants(S + "sheetView").Concat(document.Descendants(S + "customSheetView")).ToList();
            views.Should().HaveCount(2);
            foreach (var view in views)
            {
                view.Elements(S + "pane").Remove();
                view.Elements(S + "selection").Remove();
                var pane = new XElement(S + "pane",
                    new XAttribute("xSplit", xSplit),
                    new XAttribute("ySplit", ySplit),
                    new XAttribute("topLeftCell", topLeftCell),
                    new XAttribute("activePane", activePane),
                    new XAttribute("state", "frozen"));
                var selections = selectionPanes
                    .Select(name => new XElement(S + "selection", new XAttribute("pane", name), new XAttribute("activeCell", "B2"), new XAttribute("sqref", "B2")));
                view.AddFirst(pane, selections);
            }

            entry.Delete();
            using var write = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            document.Save(write);
        }

        return output.ToArray();
    }

    private static byte[] SheetBytes(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static XElement Worksheet(byte[] file)
    {
        using var archive = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        return XDocument.Load(stream).Root!;
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
