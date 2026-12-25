using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxRichTextCellStyleInheritanceTests
{
    [Fact]
    public void FullSave_UsesCellFontForUnspecifiedRichTextRunProperties()
    {
        var workbook = new Workbook("Rich text inheritance");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Plain italic"));
        sheet.GetCell(1, 1)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            FontName = "Arial",
            FontSize = 18,
            Bold = true,
            FontColor = new CellColor(0x12, 0x34, 0x56)
        });
        sheet.RichTextRuns[address] = [
            new CellTextRun("Plain ", null, null, null, null, null, null, null),
            new CellTextRun("italic", null, true, null, null, null, null, null)
        ];

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedSheet = loaded.Sheets.Single();
        var runs = loadedSheet.RichTextRuns[new CellAddress(loadedSheet.Id, 1, 1)];
        runs.Should().HaveCount(2);
        runs.Should().OnlyContain(run => run.FontName == "Arial" && run.FontSize == 18 && run.Bold == true);
        runs.Should().OnlyContain(run => run.FontColor.HasValue && run.FontColor.Value.Rgb == new CellColor(0x12, 0x34, 0x56));
        runs[1].Italic.Should().BeTrue();
    }
}
