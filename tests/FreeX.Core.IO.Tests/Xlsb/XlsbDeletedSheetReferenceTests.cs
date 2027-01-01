using System.Buffers.Binary;
using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// When a sheet is deleted, Excel keeps the .xlsb extern-sheet entry its references went through,
/// with -1 for the sheet, and shows those references as #REF! (it writes them as #REF! to .xlsx).
/// Checked in Excel 365: a workbook whose sheet Gone was deleted, saved as .xlsb, holds
/// =#REF!+1 and =SUM(#REF!) in cells and names. FreeX read them as references to another
/// workbook and dropped the formulas and names.
/// </summary>
public sealed class XlsbDeletedSheetReferenceTests
{
    private static XlsbFormulaWorkbook DeletedSheetWorkbook()
    {
        var workbook = new XlsbFormulaWorkbook(["Kept"]);
        workbook.AddExternSheet(0, 0);
        workbook.AddExternSheet(-1, -1);
        return workbook;
    }

    [Theory]
    [InlineData("3A0100" + "00000000" + "0000", "#REF!")] // PtgRef3d into the deleted sheet
    [InlineData("3B0100" + "00000000" + "02000000" + "0000" + "0000", "#REF!")] // PtgArea3d
    [InlineData("3C0100" + "000000000000", "#REF!")] // PtgRefErr3d
    [InlineData("3D0100" + "000000000000000000000000", "#REF!")] // PtgAreaErr3d
    [InlineData("3A0000" + "00000000" + "0000", "Kept!$A$1")] // the kept sheet is unchanged
    public void ReferenceThroughADeletedSheetsEntry_IsRefError(string hex, string text)
    {
        var tokens = Convert.FromHexString(hex);
        XlsbFormulaDecompiler.Decompile(tokens, [], DeletedSheetWorkbook(), XlsbFormulaKind.Cell).Should().Be(text);
    }

    [Fact]
    public void ReferenceInAnExpression_KeepsTheRestOfTheFormula()
    {
        // #REF!+1: PtgRef3d (value class), PtgInt 1, PtgAdd.
        var tokens = Convert.FromHexString("5A0100" + "00000000" + "0000" + "1E0100" + "03");
        XlsbFormulaDecompiler.Decompile(tokens, [], DeletedSheetWorkbook(), XlsbFormulaKind.Cell).Should().Be("#REF!+1");
    }

    [Fact]
    public void WorkbookWithADeletedSheetsEntry_LoadsItsFormulasAndNames()
    {
        var workbook = new Workbook("T");
        var gone = workbook.AddSheet("Gone");
        var kept = workbook.AddSheet("Kept");
        gone.SetCell(new CellAddress(gone.Id, 1, 1), Cell.FromValue(new NumberValue(5)));
        kept.SetCell(new CellAddress(kept.Id, 1, 1), Cell.FromFormula("Gone!A1+1"));
        kept.SetCell(new CellAddress(kept.Id, 2, 1), Cell.FromFormula("SUM(Gone!$A$1:$A$3)"));
        workbook.NamedFormulas["NmA"] = "Gone!$A$1+1";
        using var saved = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, saved);

        var result = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(DeleteSheetEntries(saved.ToArray())));

        result.Warnings.Should().BeEmpty();
        var loaded = result.Workbook.Sheets.Single(sheet => sheet.Name == "Kept");
        loaded.GetCell(new CellAddress(loaded.Id, 1, 1))!.FormulaText.Should().Be("#REF!+1");
        loaded.GetCell(new CellAddress(loaded.Id, 2, 1))!.FormulaText.Should().Be("SUM(#REF!)");
        result.Workbook.NamedFormulas["NmA"].Should().Be("#REF!+1");
    }

    // The .xlsb as Excel leaves it once Gone is deleted: every extern-sheet entry of this workbook
    // points at sheet -1. (Gone's own part stays, which doesn't matter to the formulas.)
    private static byte[] DeleteSheetEntries(byte[] xlsb)
    {
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(xlsb), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var read = entry.Open();
                using var buffer = new MemoryStream();
                read.CopyTo(buffer);
                var bytes = buffer.ToArray();
                if (entry.FullName == "xl/workbook.bin")
                    PatchExternSheets(bytes);
                using var write = target.CreateEntry(entry.FullName).Open();
                write.Write(bytes);
            }
        }
        return output.ToArray();
    }

    private static void PatchExternSheets(byte[] bin)
    {
        var position = 0;
        var patched = false;
        while (position < bin.Length)
        {
            int type = bin[position++];
            if ((type & 0x80) != 0) type = (type & 0x7F) | (bin[position++] << 7);
            int length = 0;
            for (var shift = 0; shift < 28; shift += 7)
            {
                var b = bin[position++];
                length |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
            }
            if (type == 0x016A)
            {
                var count = BinaryPrimitives.ReadInt32LittleEndian(bin.AsSpan(position));
                for (var index = 0; index < count; index++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(bin.AsSpan(position + 4 + index * 12 + 4), -1);
                    BinaryPrimitives.WriteInt32LittleEndian(bin.AsSpan(position + 4 + index * 12 + 8), -1);
                }
                patched = count > 0;
            }
            position += length;
        }
        patched.Should().BeTrue("the saved workbook refers to Gone through an extern-sheet entry");
    }
}
