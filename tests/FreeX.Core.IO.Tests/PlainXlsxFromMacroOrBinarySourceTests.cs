using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An .xlsm without macros, an .xlsb (kept as an .xlsm package) or a template, saved as .xlsx
/// without an edit (or with only cell values changed) took a fast path that replayed the source
/// package, macroEnabled or template workbook type and all. Excel refuses such an .xlsx: "the
/// file format or file extension is not valid". Checked in Excel over COM on files Excel made.
/// </summary>
public sealed class PlainXlsxFromMacroOrBinarySourceTests
{
    private const string PlainType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

    public static TheoryData<string> Sources => new() { "xlsm", "xlsb", "xltx" };

    [Theory]
    [MemberData(nameof(Sources))]
    public void UnchangedSave_AsXlsx_GivesThePlainWorkbookType(string format)
    {
        var workbook = LoadFrom(format);
        var xlsx = new XlsxFileAdapter();

        using var saved = new MemoryStream();
        xlsx.Save(workbook, saved);

        xlsx.LastSaveDiagnostics.Path.Should().Be(XlsxSavePath.SourceCopy);
        WorkbookContentType(saved).Should().Be(PlainType);
        var reloaded = Reload(saved);
        reloaded.GetSheetAt(0).GetCell(new CellAddress(reloaded.GetSheetAt(0).Id, 1, 1))!.Value.Should().Be(new NumberValue(7));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    [InlineData("xlsx")]
    public void UnchangedSave_ToAWriteOnlyStream_StillWorks(string format)
    {
        var workbook = LoadFrom(format);
        using var saved = new MemoryStream();

        new XlsxFileAdapter().Save(workbook, new WriteOnlyStream(saved));

        saved.Position = 0;
        WorkbookContentType(saved).Should().Be(PlainType);
    }

    private sealed class WriteOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void ValueEditSave_AsXlsx_GivesThePlainWorkbookType(string format)
    {
        var workbook = LoadFrom(format);
        var sheet = workbook.GetSheetAt(0);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(8));
        var xlsx = new XlsxFileAdapter();

        using var saved = new MemoryStream();
        xlsx.Save(workbook, saved);

        WorkbookContentType(saved).Should().Be(PlainType);
        var reloaded = Reload(saved);
        reloaded.GetSheetAt(0).GetCell(new CellAddress(reloaded.GetSheetAt(0).Id, 1, 1))!.Value.Should().Be(new NumberValue(8));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void TemplateOrMacroSourceSavedTwice_AsXlsx_StaysPlain(string format)
    {
        var workbook = LoadFrom(format);
        workbook.GetSheetAt(0).Name = "Renamed";
        var xlsx = new XlsxFileAdapter();
        using var first = new MemoryStream();
        xlsx.Save(workbook, first);

        using var second = new MemoryStream();
        xlsx.Save(workbook, second);

        WorkbookContentType(first).Should().Be(PlainType);
        WorkbookContentType(second).Should().Be(PlainType);
    }

    [Fact]
    public void SaveAsXlsm_StillGivesTheMacroEnabledType()
    {
        var workbook = LoadFrom("xlsm");

        using var saved = new MemoryStream();
        new XlsmFileAdapter().Save(workbook, saved);

        WorkbookContentType(saved).Should().Be("application/vnd.ms-excel.sheet.macroEnabled.main+xml");
    }

    private static Workbook LoadFrom(string format)
    {
        var workbook = new Workbook("source");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(7));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("text"));

        IFileAdapter adapter = format switch
        {
            "xlsm" => new XlsmFileAdapter(),
            "xlsb" => new XlsbFileAdapter(),
            "xlsx" => new XlsxFileAdapter(),
            _ => new XltxFileAdapter(),
        };
        using var source = new MemoryStream();
        adapter.Save(workbook, source);
        source.Position = 0;
        return adapter.Load(source);
    }

    private static Workbook Reload(MemoryStream saved)
    {
        saved.Position = 0;
        return new XlsxFileAdapter().Load(new MemoryStream(saved.ToArray()));
    }

    // The workbook part's override, or the xml default when it has none.
    private static string? WorkbookContentType(MemoryStream package)
    {
        using var archive = new ZipArchive(new MemoryStream(package.ToArray()), ZipArchiveMode.Read);
        var contentTypes = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("[Content_Types].xml")!);
        var types = contentTypes.Root!.Elements().ToList();
        return types
            .FirstOrDefault(element => string.Equals((string?)element.Attribute("PartName"), "/xl/workbook.xml", StringComparison.OrdinalIgnoreCase))
            ?.Attribute("ContentType")?.Value
            ?? types.FirstOrDefault(element => string.Equals((string?)element.Attribute("Extension"), "xml", StringComparison.OrdinalIgnoreCase))
                ?.Attribute("ContentType")?.Value;
    }
}
