using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A name of the workbook that refers to a linked workbook ([1]Data!$A$1) was kept in the file
/// but left out of the workbook, so a cell using it became #NAME? after a recalculation.
/// </summary>
public sealed class XlsxLinkedWorkbookNameTests
{
    [Fact]
    public void ANameReferringToALinkedWorkbook_IsLoaded()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Main");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = @"'[C:\Data\Src.xlsx]Data'!$A$1", Value = new NumberValue(42) });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "LinkName", Value = new NumberValue(42) });
        using var first = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, first);
        var bytes = WithName(first.ToArray(), "LinkName", "[1]Data!$A$1");

        var loaded = new XlsxFileAdapter().Load(new MemoryStream(bytes));

        loaded.NamedFormulas.Should().ContainKey("LinkName").WhoseValue.Should().Be("[1]Data!$A$1");
    }

    private static byte[] WithName(byte[] package, string name, string refersTo)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/workbook.xml")!;
            System.Xml.Linq.XDocument xml;
            using (var read = entry.Open())
                xml = System.Xml.Linq.XDocument.Load(read);
            var ns = xml.Root!.Name.Namespace;
            var names = xml.Root.Element(ns + "definedNames");
            if (names is null)
            {
                names = new System.Xml.Linq.XElement(ns + "definedNames");
                (xml.Root.Element(ns + "externalReferences") ?? xml.Root.Element(ns + "sheets"))!.AddAfterSelf(names);
            }
            names.Add(new System.Xml.Linq.XElement(ns + "definedName", new System.Xml.Linq.XAttribute("name", name), refersTo));
            entry.Delete();
            using var write = archive.CreateEntry("xl/workbook.xml").Open();
            xml.Save(write);
        }

        return stream.ToArray();
    }
}
