using System.IO.Compression;
using System.Text;
using FluentAssertions;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel repairs a workbook whose calculation chain names a cell without a formula. After FreeX
/// worked out a spill again, the chain written for the model listed the spilled cells, which are
/// plain values in the file. Such a chain is left out; Excel rebuilds it.
/// </summary>
public sealed class CalcChainValidatorTests
{
    private const string Sheet =
        "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
        "<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A2\">B1:B2</f><v>1</v></c><c r=\"C1\"><f>1+1</f><v>2</v></c></row>" +
        "<row r=\"2\"><c r=\"A2\"><v>2</v></c><c r=\"C2\"><v>3</v></c></row></sheetData></worksheet>";

    [Theory]
    [InlineData("<c r=\"C1\" i=\"1\"/><c r=\"A1\" a=\"1\"/><c r=\"A2\"/>", true)]
    [InlineData("<c r=\"C1\" i=\"1\"/><c r=\"C2\"/>", false)]
    [InlineData("<c r=\"C1\" i=\"2\"/>", false)]
    public void AChainThatNamesACellWithoutAFormula_IsLeftOut(string entries, bool kept)
    {
        using var stream = new MemoryStream(Package(entries));

        XlsxCalcChainValidator.Validate(stream);

        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        (archive.GetEntry("xl/calcChain.xml") is not null).Should().Be(kept);
        Read(archive, "xl/_rels/workbook.xml.rels").Contains("calcChain", StringComparison.Ordinal).Should().Be(kept);
        Read(archive, "[Content_Types].xml").Contains("calcChain", StringComparison.Ordinal).Should().Be(kept);
    }

    private static string Read(ZipArchive archive, string path) =>
        new StreamReader(archive.GetEntry(path)!.Open()).ReadToEnd();

    private static byte[] Package(string calcChainEntries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }

            Add("[Content_Types].xml",
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
                "<Override PartName=\"/xl/calcChain.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml\"/></Types>");
            Add("xl/workbook.xml",
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                "<sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels",
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain\" Target=\"calcChain.xml\"/></Relationships>");
            Add("xl/worksheets/sheet1.xml", Sheet);
            Add("xl/calcChain.xml", "<calcChain xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" + calcChainEntries + "</calcChain>");
        }
        return stream.ToArray();
    }
}
