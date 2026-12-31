using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// The .xlsb metadata part beyond dynamic arrays. Excel caches #SPILL!, #CONNECT! and the other
/// newer errors as #VALUE!, with value metadata pointing at a rich value that holds the real error;
/// a picture in a cell and a linked data type are rich values too. The reader kept only the
/// dynamic-array records, so a blocked spill read back as #VALUE!, and the writer warned that
/// pictures in cells were left out of a workbook that had none.
/// </summary>
public sealed class XlsbCellMetadataTests
{
    // The metadata.bin Excel 365 writes for a blocked SEQUENCE spill and an IMAGE call: a dynamic
    // array, and two rich values.
    private const string ExcelMetadata =
        "cc0200ce020402000000cf0218b0c06ad8c0d401000600000058004c004400410050005200cf0222b0c06a98c0d401000b00000058004c00" +
        "5200490043004800560041004c0055004500d00200d30214010000000600000058004c00440041005000520034002304020002008020008120" +
        "02010024003500d40200d3021e020000000b00000058004c005200490043004800560041004c005500450034002304010002008a27008b2708" +
        "00000000000000002400350034002304010002008a27008b2708000000000100000024003500d40200d102080100000001000000330c010000" +
        "000100000000000000d20200d102080200000000000000330c010000000200000000000000330c010000000200000001000000d20200cd0200";

    [Fact]
    public void ExcelsMetadata_IsReadAndWrittenWhole()
    {
        var bytes = Convert.FromHexString(ExcelMetadata);

        var xml = XlsbCellMetadata.ToXml(bytes);

        xml.Should().NotBeNull();
        var ns = xml!.Root!.Name.Namespace;
        xml.Root.Element(ns + "valueMetadata")!.Elements().Should().HaveCount(2);
        xml.Root.Element(ns + "cellMetadata")!.Elements().Should().HaveCount(1);
        XlsbCellMetadata.DynamicArrayIndexes(xml).Should().Equal(1);
        XlsbCellMetadata.ToBinary(xml).Should().Equal(bytes);
    }

    [Fact]
    public void MetadataOfAnotherType_IsNotConverted()
    {
        // XLRICHVALUE renamed XLRICHVALUX: a type this does not know.
        var bytes = Convert.FromHexString(ExcelMetadata.Replace(
            "58004c005200490043004800560041004c0055004500", "58004c005200490043004800560041004c0055005800", StringComparison.Ordinal));

        XlsbCellMetadata.ToXml(bytes).Should().BeNull();
    }

    [Theory]
    [InlineData("#SPILL!")]
    [InlineData("#CALC!")]
    public void ANewerError_ReadsBack_WithoutAWarning(string error)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "1/0+B1", Value = new ErrorValue(error) });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), Cell.FromValue(new ErrorValue(error)));

        using var stream = new MemoryStream();
        var saved = new XlsbFileAdapter().SaveWithWarnings(workbook, stream);
        var loaded = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(stream.ToArray()), false);

        saved.Warnings.Should().BeEmpty();
        loaded.Warnings.Should().BeEmpty();
        var readBack = loaded.Workbook.Sheets[0];
        readBack.GetCell(new CellAddress(readBack.Id, 1, 1))!.Value.Should().Be(new ErrorValue(error));
        readBack.GetCell(new CellAddress(readBack.Id, 1, 3))!.Value.Should().Be(new ErrorValue(error));
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        archive.GetEntry("xl/metadata.bin").Should().NotBeNull();
        archive.Entries.Should().Contain(entry => entry.FullName.StartsWith("xl/richData/", StringComparison.Ordinal));
    }
}
