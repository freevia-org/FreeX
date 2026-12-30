using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer kept the view of the sheet it started from, so zoom, panes, gridlines and the
/// view mode set in FreeX, or read from an .xlsx file, were lost on save. They are now written as
/// Excel writes them: display flags in WINDOW2, the zoom in SCL, panes in PANE, and the page layout
/// view in PLV. A view nobody changed keeps its records as they were.
/// </summary>
public sealed class XlsSheetViewTests
{
    [Fact]
    public void ViewSetInFreeX_IsSavedAndReadBack()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Views");
        sheet.ZoomPercent = 85;
        sheet.ShowGridlines = false;
        sheet.ShowHeadings = false;
        sheet.ShowFormulas = true;
        sheet.ShowZeros = false;
        sheet.IsRightToLeft = true;
        sheet.FrozenRows = 3;
        sheet.FrozenCols = 2;
        sheet.ActiveRow = 4;
        sheet.ActiveCol = 3;

        var views = Load(Save(workbook)).Sheets[0];

        views.ZoomPercent.Should().Be(85);
        views.ShowGridlines.Should().BeFalse();
        views.ShowHeadings.Should().BeFalse();
        views.ShowFormulas.Should().BeTrue();
        views.ShowZeros.Should().BeFalse();
        views.IsRightToLeft.Should().BeTrue();
        (views.FrozenRows, views.FrozenCols).Should().Be((3u, 2u));
        (views.ActiveRow, views.ActiveCol).Should().Be((4u, 3u));
    }

    [Fact]
    public void PageLayoutView_IsWrittenAsExcelWritesIt()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Layout");
        sheet.ViewMode = WorksheetViewMode.PageLayout;
        sheet.ZoomPercent = 85;
        sheet.ShowRulers = false;

        var saved = Save(workbook);

        // PLV: FrtHeader (rt 0x088B, no flags, 8 reserved bytes), the zoom, then fPageLayoutView.
        var plv = Records(saved).OfType<UnknownRecord>().Single(record => record.Sid == 0x088B);
        plv.Serialize()[4..].Should().Equal([0x8B, 0x08, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 85, 0, 1, 0]);
        var layout = Load(saved).Sheets[0];
        (layout.ViewMode, layout.ZoomPercent, layout.ShowRulers).Should().Be((WorksheetViewMode.PageLayout, 85, false));
    }

    [Fact]
    public void PageBreakPreview_KeepsItsZoom()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Breaks");
        sheet.ViewMode = WorksheetViewMode.PageBreakPreview;
        sheet.ZoomPercent = 70;

        var breaks = Load(Save(workbook)).Sheets[0];

        (breaks.ViewMode, breaks.ZoomPercent).Should().Be((WorksheetViewMode.PageBreakPreview, 70));
    }

    [Fact]
    public void PageBreakPreviewAtTheDefaultZoom_IsReadFromScl()
    {
        // Excel writes no page break preview zoom in WINDOW2 at the default, and the zoom in SCL.
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Breaks");
        sheet.Sheet.WindowTwo.SavedInPageBreakPreview = true;
        sheet.Sheet.WindowTwo.PageBreakZoom = 0;
        sheet.Sheet.WindowTwo.NormalZoom = 100;
        sheet.SetZoom(60);

        var breaks = Load(Write(hssf)).Sheets[0];

        (breaks.ViewMode, breaks.ZoomPercent).Should().Be((WorksheetViewMode.PageBreakPreview, 60));
    }

    [Fact]
    public void SplitReadFromXlsx_KeepsItsPosition()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Split");
        sheet.UnalignedSplitPane = new WorksheetSplitPaneGeometry(3280, 1450, "D5", null);

        var pane = Records(Save(workbook)).OfType<PaneRecord>().Single();

        (pane.X, pane.Y, pane.TopRow, pane.LeftColumn).Should().Be(((short)3280, (short)1450, (short)4, (short)3));
    }

    [Fact]
    public void ViewNobodyChanged_KeepsItsRecords()
    {
        using var hssf = new HSSFWorkbook();
        var source = (HSSFSheet)hssf.CreateSheet("Kept");
        source.CreateFreezePane(1, 2, 1, 2);
        source.SetZoom(120);
        source.DisplayGridlines = false;
        var file = Write(hssf);
        var before = ViewRecords(file);

        var saved = Save(Load(file));

        ViewRecords(saved).Should().BeEquivalentTo(before, options => options.WithStrictOrdering());
    }

    [Fact]
    public void RemovingPanes_LeavesOneSelection()
    {
        using var hssf = new HSSFWorkbook();
        var source = (HSSFSheet)hssf.CreateSheet("Panes");
        source.CreateFreezePane(2, 3, 2, 3);
        var workbook = Load(Write(hssf));
        workbook.Sheets[0].FrozenRows = 0;
        workbook.Sheets[0].FrozenCols = 0;

        var records = Records(Save(workbook));

        records.OfType<PaneRecord>().Should().BeEmpty();
        records.OfType<SelectionRecord>().Should().ContainSingle().Which.Pane.Should().Be(3);
    }

    [Fact]
    public void PanesFrozenPastTheGrid_AreLeftOutWithAWarning()
    {
        // Clamped to the grid, 70,000 frozen rows became a PANE that reads back as no rows frozen
        // and every column but one frozen.
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Huge");
        sheet.FrozenRows = 70_000;
        sheet.FrozenCols = 300;

        using var stream = new MemoryStream();
        var warnings = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        var views = Load(stream.ToArray()).Sheets[0];

        (views.FrozenRows, views.FrozenCols).Should().Be((0u, 0u));
        warnings.Should().ContainSingle(warning => warning.Contains("frozen panes", StringComparison.Ordinal));
    }

    private static List<string> ViewRecords(byte[] file) =>
        [.. Records(file).OfType<NPOI.HSSF.Record.Record>()
            .Where(record => record.Sid is WindowTwoRecord.sid or SCLRecord.sid or PaneRecord.sid or SelectionRecord.sid or 0x088B)
            .Select(record => Convert.ToHexString(record.Serialize()))];

    private static List<RecordBase> Records(byte[] file) =>
        [.. ((HSSFSheet)new HSSFWorkbook(new MemoryStream(file)).GetSheetAt(0)).Sheet.Records];

    private static byte[] Write(HSSFWorkbook hssf)
    {
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
