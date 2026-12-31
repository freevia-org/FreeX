using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A link to another workbook is kept relative to the workbook's own file (Src.xlsx, sub/Deep.xlsx).
/// Saved to another folder, FreeX wrote it unchanged, so the copy pointed at a file next to it that
/// is not there. Excel's Save As rewrites the path for the new folder: relative below it, from the
/// drive's root on the same drive, and in full otherwise.
/// </summary>
public sealed class ExternalLinkSaveAsFolderTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace PackageRels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "freex-links");
    private static readonly string FolderA = Path.Combine(Root, "a");

    [Fact]
    public void ARelativeLink_IsRewrittenForTheFolderSavedTo_InAnXlsx()
    {
        var workbook = LoadXlsx(LinkedXlsx());
        workbook.ExternalLinkBasePath = Path.Combine(FolderA, "Host.xlsx");
        workbook.ExternalLinkSavePath = Path.Combine(Root, "b", "Host.xlsx");

        var targets = LinkTargets(SaveXlsx(workbook));

        targets.Should().Equal(ExternalLinkPathRebase.XlsxTarget(Path.Combine(FolderA, "Src.xlsx"), Path.Combine(Root, "b")),
            ExternalLinkPathRebase.XlsxTarget(Path.Combine(FolderA, "sub", "Deep.xlsx"), Path.Combine(Root, "b")));
        targets.Should().OnlyContain(target => target.Contains("/a/", StringComparison.Ordinal) || target.Contains(@"\a\", StringComparison.Ordinal));
    }

    [Fact]
    public void ARelativeLink_IsRewritten_WhenNothingElseChanged()
    {
        var bytes = SaveXlsx(LoadXlsx(LinkedXlsx()));
        var workbook = LoadXlsx(bytes);
        workbook.ExternalLinkBasePath = Path.Combine(FolderA, "Host.xlsx");
        workbook.ExternalLinkSavePath = Path.Combine(FolderA, "sub", "Host.xlsx");

        LinkTargets(SaveXlsx(workbook)).Should().Equal(
            ExternalLinkPathRebase.XlsxTarget(Path.Combine(FolderA, "Src.xlsx"), Path.Combine(FolderA, "sub")),
            "Deep.xlsx");
    }

    [Fact]
    public void TheLinks_StayAsTheyAre_InTheSameFolder_OrWithoutPaths()
    {
        var same = LoadXlsx(LinkedXlsx());
        same.ExternalLinkBasePath = Path.Combine(FolderA, "Host.xlsx");
        same.ExternalLinkSavePath = Path.Combine(FolderA, "Copy.xlsx");
        LinkTargets(SaveXlsx(same)).Should().Equal("Src.xlsx", "sub/Deep.xlsx");

        LinkTargets(SaveXlsx(LoadXlsx(LinkedXlsx()))).Should().Equal("Src.xlsx", "sub/Deep.xlsx");
    }

    [Fact]
    public void ARelativeLink_IsRewrittenForTheFolderSavedTo_InAnXls()
    {
        var xls = SaveXls(LoadXlsx(LinkedXlsx()));
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(xls));
        workbook.ExternalLinks.Select(link => link.TargetUri).Should().Equal("Src.xlsx", @"sub\Deep.xlsx");
        workbook.ExternalLinkBasePath = Path.Combine(FolderA, "Host.xls");
        workbook.ExternalLinkSavePath = Path.Combine(FolderA, "sub", "Host.xls");

        var loaded = new LegacyXlsFileAdapter().Load(new MemoryStream(SaveXls(workbook)));

        var targets = loaded.ExternalLinks.Select(link => link.TargetUri).ToList();
        targets[1].Should().Be("Deep.xlsx");
        targets[0].Should().EndWith("Src.xlsx").And.NotBe("Src.xlsx");
        loaded.Sheets[0].GetCell(new CellAddress(loaded.Sheets[0].Id, 2, 1))!.FormulaText.Should().Be("[Deep.xlsx]Sheet1!$A$1+1");
    }

    [Fact]
    public void ALinkFromAnXls_IsRewrittenInAnXlsx_AndAnXlsb()
    {
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(SaveXls(LoadXlsx(LinkedXlsx()))));
        workbook.ExternalLinkBasePath = Path.Combine(FolderA, "Host.xls");
        workbook.ExternalLinkSavePath = Path.Combine(FolderA, "sub", "Host.xlsx");

        LinkTargets(SaveXlsx(workbook))[1].Should().Be("Deep.xlsx");

        using var xlsb = new MemoryStream();
        var result = new XlsbFileAdapter().SaveWithWarnings(workbook, xlsb);
        result.Warnings.Should().BeEmpty();
        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(xlsb.ToArray()));
        reloaded.ExternalLinks.Select(link => link.TargetUri).Should().Contain(target => target != null && target.EndsWith("Deep.xlsx", StringComparison.Ordinal) && !target.Contains("sub", StringComparison.Ordinal));
    }

    [Fact]
    public void ALinkFromAnXls_KeepsItsFormula_InAnXlsb()
    {
        // An .xls reads a link whose names need no quotes back bare: [Src.xlsx]Sheet1!$A$1. The
        // .xlsx written on the way to the .xlsb kept that text instead of the link's number, and the
        // .xlsb kept only the formula's value.
        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(SaveXls(LoadXlsx(LinkedXlsx()))));
        workbook.Sheets[0].GetCell(new CellAddress(workbook.Sheets[0].Id, 1, 1))!.FormulaText.Should().Be("[Src.xlsx]Sheet1!$A$1+1");

        using var xlsb = new MemoryStream();
        var result = new XlsbFileAdapter().SaveWithWarnings(workbook, xlsb);
        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(xlsb.ToArray()));

        result.Warnings.Should().BeEmpty();
        reloaded.Sheets[0].GetCell(new CellAddress(reloaded.Sheets[0].Id, 1, 1))!.FormulaText.Should().Be("[1]Sheet1!$A$1+1");
        var formulas = XDocument.Load(new ZipArchive(new MemoryStream(SaveXlsx(workbook))).GetEntry("xl/worksheets/sheet1.xml")!.Open())
            .Descendants(Main + "f").Select(f => f.Value);
        formulas.Should().Equal("'[1]Sheet1'!$A$1+1", "'[2]Sheet1'!$A$1+1");
    }

    [Theory]
    [InlineData("[Data.xlsx]Sheet1!A1", true)]
    [InlineData("Table1[Column]", false)]
    [InlineData("\"[Data.xlsx]Sheet1!A1\"", false)]
    [InlineData("[1]Sheet1!A1", false)]
    public void ABareLinkedReference_IsNumbered_OnlyWhereItIsOne(string formula, bool numbered)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), formula);

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        var written = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(Main + "f").Single().Value;

        if (numbered)
            written.Should().Be("'[1]Sheet1'!A1");
        else
            written.Should().Be(formula);
    }

    [Fact]
    public void ThePath_IsWrittenAsExcelWritesIt()
    {
        var to = Path.Combine(Root, "b");
        ExternalLinkPathRebase.XlsxTarget(Path.Combine(to, "sub", "My Data.xlsx"), to).Should().Be("sub/My%20Data.xlsx");
        ExternalLinkPathRebase.ResolveRelative("sub/Deep.xlsx", FolderA).Should().Be(Path.Combine(FolderA, "sub", "Deep.xlsx"));
        ExternalLinkPathRebase.ResolveRelative(@"sub\Deep.xlsx", FolderA).Should().Be(Path.Combine(FolderA, "sub", "Deep.xlsx"));
        ExternalLinkPathRebase.ResolveRelative("../Src.xlsx", FolderA).Should().Be(Path.Combine(Root, "Src.xlsx"));
        ExternalLinkPathRebase.ResolveRelative("file:///C:\\Data\\Src.xlsx", FolderA).Should().BeNull();
        ExternalLinkPathRebase.ResolveRelative(@"C:\Data\Src.xlsx", FolderA).Should().BeNull();
        ExternalLinkPathRebase.ResolveRelative("https://example.com/Src.xlsx", FolderA).Should().BeNull();
        ExternalLinkPathRebase.ResolveRelative(@"\\server\share\Src.xlsx", FolderA).Should().BeNull();
        if (OperatingSystem.IsWindows())
        {
            ExternalLinkPathRebase.XlsxTarget(@"C:\Users\me\a\Src.xlsx", @"C:\Users\me\b").Should().Be("/Users/me/a/Src.xlsx");
            ExternalLinkPathRebase.XlsxTarget(@"D:\Data\My Src.xlsx", @"C:\Users\me\b").Should().Be(@"file:///D:\Data\My%20Src.xlsx");
        }
        else
        {
            ExternalLinkPathRebase.XlsxTarget("/home/me/a/Src.xlsx", "/home/me/b").Should().Be("file:///home/me/a/Src.xlsx");
        }
    }

    // A host whose A1 and A2 use Src.xlsx and sub/Deep.xlsx, with the relative paths Excel writes.
    private static byte[] LinkedXlsx()
    {
        var workbook = new Workbook("Host");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), "'[Src.xlsx]Sheet1'!$A$1+1");
        sheet.SetFormula(new CellAddress(sheet.Id, 2, 1), "'[sub/Deep.xlsx]Sheet1'!$A$1+1");
        return SaveXlsx(workbook);
    }

    private static Workbook LoadXlsx(byte[] bytes) => new XlsxFileAdapter().Load(new MemoryStream(bytes));

    private static byte[] SaveXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] SaveXls(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    // The target of the relationship each link part's externalBook names, in part order.
    private static List<string> LinkTargets(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package));
        return archive.Entries
            .Where(entry => entry.FullName.StartsWith("xl/externalLinks/externalLink", StringComparison.Ordinal))
            .OrderBy(entry => entry.FullName, StringComparer.Ordinal)
            .Select(entry =>
            {
                var id = (string)XDocument.Load(entry.Open()).Root!.Element(Main + "externalBook")!.Attribute(Rel + "id")!;
                var rels = XDocument.Load(archive.GetEntry("xl/externalLinks/_rels/" + entry.Name + ".rels")!.Open());
                return (string)rels.Root!.Elements(PackageRels + "Relationship").Single(r => (string)r.Attribute("Id")! == id).Attribute("Target")!;
            })
            .ToList();
    }
}
