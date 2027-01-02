using System.IO.Compression;
using System.Text;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO.Tests;

// Excel 365, checked with an .xlsm whose "Lists" sheet (code name Sheet3) has a
// Worksheet_PivotTableUpdate handler: copying the sheet gives "Lists (2)" code name Sheet6, and
// the saved project holds a Sheet6 module with the same 30 lines of code. FreeX carries the VBA
// project through unchanged, so its copy has no code: the save now says so.
public class CopiedSheetMacroWarningTests
{
    private const string HandlerCode =
        "Attribute VB_Name = \"Sheet3\"\r\nOption Explicit\r\nPrivate Sub Worksheet_Activate()\r\nMe.Range(\"A1\").Value = 1\r\nEnd Sub\r\n";

    [Fact]
    public void CopyOfASheetWithCode_IsNamed()
    {
        var (workbook, lists) = MacroWorkbook();
        Duplicate(workbook, lists);

        var warnings = Build(workbook, ("Sheet1", "Option Explicit\r\n"), ("Sheet3", HandlerCode));

        warnings.Should().ContainSingle().Which.Should().Be(
            "[Lists (2)]: The macro code of Lists, which this sheet was copied from, was not copied along, " +
            "as FreeX cannot change macro code. Copy the sheet in Excel to take its code along.");
    }

    [Fact]
    public void CopyOfACopy_NamesTheOriginal()
    {
        var (workbook, lists) = MacroWorkbook();
        var copy = Duplicate(workbook, lists);
        Duplicate(workbook, copy);

        var warnings = Build(workbook, ("Sheet1", "Option Explicit\r\n"), ("Sheet3", HandlerCode));

        warnings.Should().HaveCount(2).And.OnlyContain(warning => warning.Contains("macro code of Lists,"));
    }

    [Fact]
    public void CopyOfASheetWithAnEmptyModule_IsNotNamed()
    {
        // Excel writes "Option Explicit" and Attribute lines into a sheet module with no code.
        var (workbook, lists) = MacroWorkbook();
        Duplicate(workbook, lists);

        Build(workbook, ("Sheet1", "Option Explicit\r\n"), ("Sheet3", "Attribute VB_Name = \"Sheet3\"\r\nOption Explicit\r\n"))
            .Should().BeEmpty();
    }

    [Fact]
    public void CopyWhoseModuleIsInTheProject_IsNotNamed()
    {
        var (workbook, lists) = MacroWorkbook();
        var copy = Duplicate(workbook, lists);

        Build(workbook, ("Sheet3", HandlerCode), (copy.CodeName!, HandlerCode)).Should().BeEmpty();
    }

    [Fact]
    public void CopyInAWorkbookWithoutMacros_IsNotMarked()
    {
        var (workbook, lists) = MacroWorkbook();
        workbook.HasVbaProjectPackage = false;

        Duplicate(workbook, lists).CopiedFromCodeName.Should().BeNull();
    }

    private static (Workbook Workbook, Sheet Lists) MacroWorkbook()
    {
        var workbook = new Workbook("Macros") { HasVbaProjectPackage = true };
        workbook.AddSheet("Instructions").CodeName = "Sheet1";
        var lists = workbook.AddSheet("Lists");
        lists.CodeName = "Sheet3";
        return (workbook, lists);
    }

    private static Sheet Duplicate(Workbook workbook, Sheet source)
    {
        var command = new DuplicateSheetCommand(source.Id);
        command.Apply(new Context(workbook)).Success.Should().BeTrue();
        return workbook.GetSheet(command.CopySheetId!.Value)!;
    }

    private static IReadOnlyList<string> Build(Workbook workbook, params (string Name, string Code)[] modules)
    {
        using var package = new MemoryStream();
        using (var archive = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = archive.CreateEntry("xl/vbaProject.bin").Open();
            stream.Write(VbaProject(modules));
        }
        package.Position = 0;
        using var read = new ZipArchive(package, ZipArchiveMode.Read);
        return CopiedSheetMacroWarnings.Build(workbook, read);
    }

    // A VBA project holding only what a reader needs: the dir stream naming each module and its
    // stream, and each module stream with its source (MS-OVBA 2.3.4.2, 2.3.5).
    private static byte[] VbaProject((string Name, string Code)[] modules)
    {
        var fs = new POIFSFileSystem();
        var vba = fs.Root.CreateDirectory("VBA");
        var dir = new MemoryStream();
        void Record(ushort id, byte[] data)
        {
            dir.Write(BitConverter.GetBytes(id));
            dir.Write(BitConverter.GetBytes(data.Length));
            dir.Write(data);
        }
        Record(0x0003, BitConverter.GetBytes((ushort)1252)); // PROJECTCODEPAGE
        foreach (var (name, code) in modules)
        {
            Record(0x0019, Encoding.ASCII.GetBytes(name));   // MODULENAME
            Record(0x001A, Encoding.ASCII.GetBytes(name));   // MODULESTREAMNAME
            dir.Write(BitConverter.GetBytes((ushort)0x0032));
            dir.Write(BitConverter.GetBytes(name.Length * 2));
            dir.Write(Encoding.Unicode.GetBytes(name));
            Record(0x0031, BitConverter.GetBytes(0));        // MODULEOFFSET
            Record(0x002B, []);                              // module terminator
            vba.CreateDocument(name, new MemoryStream(Compress(Encoding.ASCII.GetBytes(code))));
        }
        Record(0x0010, []);                                  // dir terminator
        vba.CreateDocument("dir", new MemoryStream(Compress(dir.ToArray())));
        using var output = new MemoryStream();
        fs.WriteFileSystem(output);
        return output.ToArray();
    }

    // A compressed container of literal tokens only (MS-OVBA 2.4.1): valid, if not small.
    private static byte[] Compress(byte[] data)
    {
        var output = new MemoryStream();
        output.WriteByte(1);
        for (var start = 0; start < data.Length; start += 4096)
        {
            var chunk = new MemoryStream();
            var end = Math.Min(start + 4096, data.Length);
            for (var i = start; i < end; i += 8)
            {
                chunk.WriteByte(0);
                chunk.Write(data, i, Math.Min(8, end - i));
            }
            var size = (int)chunk.Length + 2 - 3;
            output.Write(BitConverter.GetBytes((ushort)(0xB000 | size)));
            chunk.Position = 0;
            chunk.CopyTo(output);
        }
        return output.ToArray();
    }

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
