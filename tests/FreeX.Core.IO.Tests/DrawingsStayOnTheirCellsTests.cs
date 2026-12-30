using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Checked in Excel over a shape on D2:E4, a chart on G2:H4, a check box on J2:K4 and a button on
/// M2:N4: rows hidden by a filter or a collapsed outline group shrink the shape, the chart and the
/// button as rows hidden with Hide do, and they grow back when shown; the chart and the button do the
/// same over hidden columns; the check box, which moves but doesn't size with cells, keeps its size.
/// FreeX holds a chart's position in pixels, so a chart stayed where it was when rows or columns
/// before it were hidden or resized, and the file was saved with it over other cells; nor did a chart
/// change size over hidden rows, or a shape over rows a filter or a group hid.
/// </summary>
public sealed class DrawingsStayOnTheirCellsTests
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Fact]
    public void HidingOrResizingRowsAboveAChart_MovesItWithItsCells()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (top, height) = (chart.Top, chart.Height);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 1, 1, hidden: true)).Success.Should().BeTrue();
        chart.Top.Should().BeApproximately(0, 0.01, "row 2, where the chart starts, is now the first row shown");
        chart.Height.Should().BeApproximately(height, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4), "the chart is still on rows 2 to 4");

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 1, 1, hidden: false)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetRowHeightCommand(sheet.Id, 1, 1, 40)).Success.Should().BeTrue();
        chart.Top.Should().BeApproximately(40, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4));

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        (chart.Top, chart.Height).Should().Be((top, height));
    }

    [Fact]
    public void HidingARowInsideAChart_ShrinksIt_AndShowingItGrowsItBack()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var height = chart.Height;
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: true)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4));

        // The last row under it, hidden and shown again: Excel's to marker keeps it in the chart.
        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 4, 4, hidden: true)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - 2 * row, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 4));
        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 3, 4, hidden: false)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height, 0.01);

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - 2 * row, 0.01);
        chart.HiddenRowsAtBottomEdge.Should().Be(2u);
    }

    [Fact]
    public void HidingAColumnBeforeAChart_MovesIt_AndOneInsideItShrinksIt()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (left, width) = (chart.Left, chart.Width);

        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 1, 1, hidden: true)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 8, 8, hidden: true)).Success.Should().BeTrue();
        chart.Left.Should().BeApproximately(left - 64, 0.01);
        chart.Width.Should().BeApproximately(width - 64, 0.01);
        ChartColumns(Save(workbook)).Should().Be((6, 8), "the chart is still on G:H");

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        (chart.Left, chart.Width).Should().Be((left, width));
    }

    [Fact]
    public void RowsAFilterHides_ShrinkTheShapeAndTheChartOverThem_AndShowThemAgainWhenCleared()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var (shape, chart) = (sheet.DrawingShapes.Single(), sheet.Charts.Single());
        var (shapeHeight, chartHeight) = (shape.Height, chart.Height);
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        // A1 is the header; the filter keeps every value but 3, which is in row 3.
        var range = GridRange.Parse("A1:A8", sheet.Id);
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["1", "2", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeTrue();
        shape.Height.Should().BeApproximately(shapeHeight - row, 0.01);
        chart.Height.Should().BeApproximately(chartHeight - row, 0.01);

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeFalse();
        (shape.Height, chart.Height).Should().Be((shapeHeight, chartHeight));
    }

    [Fact]
    public void RowsACollapsedGroupHides_ShrinkTheShape_AndExpandingGrowsItBack()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var shape = sheet.DrawingShapes.Single();
        var height = shape.Height;
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new GroupRowsCommand(sheet.Id, 3, 4, 1)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new CollapseRowGroupCommand(sheet.Id, 1, 3)).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(3).Should().BeTrue();
        sheet.IsRowEffectivelyHidden(4).Should().BeTrue();
        shape.Height.Should().BeApproximately(height - 2 * row, 0.01);

        bus.Execute(workbook.Id, new ExpandRowGroupCommand(sheet.Id, 1, 3)).Success.Should().BeTrue();
        shape.Height.Should().BeApproximately(height, 0.01, "the rows at the shape's bottom edge are still its own");
    }

    [Fact]
    public void ACheckBoxThatDoesNotSizeWithCells_KeepsItsSizeOverAHiddenRow()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var offsets = new DrawingAnchorRange(new DrawingAnchorPoint(9, 0, 1, 0), new DrawingAnchorPoint(11, 0, 4, 0));
        var checkBox = new FormControlModel
        {
            Kind = FormControlKind.CheckBox,
            Anchor = GridRange.Parse("J2:L5", sheet.Id),
            AnchorOffsets = offsets,
            SizesWithCells = false,
        };
        var button = new FormControlModel
        {
            Kind = FormControlKind.Button,
            Anchor = GridRange.Parse("M2:O5", sheet.Id),
            AnchorOffsets = offsets with { From = offsets.From with { Column = 12 }, To = offsets.To with { Column = 14 } },
        };
        sheet.FormControls.Add(checkBox);
        sheet.FormControls.Add(button);
        var buttonOffsets = button.AnchorOffsets;

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 3, 3, hidden: true)).Success.Should().BeTrue();
        checkBox.AnchorOffsets!.To.Row.Should().Be(5u, "it still covers three rows shown");
        checkBox.Anchor.Should().Be(GridRange.Parse("J2:L6", sheet.Id));
        button.AnchorOffsets.Should().Be(buttonOffsets, "a button moves and sizes with its cells");

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        checkBox.AnchorOffsets.Should().Be(offsets);
        checkBox.Anchor.Should().Be(GridRange.Parse("J2:L5", sheet.Id));
    }

    [Fact]
    public void HidingAChartsFirstRowAndColumn_KeepsItOnThem_ThroughASaveAndReopen_AndShowingThemGivesItsSizeBack()
    {
        // Checked in Excel: the from marker stays on the hidden row and column (saved as col 6, row 1),
        // the chart is 48x29 pt while they are hidden, and 96x43.5 pt again when they are shown.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (left, top, width, height) = (chart.Left, chart.Top, chart.Width, chart.Height);
        var row = sheet.RowHeights.GetValueOrDefault(2u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, 2, hidden: true)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 7, 7, hidden: true)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);
        chart.Width.Should().BeApproximately(width - 64, 0.01);
        var saved = Save(workbook);
        ChartRows(saved).Should().Be((1, 4), "the chart still starts on the hidden row 2");
        ChartColumns(saved).Should().Be((6, 8), "and on the hidden column G");

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, 2, hidden: false)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 7, 7, hidden: false)).Success.Should().BeTrue();
        (chart.Left, chart.Top, chart.Width, chart.Height).Should().Be((left, top, width, height));
        ChartRows(Save(workbook)).Should().Be((1, 4));

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);

        // The file saved while hidden, opened again and the row and column shown.
        var reopened = Reopen(saved);
        var reopenedSheet = reopened.workbook.GetSheetAt(0);
        var reopenedChart = reopenedSheet.Charts.Single();
        reopened.bus.Execute(reopened.workbook.Id, new SetRowsHiddenCommand(reopenedSheet.Id, 2, 2, hidden: false)).Success.Should().BeTrue();
        reopened.bus.Execute(reopened.workbook.Id, new SetColumnsHiddenCommand(reopenedSheet.Id, 7, 7, hidden: false)).Success.Should().BeTrue();
        (reopenedChart.Left, reopenedChart.Top, reopenedChart.Width, reopenedChart.Height).Should().Be((left, top, width, height));
    }

    [Fact]
    public void AFilterOrACollapsedGroupOverTheFirstRow_ShrinksShapesPicturesAndCharts_AndTheyComeBackWhole()
    {
        // Checked in Excel: a filter hiding row 2 makes each object 96x29 pt and clearing it 96x43.5 pt
        // again; a collapsed group over rows 2:3 makes them 96x14.5 pt, and expanding it gives them back.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var (shape, chart) = (sheet.DrawingShapes.Single(), sheet.Charts.Single());
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 2, 10),
            Width = 128,
            Height = shape.Height,
            ImageBytes = [0x89, 0x50, 0x4E, 0x47],
            ContentType = "image/png",
        };
        sheet.Pictures.Add(picture);
        var button = new FormControlModel
        {
            Kind = FormControlKind.Button,
            Anchor = GridRange.Parse("M2:O5", sheet.Id),
            AnchorOffsets = new DrawingAnchorRange(new DrawingAnchorPoint(12, 0, 1, 0), new DrawingAnchorPoint(14, 0, 4, 0)),
        };
        sheet.FormControls.Add(button);
        var objects = () => (shape.Anchor, shape.Height, picture.Height, chart.Top, chart.Height, button.AnchorOffsets);
        var before = objects();
        var row = sheet.RowHeights.GetValueOrDefault(2u, sheet.DefaultRowHeight);

        var range = GridRange.Parse("A1:A8", sheet.Id);
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["3", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        shape.Height.Should().BeApproximately(before.Item2 - row, 0.01);
        picture.Height.Should().BeApproximately(before.Item3 - row, 0.01);
        chart.Height.Should().BeApproximately(before.Item5 - row, 0.01);
        button.AnchorOffsets.Should().Be(before.Item6, "a button is drawn over its anchor cells, which stay the same");
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["2", "3", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();
        objects().Should().Be(before);
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        objects().Should().Be(before);

        bus.Execute(workbook.Id, new GroupRowsCommand(sheet.Id, 2, 3, 1)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new CollapseRowGroupCommand(sheet.Id, 1, 2)).Success.Should().BeTrue();
        sheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        shape.Height.Should().BeApproximately(before.Item2 - 2 * row, 0.01);
        picture.Height.Should().BeApproximately(before.Item3 - 2 * row, 0.01);
        chart.Height.Should().BeApproximately(before.Item5 - 2 * row, 0.01);
        bus.Execute(workbook.Id, new ExpandRowGroupCommand(sheet.Id, 1, 2)).Success.Should().BeTrue();
        objects().Should().Be(before);
    }

    [Fact]
    public void AShapeSavedWithItsFirstRowHidden_ComesBackWholeWhenTheRowIsShown()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var height = sheet.DrawingShapes.Single().Height;
        var range = GridRange.Parse("A1:A8", sheet.Id);
        bus.Execute(workbook.Id, new FilterCommand(sheet.Id, range, 0, ["3", "4", "5", "6", "7", "8"])).Success.Should().BeTrue();

        var reopened = Reopen(Save(workbook));
        var reopenedSheet = reopened.workbook.GetSheetAt(0);
        reopenedSheet.IsRowEffectivelyHidden(2).Should().BeTrue();
        reopened.bus.Execute(reopened.workbook.Id, new SetRowsHiddenCommand(reopenedSheet.Id, 2, 2, hidden: false)).Success.Should().BeTrue();
        reopenedSheet.DrawingShapes.Single().Height.Should().BeApproximately(height, 0.01);
    }

    [Fact]
    public void ADeletedHiddenFirstRowOrColumn_LeavesTheChartDrawnAsItWas()
    {
        // Checked in Excel: the chart on G2:H4 is 96x29 pt after its hidden first row is deleted, and
        // 48 pt wide (column H only) after its hidden first column is deleted.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (left, top, width, height) = (chart.Left, chart.Top, chart.Width, chart.Height);
        var row = sheet.RowHeights.GetValueOrDefault(2u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, 2, hidden: true)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new DeleteRowsCommand(sheet.Id, 2)).Success.Should().BeTrue();
        chart.Height.Should().BeApproximately(height - row, 0.01);
        chart.HiddenRowsAtTopEdge.Should().Be(0u);
        ChartRows(Save(workbook)).Should().Be((1, 3));

        bus.Execute(workbook.Id, new SetColumnsHiddenCommand(sheet.Id, 7, 7, hidden: true)).Success.Should().BeTrue();
        bus.Execute(workbook.Id, new DeleteColumnsCommand(sheet.Id, 7)).Success.Should().BeTrue();
        chart.Width.Should().BeApproximately(width - 64, 0.01);
        chart.HiddenColumnsAtLeftEdge.Should().Be(0u);
        ChartColumns(Save(workbook)).Should().Be((6, 7));

        for (var i = 0; i < 4; i++)
            bus.Undo(workbook.Id).Success.Should().BeTrue();
        (chart.Left, chart.Top, chart.Width, chart.Height).Should().Be((left, top, width, height));
        (chart.HiddenRowsAtTopEdge, chart.HiddenColumnsAtLeftEdge).Should().Be((0u, 0u));
    }

    [Fact]
    public void HidingEveryRowOfAChart_AndShowingThemAgain_GivesItBackWhole_ThroughASaveAndReopen()
    {
        // Checked in Excel: with rows 2:4 hidden the objects are 0 pt high, saved still on rows 2 to 4
        // (from row 1, to row 4), and 43.5 pt again when shown, also after a reopen. Hiding rows 2:6
        // does the same.
        foreach (var lastHidden in new uint[] { 4, 6 })
        {
            var (workbook, bus) = Load();
            var sheet = workbook.GetSheetAt(0);
            var chart = sheet.Charts.Single();
            var (top, height) = (chart.Top, chart.Height);

            bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, lastHidden, hidden: true)).Success.Should().BeTrue();
            chart.Height.Should().BeApproximately(0, 0.01);
            var saved = Save(workbook);
            ChartRows(saved).Should().Be((1, 4));

            bus.Execute(workbook.Id, new SetRowsHiddenCommand(sheet.Id, 2, lastHidden, hidden: false)).Success.Should().BeTrue();
            (chart.Top, chart.Height).Should().Be((top, height));

            var reopened = Reopen(saved);
            var reopenedSheet = reopened.workbook.GetSheetAt(0);
            var reopenedChart = reopenedSheet.Charts.Single();
            reopenedChart.Height.Should().BeApproximately(0, 0.01);
            ChartRows(Save(reopened.workbook)).Should().Be((1, 4));
            reopened.bus.Execute(reopened.workbook.Id, new SetRowsHiddenCommand(reopenedSheet.Id, 2, lastHidden, hidden: false)).Success.Should().BeTrue();
            (reopenedChart.Top, reopenedChart.Height).Should().Be((top, height));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeletingEveryRowOrColumnUnderAChart_DeletesIt_AndUndoBringsItBack(bool rows)
    {
        // Checked in Excel: deleting rows 2:4 (or columns G:H) under the chart on G2:H4 deletes the
        // chart, and the saved file has no chart; Undo brings it back.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var (left, top, width, height) = (chart.Left, chart.Top, chart.Width, chart.Height);

        IWorkbookCommand delete = rows ? new DeleteRowsCommand(sheet.Id, 2, 3) : new DeleteColumnsCommand(sheet.Id, 7, 2);
        bus.Execute(workbook.Id, delete).Success.Should().BeTrue();
        sheet.Charts.Should().BeEmpty();
        var saved = Save(workbook);
        Reopen(saved).workbook.GetSheetAt(0).Charts.Should().BeEmpty();
        SavedGraphicFrames(saved).Should().Be(0);
        sheet.DrawingShapes.Should().HaveCount(rows ? 0 : 1, "the shape on D2:E4 goes with its rows too, and stays when columns G:H go");

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        sheet.Charts.Should().ContainSingle().Which.Should().BeSameAs(chart);
        (chart.Left, chart.Top, chart.Width, chart.Height).Should().Be((left, top, width, height));
        ChartRows(Save(workbook)).Should().Be((1, 4));

        bus.Redo(workbook.Id).Success.Should().BeTrue();
        sheet.Charts.Should().BeEmpty();
    }

    [Fact]
    public void ARowDeletedInsideAChart_LeavesItShorter_NotDeleted()
    {
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var chart = sheet.Charts.Single();
        var height = chart.Height;
        var row = sheet.RowHeights.GetValueOrDefault(3u, sheet.DefaultRowHeight);

        bus.Execute(workbook.Id, new DeleteRowsCommand(sheet.Id, 2, 2)).Success.Should().BeTrue();
        sheet.Charts.Should().ContainSingle();
        chart.Height.Should().BeApproximately(height - 2 * row, 0.01);
        ChartRows(Save(workbook)).Should().Be((1, 2));
    }

    private static int SavedGraphicFrames(byte[] saved)
    {
        using var archive = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        return archive.Entries.Where(entry => entry.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .Sum(entry =>
            {
                using var stream = entry.Open();
                return XDocument.Load(stream).Descendants(Xdr + "graphicFrame").Count();
            });
    }

    public static TheoryData<string> MixedOrders() => new()
    {
        "hide row 2, delete row 2",
        "hide col 7, delete col 7",
        "hide rows 2:4, show rows 2:4",
        "hide rows 2:6, insert row 1, show rows 3:7",
        "hide row 3, insert row 2, delete row 3",
        "filter row 2, delete row 7, insert col 1, unfilter",
        "group rows 2:3, collapse, insert row 1, delete col 2, expand",
        "hide cols 4:4, hide cols 7:8, insert col 1, show cols 5:9, delete col 2",
        "hide rows 1:2, delete row 1, insert row 6, show rows 1:3",
        // A loaded shape that ends up at its loaded size with other cells under it: saved re-measured.
        "hide rows 1:2, delete row 1, insert row 2, show rows 1:3",
        "hide cols 3:4, delete col 3, insert col 4, show cols 3:5",
        "hide cols 1:7, show cols 1:7",
        "hide rows 1:7, show rows 1:7",
        "hide row 4, delete row 3, hide cols 9:9, insert col 8, show rows 3:3",
    };

    [Theory]
    [MemberData(nameof(MixedOrders))]
    public void HideShowInsertDeleteFilterAndGroup_InMixedOrders_KeepEveryObjectOnItsCells_AndUndoGivesThemBack(string steps)
    {
        // Every object is followed as Excel's from and to markers move: an insert at or before a
        // marker's cell moves it on (a to marker right at the insert stays), a delete before it moves it
        // back, and a delete of its cell leaves it on the cell that takes its place; hiding, a filter and
        // a group move no marker. An object is drawn over the visible part of its cells.
        var (workbook, bus) = Load();
        var sheet = workbook.GetSheetAt(0);
        var (shape, chart) = (sheet.DrawingShapes.Single(), sheet.Charts.Single());
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 2, 10),
            Width = 128,
            Height = shape.Height,
            ImageBytes = [0x89, 0x50, 0x4E, 0x47],
            ContentType = "image/png",
        };
        sheet.Pictures.Add(picture);
        var button = new FormControlModel
        {
            Kind = FormControlKind.Button,
            Anchor = GridRange.Parse("M2:O5", sheet.Id),
            AnchorOffsets = new DrawingAnchorRange(new DrawingAnchorPoint(12, 0, 1, 0), new DrawingAnchorPoint(14, 0, 4, 0)),
        };
        sheet.FormControls.Add(button);
        var before = (chart.Left, chart.Top, chart.Width, chart.Height, shape.Anchor, shape.Width, shape.Height, picture.Anchor, picture.Width, picture.Height, button.AnchorOffsets);

        // Zero-based from and to markers: shape D2:E4, chart G2:H4, picture J2:K4, button M2:N4.
        var expected = new Dictionary<string, (int FromCol, int FromRow, int ToCol, int ToRow)>
        {
            ["shape"] = (3, 1, 5, 4), ["chart"] = (6, 1, 8, 4), ["picture"] = (9, 1, 11, 4), ["button"] = (12, 1, 14, 4),
        };
        var filterValues = Enumerable.Range(2, 7).Select(v => v.ToString()).ToList();
        var executed = 0;
        uint filterColumn = 1, filterLastRow = 8;
        foreach (var step in steps.Split(", "))
        {
            var words = step.Split(' ');
            var (from, to) = words.Length > 2 ? Span(words[2]) : (0u, 0u);
            IWorkbookCommand command = (words[0], words.Length > 1 ? words[1] : "") switch
            {
                ("hide", "row" or "rows") => new SetRowsHiddenCommand(sheet.Id, from, to, hidden: true),
                ("show", "row" or "rows") => new SetRowsHiddenCommand(sheet.Id, from, to, hidden: false),
                ("hide", "col" or "cols") => new SetColumnsHiddenCommand(sheet.Id, from, to, hidden: true),
                ("show", "col" or "cols") => new SetColumnsHiddenCommand(sheet.Id, from, to, hidden: false),
                ("insert", "row") => new InsertRowsCommand(sheet.Id, from),
                ("delete", "row") => new DeleteRowsCommand(sheet.Id, from),
                ("insert", "col") => new InsertColumnsCommand(sheet.Id, from),
                ("delete", "col") => new DeleteColumnsCommand(sheet.Id, from),
                ("filter", _) => new FilterCommand(sheet.Id, FilterRange(), 0, [.. filterValues.Where(v => v != "2")]),
                ("unfilter", _) => new FilterCommand(sheet.Id, FilterRange(), 0, [.. filterValues]),
                ("group", _) => new GroupRowsCommand(sheet.Id, from, to, 1),
                ("collapse", _) => new CollapseRowGroupCommand(sheet.Id, 1),
                ("expand", _) => new ExpandRowGroupCommand(sheet.Id, 1),
                _ => throw new InvalidOperationException(step),
            };
            bus.Execute(workbook.Id, command).Success.Should().BeTrue(step);
            executed++;

            foreach (var key in expected.Keys.ToList())
            {
                var m = expected[key];
                expected[key] = (words[0], words.Length > 1 ? words[1] : "") switch
                {
                    ("insert", "row") => (m.FromCol, Inserted(m.FromRow, from, isEnd: false), m.ToCol, Inserted(m.ToRow, from, isEnd: true)),
                    ("delete", "row") => (m.FromCol, Deleted(m.FromRow, from), m.ToCol, Deleted(m.ToRow, from)),
                    ("insert", "col") => (Inserted(m.FromCol, from, isEnd: false), m.FromRow, Inserted(m.ToCol, from, isEnd: true), m.ToRow),
                    ("delete", "col") => (Deleted(m.FromCol, from), m.FromRow, Deleted(m.ToCol, from), m.ToRow),
                    _ => m,
                };
            }

            if (words is ["delete", "row", "7"])
                filterValues.Remove("7");
            (filterColumn, filterLastRow) = (words[0], words.Length > 1 ? words[1] : "") switch
            {
                ("insert", "row") when from <= filterLastRow => (filterColumn, filterLastRow + 1),
                ("delete", "row") when from <= filterLastRow => (filterColumn, filterLastRow - 1),
                ("insert", "col") when from <= filterColumn => (filterColumn + 1, filterLastRow),
                ("delete", "col") when from < filterColumn => (filterColumn - 1, filterLastRow),
                _ => (filterColumn, filterLastRow),
            };

            var anchors = SavedAnchors(Save(workbook));
            anchors["shape"].Should().Be(expected["shape"], $"the shape after {step} in {steps}");
            anchors["chart"].Should().Be(expected["chart"], $"the chart after {step} in {steps}");
            Covers(picture.Anchor, picture.Width, picture.Height).Should().Be(expected["picture"], $"the picture after {step} in {steps}");
            var offsets = button.AnchorOffsets!;
            ((int)offsets.From.Column, (int)offsets.From.Row, (int)offsets.To.Column, (int)offsets.To.Row).Should().Be(expected["button"], $"the button after {step} in {steps}");
            chart.Height.Should().BeApproximately(Drawn(rows: true, expected["chart"].FromRow, expected["chart"].ToRow), 0.01, $"the chart's height after {step} in {steps}");
            chart.Width.Should().BeApproximately(Drawn(rows: false, expected["chart"].FromCol, expected["chart"].ToCol), 0.01, $"the chart's width after {step} in {steps}");
        }

        for (var i = 0; i < executed; i++)
            bus.Undo(workbook.Id).Success.Should().BeTrue();
        (chart.Left, chart.Top, chart.Width, chart.Height, shape.Anchor, shape.Width, shape.Height, picture.Anchor, picture.Width, picture.Height, button.AnchorOffsets)
            .Should().Be(before, $"Undo of {steps}");
        (chart.HiddenRowsAtTopEdge, chart.HiddenColumnsAtLeftEdge, chart.HiddenRowsAtBottomEdge, chart.HiddenColumnsAtRightEdge).Should().Be((0u, 0u, 0u, 0u));

        GridRange FilterRange() => new(new CellAddress(sheet.Id, 1, filterColumn), new CellAddress(sheet.Id, filterLastRow, filterColumn));

        static (uint, uint) Span(string text)
        {
            var parts = text.Split(':');
            return (uint.Parse(parts[0]), uint.Parse(parts[^1]));
        }

        // A zero-based marker is on the one-based cell after it.
        static int Inserted(int marker, uint at, bool isEnd) => isEnd ? (marker + 1 > at ? marker + 1 : marker) : (marker + 1 >= at ? marker + 1 : marker);
        static int Deleted(int marker, uint at) => marker + 1 > at ? marker - 1 : marker;

        double Drawn(bool rows, int fromZeroBased, int toZeroBased)
        {
            double total = 0;
            for (var index = (uint)fromZeroBased + 1; index <= toZeroBased; index++)
            {
                total += rows
                    ? (sheet.IsRowEffectivelyHidden(index) ? 0 : sheet.RowHeights.GetValueOrDefault(index, sheet.DefaultRowHeight))
                    : (sheet.IsColEffectivelyHidden(index) ? 0 : ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(index, sheet.DefaultColumnWidth)));
            }

            return total;
        }

        // The cells a picture at a cell, drawn this wide and high, covers, as zero-based markers: past
        // its far edge, the hidden cells its count says it spans there (as the file's to marker does).
        (int, int, int, int) Covers(CellAddress anchor, double width, double height) =>
            ((int)anchor.Col - 1, (int)anchor.Row - 1,
             End(rows: false, anchor.Col, width, picture.HiddenColumnsAtRightEdge), End(rows: true, anchor.Row, height, picture.HiddenRowsAtBottomEdge));

        int End(bool rows, uint start, double extent, uint hiddenAtEdge)
        {
            var index = start;
            var remaining = extent;
            uint taken = 0;
            for (; index <= 200; index++)
            {
                var size = Drawn(rows, (int)index - 1, (int)index);
                if (remaining <= 0.01)
                {
                    if (size <= 0 && taken < hiddenAtEdge)
                    {
                        taken++;
                        continue;
                    }

                    if (size > 0 || taken > 0 || hiddenAtEdge == 0)
                        return (int)index - 1;
                }

                remaining -= size;
            }

            return -1;
        }
    }

    private static Dictionary<string, (int, int, int, int)> SavedAnchors(byte[] saved)
    {
        using var archive = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/drawings/drawing1.xml")!.Open();
        var anchors = XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor").ToList();
        (int, int, int, int) Read(XElement anchor) => (
            int.Parse(anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value), int.Parse(anchor.Element(Xdr + "from")!.Element(Xdr + "row")!.Value),
            int.Parse(anchor.Element(Xdr + "to")!.Element(Xdr + "col")!.Value), int.Parse(anchor.Element(Xdr + "to")!.Element(Xdr + "row")!.Value));
        return new Dictionary<string, (int, int, int, int)>
        {
            ["shape"] = Read(anchors.Single(a => a.Element(Xdr + "sp") is not null)),
            ["chart"] = Read(anchors.Single(a => a.Element(Xdr + "graphicFrame") is not null)),
        };
    }

    private static (int From, int To) ChartRows(byte[] saved)
    {
        var anchor = ChartAnchor(saved);
        anchor.Element(Xdr + "to")!.Element(Xdr + "rowOff")!.Value.Should().Be("0");
        return (int.Parse(anchor.Element(Xdr + "from")!.Element(Xdr + "row")!.Value), int.Parse(anchor.Element(Xdr + "to")!.Element(Xdr + "row")!.Value));
    }

    private static (int From, int To) ChartColumns(byte[] saved)
    {
        var anchor = ChartAnchor(saved);
        return (int.Parse(anchor.Element(Xdr + "from")!.Element(Xdr + "col")!.Value), int.Parse(anchor.Element(Xdr + "to")!.Element(Xdr + "col")!.Value));
    }

    private static XElement ChartAnchor(byte[] saved)
    {
        using var archive = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var stream = entry.Open();
            var anchor = XDocument.Load(stream).Descendants(Xdr + "twoCellAnchor").FirstOrDefault(a => a.Element(Xdr + "graphicFrame") is not null);
            if (anchor is not null)
                return anchor;
        }

        throw new InvalidOperationException("No chart anchor saved");
    }

    private static (Workbook workbook, CommandBus bus) Reopen(byte[] saved)
    {
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(saved));
        return (workbook, new CommandBus(_ => new TestCommandContext(workbook)));
    }

    private static byte[] Save(Workbook workbook)
    {
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        return saved.ToArray();
    }

    // A1 "h" and A2:A8 holding their own row numbers, a shape on D2:E4 and a column chart on G2:H4.
    private static (Workbook, CommandBus) Load()
    {
        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = string.Concat(Enumerable.Range(1, 8).Select(r => r == 1
            ? """<row r="1"><c r="A1" t="inlineStr"><is><t>h</t></is></c></row>"""
            : $"""<row r="{r}"><c r="A{r}"><v>{r}</v></c></row>"""));
        static string Marker(string name, int col, int row) =>
            $"<xdr:{name}><xdr:col>{col}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:{name}>";
        var drawing = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"><xdr:twoCellAnchor>{Marker("from", 3, 1)}{Marker("to", 5, 4)}<xdr:sp macro="" textlink=""><xdr:nvSpPr><xdr:cNvPr id="2" name="Rectangle 1"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></xdr:spPr></xdr:sp><xdr:clientData/></xdr:twoCellAnchor><xdr:twoCellAnchor>{Marker("from", 6, 1)}{Marker("to", 8, 4)}<xdr:graphicFrame macro=""><xdr:nvGraphicFramePr><xdr:cNvPr id="3" name="Chart 1"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></xdr:xfrm><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/chart"><c:chart r:id="rId1"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>""";
        const string Chart = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><c:chart><c:plotArea><c:layout/><c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:ser><c:idx val="0"/><c:order val="0"/><c:val><c:numRef><c:f>Sheet1!$A$2:$A$8</c:f></c:numRef></c:val></c:ser><c:axId val="1"/><c:axId val="2"/></c:barChart><c:catAx><c:axId val="1"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="b"/><c:crossAx val="2"/></c:catAx><c:valAx><c:axId val="2"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="l"/><c:crossAx val="1"/></c:valAx></c:plotArea></c:chart></c:chartSpace>""";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/><Override PartName="/xl/charts/chart1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/></Types>""",
            ["_rels/.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
            ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""",
            ["xl/worksheets/sheet1.xml"] = $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="{Main}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheetData>{rows}</sheetData><drawing r:id="rId1"/></worksheet>""",
            ["xl/worksheets/_rels/sheet1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/></Relationships>""",
            ["xl/drawings/drawing1.xml"] = drawing,
            ["xl/drawings/_rels/drawing1.xml.rels"] = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart" Target="../charts/chart1.xml"/></Relationships>""",
            ["xl/charts/chart1.xml"] = Chart,
        };
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open());
                writer.Write(xml);
            }
        }

        stream.Position = 0;
        var workbook = new XlsxFileAdapter().Load(stream);
        return (workbook, new CommandBus(_ => new TestCommandContext(workbook)));
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
