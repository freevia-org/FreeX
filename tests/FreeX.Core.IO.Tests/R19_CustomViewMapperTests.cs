using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Regression coverage for round 19 findings in XlsxCustomViewMapper.cs:
///
/// R19-custom-view-sheetview-1: split-pane positions use twips and frozen panes use counts.
///
/// R19-custom-view-sheetview-2: customSheetView/@fitToPage must round-trip
/// WorksheetCustomViewState.FitToPage (a real CT_CustomSheetView attribute, distinct from the
/// worksheet-level sheetPr/pageSetUpPr/@fitToPage flag).
///
/// R19-custom-view-sheetview-3: customSheetView/@showAutoFilter must be written whenever the view
/// carries an AutoFilter (and therefore emits an &lt;autoFilter&gt; child), or Excel hides the
/// filter dropdown controls for that view even though the underlying autoFilter element is present.
/// </summary>
public sealed class R19_custom_view_Tests
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static Workbook CreateWorkbookWithCustomView(WorksheetCustomViewState state)
    {
        var workbook = new Workbook("CustomViewMapperFixture");
        workbook.ActiveSheetIndex = 0;
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("header"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));

        workbook.CustomViews.Add(new WorkbookCustomView(
            "Review",
            [state],
            Id: "{11111111-1111-1111-1111-111111111111}",
            ActiveSheetIndex: 0));
        return workbook;
    }

    private static XElement SaveAndReadCustomSheetView(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!;
        using var entryStream = entry.Open();
        var worksheetXml = XDocument.Load(entryStream);
        return worksheetXml.Root!
            .Element(WorksheetNs + "customSheetViews")!
            .Element(WorksheetNs + "customSheetView")!;
    }

    [Fact]
    public void ToCustomSheetViewXml_SplitPane_WritesTwipsFromCellBoundaries()
    {
        var state = new WorksheetCustomViewState(
            "Data",
            WorksheetViewMode.Normal,
            FrozenRows: 0,
            FrozenCols: 0,
            SplitRow: 5,
            SplitColumn: 3);
        var workbook = CreateWorkbookWithCustomView(state);

        var customSheetView = SaveAndReadCustomSheetView(workbook);
        var pane = customSheetView.Element(WorksheetNs + "pane")!;

        pane.Attribute("state")!.Value.Should().Be("split");
        pane.Attribute("ySplit")!.Value.Should().Be("1200");
        pane.Attribute("xSplit")!.Value.Should().Be("1920");
    }

    [Fact]
    public void ReadWorksheetViews_SplitPane_PreservesRawTwips()
    {
        var worksheetXml = new XDocument(
            new XElement(
                WorksheetNs + "worksheet",
                new XElement(
                    WorksheetNs + "customSheetViews",
                    new XElement(
                        WorksheetNs + "customSheetView",
                        new XAttribute("guid", "{22222222-2222-2222-2222-222222222222}"),
                        new XElement(
                            WorksheetNs + "pane",
                            new XAttribute("ySplit", "5"),
                            new XAttribute("xSplit", "3"),
                            new XAttribute("state", "split"))))));

        var views = XlsxCustomViewMapper.ReadWorksheetViews(worksheetXml, WorksheetNs);

        var state = views.Should().ContainSingle().Subject.State;
        state.FrozenRows.Should().Be(0);
        state.FrozenCols.Should().Be(0);
        state.SplitRow.Should().BeNull();
        state.SplitColumn.Should().BeNull();
        state.UnalignedSplitPane.Should().Be(new WorksheetSplitPaneGeometry(3, 5, null, null));
    }

    [Fact]
    public void CustomView_UnalignedSplit_RoundTripsThroughNativeAndXlsx()
    {
        var geometry = new WorksheetSplitPaneGeometry(1500.5, 901, "F12", "bottomRight");
        var state = new WorksheetCustomViewState("Data", WorksheetViewMode.Normal, 0, 0, null, null)
        {
            UnalignedSplitPane = geometry
        };
        var workbook = CreateWorkbookWithCustomView(state);
        using var native = new MemoryStream();
        var nativeAdapter = new NativeJsonAdapter();
        nativeAdapter.Save(workbook, native);
        native.Position = 0;
        var reloaded = nativeAdapter.Load(native);
        reloaded.CustomViews.Single().Sheets.Single().UnalignedSplitPane.Should().Be(geometry);
        using var xlsx = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(reloaded, xlsx);
        xlsx.Position = 0;
        var restored = adapter.Load(xlsx).CustomViews.Single().Sheets.Single();
        restored.UnalignedSplitPane.Should().Be(geometry);
    }

    [Fact]
    public void CustomView_SplitUsesActualRowHeightAndColumnWidth()
    {
        var state = new WorksheetCustomViewState("Data", WorksheetViewMode.Normal, 0, 0, 2, 2);
        var workbook = CreateWorkbookWithCustomView(state);
        var sheet = workbook.GetSheetAt(0);
        sheet.RowHeights[1] = 30;
        sheet.ColumnWidths[1] = 10;
        var pane = SaveAndReadCustomSheetView(workbook).Element(WorksheetNs + "pane")!;
        pane.Attribute("xSplit")!.Value.Should().Be("1125");
        pane.Attribute("ySplit")!.Value.Should().Be("450");
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var restored = adapter.Load(stream).CustomViews.Single().Sheets.Single();
        restored.SplitRow.Should().Be(2);
        restored.SplitColumn.Should().Be(2);
        restored.UnalignedSplitPane.Should().BeNull();
    }

    [Fact]
    public void CustomView_FitToPage_RoundTripsThroughSaveAndLoad()
    {
        var state = new WorksheetCustomViewState(
            "Data",
            WorksheetViewMode.Normal,
            FrozenRows: 0,
            FrozenCols: 0,
            SplitRow: null,
            SplitColumn: null,
            FitToPage: true);
        var workbook = CreateWorkbookWithCustomView(state);

        var customSheetView = SaveAndReadCustomSheetView(workbook);
        customSheetView.Attribute("fitToPage").Should().NotBeNull();
        customSheetView.Attribute("fitToPage")!.Value.Should().Be("1");

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(stream);

        var reloadedState = reloaded.CustomViews.Should().ContainSingle().Subject
            .Sheets.Should().ContainSingle().Subject;
        reloadedState.FitToPage.Should().BeTrue();
    }

    [Fact]
    public void CustomView_WithAutoFilter_WritesShowAutoFilterAttribute()
    {
        var state = new WorksheetCustomViewState(
            "Data",
            WorksheetViewMode.Normal,
            FrozenRows: 0,
            FrozenCols: 0,
            SplitRow: null,
            SplitColumn: null,
            AutoFilter: new WorksheetAutoFilterModel("A1:B5", null));
        var workbook = CreateWorkbookWithCustomView(state);

        var customSheetView = SaveAndReadCustomSheetView(workbook);

        customSheetView.Element(WorksheetNs + "autoFilter").Should().NotBeNull();
        customSheetView.Attribute("showAutoFilter").Should().NotBeNull();
        customSheetView.Attribute("showAutoFilter")!.Value.Should().Be("1");
    }
}
