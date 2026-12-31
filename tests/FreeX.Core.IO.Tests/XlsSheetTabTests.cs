using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer never wrote tab colors or the workbook's tab bar settings, and opening an
/// .xls read a tab color as the nearest of the palette's 56 colors where Excel 2007 and later keep
/// the exact one.
/// </summary>
public sealed class XlsSheetTabTests
{
    [Fact]
    public void TabColors_AreSavedExactly()
    {
        var workbook = NewWorkbook();
        workbook.Sheets[0].TabColor = new CellColor(0x12, 0x34, 0x56);
        workbook.Sheets[1].TabColor = new CellColor(255, 0, 0);

        var saved = Save(workbook);
        var loaded = Load(saved);

        loaded.Sheets[0].TabColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        loaded.Sheets[1].TabColor.Should().Be(new CellColor(255, 0, 0));
        loaded.Sheets[2].TabColor.Should().BeNull();
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var nearest = (HSSFSheet)hssf.GetSheetAt(0);
        nearest.IsAutoTabColor.Should().BeFalse();
        nearest.Sheet.Records.OfType<SheetExtRecord>().Single().Serialize().Length.Should().Be(44);
    }

    [Fact]
    public void TabColorsChangedOnAnXls_AreSaved()
    {
        var workbook = NewWorkbook();
        workbook.Sheets[0].TabColor = new CellColor(255, 0, 0);
        workbook.Sheets[1].TabColor = new CellColor(0, 0, 255);
        var loaded = Load(Save(workbook));
        loaded.Sheets[0].TabColor = new CellColor(0xAB, 0xCD, 0xEF);
        loaded.Sheets[1].TabColor = null;

        var reloaded = Load(Save(loaded));

        reloaded.Sheets[0].TabColor.Should().Be(new CellColor(0xAB, 0xCD, 0xEF));
        reloaded.Sheets[1].TabColor.Should().BeNull();
    }

    [Fact]
    public void TabBarSettings_AreSaved()
    {
        var workbook = NewWorkbook();
        workbook.ShowSheetTabs = false;
        workbook.SheetTabRatio = 300;
        workbook.ActiveSheetIndex = 2;
        workbook.FirstVisibleSheetIndex = 1;

        var loaded = Load(Save(workbook));

        loaded.ShowSheetTabs.Should().BeFalse();
        loaded.SheetTabRatio.Should().Be(300);
        loaded.FirstVisibleSheetIndex.Should().Be(1);
        loaded.ShowSheetTabs = true;
        Load(Save(loaded)).ShowSheetTabs.Should().BeTrue();
    }

    private static Workbook NewWorkbook()
    {
        var workbook = new Workbook("Book1");
        foreach (var name in new[] { "A", "B", "C" })
        {
            var sheet = workbook.AddSheet(name);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        }

        return workbook;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
