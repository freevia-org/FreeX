using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxPhantomLeapDaySerialRoundTripTests
{
    [Theory]
    [InlineData(60d, false)]
    [InlineData(60.5d, false)]
    [InlineData(60d, true)]
    [InlineData(60.5d, true)]
    public void SaveAndLoad_DateFormattedSerial60_PreservesSerialAndNumberFormat(double serial, bool uses1904DateSystem)
    {
        var workbook = CreateWorkbook(uses1904DateSystem, out var sheet, out var styleId);
        sheet.SetCell(
            new CellAddress(sheet.Id, 1, 1),
            new Cell { Value = new DateTimeValue(serial), StyleId = styleId });

        using var stream = SaveAndReload(workbook, out var reloaded);

        reloaded.Uses1904DateSystem.Should().Be(uses1904DateSystem);
        var reloadedSheet = reloaded.GetSheetAt(0);
        reloadedSheet.GetValue(1, 1).Should().Be(new DateTimeValue(serial));
        var cell = reloadedSheet.GetCell(1, 1)!;
        reloaded.GetStyle(cell.StyleId).NumberFormat.Should().Be("yyyy-mm-dd hh:mm");
    }

    [Fact]
    public void SaveAndLoad_DateFormattedFormulaCacheOnSerial60_PreservesFormulaAndCachedSerial()
    {
        var workbook = CreateWorkbook(uses1904DateSystem: false, out var sheet, out var styleId);
        sheet.SetCell(
            new CellAddress(sheet.Id, 1, 1),
            new Cell { FormulaText = "60.5", Value = new DateTimeValue(60.5), StyleId = styleId });

        using var stream = SaveAndReload(workbook, out var reloaded);

        var cell = reloaded.GetSheetAt(0).GetCell(1, 1)!;
        cell.FormulaText.Should().Be("60.5");
        cell.Value.Should().Be(new DateTimeValue(60.5));
        reloaded.GetStyle(cell.StyleId).NumberFormat.Should().Be("yyyy-mm-dd hh:mm");
    }

    [Fact]
    public void Load_GeneralNumericValueInSerial60Band_RemainsANumber()
    {
        var workbook = CreateWorkbook(uses1904DateSystem: false, out var sheet, out _);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(60.5));

        using var stream = SaveAndReload(workbook, out var reloaded);

        reloaded.GetSheetAt(0).GetValue(1, 1).Should().Be(new NumberValue(60.5));
    }

    [Fact]
    public void Load_Serial60BandCellWithoutReference_KeepsItsValue()
    {
        // The cell reference attribute is optional in OOXML. A cell without one can't be matched
        // back to its original serial after the parser copy, so its value must not be shifted.
        var workbook = CreateWorkbook(uses1904DateSystem: false, out var sheet, out _);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(60.5));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(60.25));

        using var saved = SaveAndReload(workbook, out _);
        var bytes = RemoveCellReference(saved.ToArray(), "A1");

        using var source = new MemoryStream(bytes, writable: false);
        var reloaded = new XlsxFileAdapter().Load(source);

        reloaded.GetSheetAt(0).GetValue(1, 1).Should().Be(new NumberValue(60.5));
        reloaded.GetSheetAt(0).GetValue(2, 1).Should().Be(new NumberValue(60.25));
    }

    private static byte[] RemoveCellReference(byte[] package, string reference)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument document;
            using (var read = entry.Open())
                document = XDocument.Load(read);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            document.Descendants(ns + "c").Single(cell => (string?)cell.Attribute("r") == reference)
                .Attribute("r")!.Remove();
            entry.Delete();
            using var write = archive.CreateEntry("xl/worksheets/sheet1.xml").Open();
            document.Save(write);
        }

        return stream.ToArray();
    }

    private static Workbook CreateWorkbook(bool uses1904DateSystem, out Sheet sheet, out StyleId dateStyleId)
    {
        var workbook = new Workbook("PhantomLeapDayRoundTrip") { Uses1904DateSystem = uses1904DateSystem };
        sheet = workbook.AddSheet("Dates");
        dateStyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd hh:mm" });
        return workbook;
    }

    private static MemoryStream SaveAndReload(Workbook workbook, out Workbook reloaded)
    {
        var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        reloaded = adapter.Load(stream);
        stream.Position = 0;
        return stream;
    }
}
