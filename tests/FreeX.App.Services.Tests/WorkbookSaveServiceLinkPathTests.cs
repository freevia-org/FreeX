using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// A workbook opened from one folder and saved to another keeps its links to other workbooks
/// pointing at the same files, as Excel's Save As does, through every save after it: the links
/// stay relative to the opened file, and each save writes them for its own folder.
/// </summary>
public sealed class WorkbookSaveServiceLinkPathTests
{
    private static readonly XNamespace PackageRels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static TheoryData<string> Formats => new() { ".xlsx", ".xls", ".xlsb" };

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task SaveAs_ThenSaveTwice_KeepsTheLinksOnTheSameFiles(string format)
    {
        using var temp = new TestTemporaryDirectory();
        var (workbook, folder) = await OpenHost(temp, format);
        var copy = Path.Combine(folder, "sub", "Copy" + format);

        await Save(workbook, copy);
        await Save(workbook, copy);
        await Save(workbook, copy);

        Links(copy).Should().Equal(Path.Combine(folder, "Src.xlsx"), Path.Combine(folder, "sub", "Deep.xlsx"));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task SaveAs_ToTwoFolders_AndBack_KeepsTheLinksOnTheSameFiles(string format)
    {
        using var temp = new TestTemporaryDirectory();
        var (workbook, folder) = await OpenHost(temp, format);
        var other = Path.Combine(temp.Path, "other");
        Directory.CreateDirectory(other);

        await Save(workbook, Path.Combine(folder, "sub", "A" + format));
        await Save(workbook, Path.Combine(other, "B" + format));
        var back = Path.Combine(folder, "Back" + format);
        await Save(workbook, back);

        foreach (var path in new[] { Path.Combine(folder, "sub", "A" + format), Path.Combine(other, "B" + format), back })
            Links(path).Should().Equal(Path.Combine(folder, "Src.xlsx"), Path.Combine(folder, "sub", "Deep.xlsx"));
        StoredLinks(back).Should().Equal("Src.xlsx", "sub/Deep.xlsx");
    }

    [Theory]
    [InlineData(".xlsx", ".xls")]
    [InlineData(".xls", ".xlsx")]
    [InlineData(".xls", ".xlsb")]
    [InlineData(".xlsb", ".xls")]
    public async Task SaveAs_AnotherFormat_ThenSave_KeepsTheLinksOnTheSameFiles(string format, string target)
    {
        using var temp = new TestTemporaryDirectory();
        var (workbook, folder) = await OpenHost(temp, format);
        var copy = Path.Combine(folder, "sub", "Copy" + target);

        await Save(workbook, copy);
        await Save(workbook, copy);

        Links(copy).Should().Equal(Path.Combine(folder, "Src.xlsx"), Path.Combine(folder, "sub", "Deep.xlsx"));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task AFailedSaveAs_ChangesNothing(string format)
    {
        using var temp = new TestTemporaryDirectory();
        var (workbook, folder) = await OpenHost(temp, format);
        var formulas = Formulas(workbook);

        var failing = async () => await Save(workbook, Path.Combine(temp.Path, "missing", "folder", "Copy" + format));
        await failing.Should().ThrowAsync<Exception>();
        workbook.ExternalLinkSavePath.Should().BeNull();
        var host = Path.Combine(folder, "Host" + format);
        await Save(workbook, host);

        StoredLinks(host).Should().Equal("Src.xlsx", "sub/Deep.xlsx");
        Formulas(workbook).Should().Equal(formulas);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task SaveAs_LeavesTheWorkbooksFormulas_AsTheyWere(string format)
    {
        // The formulas name the linked workbooks as the opened file does, so undoing an edit made
        // after the Save As, or the links a formula shows, still name the same files.
        using var temp = new TestTemporaryDirectory();
        var (workbook, folder) = await OpenHost(temp, format);
        var formulas = Formulas(workbook);

        await Save(workbook, Path.Combine(folder, "sub", "Copy" + format));

        Formulas(workbook).Should().Equal(formulas);
        workbook.ExternalLinkBasePath.Should().Be(Path.GetFullPath(Path.Combine(folder, "Host" + format)));
    }

    // A host in <temp>/a linking a/Src.xlsx and a/sub/Deep.xlsx, opened through the open service.
    private static async Task<(Workbook Workbook, string Folder)> OpenHost(TestTemporaryDirectory temp, string format)
    {
        var folder = Path.Combine(temp.Path, "a");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        var host = new Workbook("Host");
        var sheet = host.AddSheet("Sheet1");
        sheet.SetFormula(new CellAddress(sheet.Id, 1, 1), "'[Src.xlsx]Sheet1'!$A$1+1");
        sheet.SetFormula(new CellAddress(sheet.Id, 2, 1), "'[sub/Deep.xlsx]Sheet1'!$A$1+1");
        // The links a formula names are made when the workbook is written as .xlsx.
        using var package = new MemoryStream();
        new XlsxFileAdapter().Save(host, package);
        var linked = new XlsxFileAdapter().Load(new MemoryStream(package.ToArray()));
        var path = Path.Combine(folder, "Host" + format);
        await using (var file = File.Create(path))
            Adapter(format).Save(linked, file);

        var opened = await new WorkbookOpenService().LoadAsync(path, Adapter(format), format, new FileFormatDescriptor(format, format));
        return (opened.Workbook, folder);
    }

    private static Task Save(Workbook workbook, string path) =>
        new WorkbookSaveService().SaveAsync(path, Adapter(Path.GetExtension(path)), workbook);

    private static IFileAdapter Adapter(string format) => format switch
    {
        ".xls" => new LegacyXlsFileAdapter(),
        ".xlsb" => new XlsbFileAdapter(),
        _ => new XlsxFileAdapter(),
    };

    private static List<string?> Formulas(Workbook workbook) =>
        workbook.Sheets[0].GetOccupiedCellMap().OrderBy(pair => pair.Key.Row).Select(pair => pair.Value.FormulaText).ToList();

    // The full paths of the files a saved workbook links to, as Excel resolves its stored paths.
    private static List<string> Links(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        return StoredLinks(path).Select(stored =>
        {
            if (stored.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(Uri.UnescapeDataString(stored["file:///".Length..]));
            stored = Uri.UnescapeDataString(stored);
            if (OperatingSystem.IsWindows() && stored.StartsWith('/'))
                return Path.GetFullPath(Path.GetPathRoot(folder) + stored.TrimStart('/'));
            if (Path.IsPathRooted(stored) && !stored.StartsWith('/'))
                return Path.GetFullPath(stored);
            return Path.GetFullPath(Path.Combine(folder, stored.Replace('\\', '/')));
        }).ToList();
    }

    // The paths a saved file keeps for its linked workbooks, with forward slashes, in link order.
    private static List<string> StoredLinks(string path)
    {
        if (Path.GetExtension(path) == ".xls")
        {
            var workbook = new LegacyXlsFileAdapter().Load(File.OpenRead(path));
            return workbook.ExternalLinks.Select(link => DriveFromRoot(link.TargetUri!).Replace('\\', '/')).ToList();
        }

        var package = path;
        if (Path.GetExtension(path) == ".xlsb")
        {
            // The .xlsb's links, through the .xlsx FreeX makes of it.
            var workbook = new XlsbFileAdapter().Load(File.OpenRead(path));
            package = Path.ChangeExtension(path, ".check.xlsx");
            using var file = File.Create(package);
            new XlsxFileAdapter().Save(workbook, file);
        }

        using var archive = ZipFile.OpenRead(package);
        return archive.Entries
            .Where(entry => entry.FullName.StartsWith("xl/externalLinks/externalLink", StringComparison.Ordinal))
            .OrderBy(entry => entry.FullName.Length).ThenBy(entry => entry.FullName, StringComparer.Ordinal)
            .Select(entry =>
            {
                using var part = entry.Open();
                var id = (string)XDocument.Load(part).Root!.Element(Main + "externalBook")!.Attribute(Rel + "id")!;
                using var relsStream = archive.GetEntry("xl/externalLinks/_rels/" + entry.Name + ".rels")!.Open();
                var rels = XDocument.Load(relsStream);
                return (string)rels.Root!.Elements(PackageRels + "Relationship").Single(r => (string)r.Attribute("Id")! == id).Attribute("Target")!;
            })
            .ToList();
    }

    // NPOI gives an .xls path from a drive's root as "C:Data/Book.xlsx".
    private static string DriveFromRoot(string path) =>
        path.Length > 2 && path[1] == ':' && path[2] is not ('\\' or '/') ? path[..2] + "\\" + path[2..] : path;
}
