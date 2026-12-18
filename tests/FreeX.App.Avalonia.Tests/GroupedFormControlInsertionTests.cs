using System.Threading;

using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GroupedFormControlInsertionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DrawingAnchorsKeepTheirSheetSizeAcrossScrolledPanes(bool split, bool showFormulas)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                if (split)
                    window.Session.SetSplitPanes(2, 2).Success.Should().BeTrue();
                else
                {
                    window.Session.SelectCell(new CellAddress(sheet.Id, 2, 2));
                    window.Session.FreezePanesAtActiveCell().Success.Should().BeTrue();
                }
                if (showFormulas)
                    window.Session.SetShowFormulas(true).Success.Should().BeTrue();
                window.Session.SetViewportOrigin(3, 3);
                var anchor = new DrawingAnchorRange(
                    new DrawingAnchorPoint(0, 0, 0, 0),
                    new DrawingAnchorPoint(3, 0, 3, 0));
                var panes = MainWindow.ResolveDrawingPaneBounds(sheet, window.Session.Viewport, anchor,
                    false, 1, wholeCells: false, minimumWidth: 1, minimumHeight: 1, showFormulas: showFormulas);
                panes.Should().HaveCount(4);
                panes.Should().OnlyContain(pane => pane.Clip != null);
                panes.Select(pane => pane.Bounds.Width).Distinct().Should().ContainSingle().Which.Should().Be(showFormulas ? 384 : 192);
                panes.Select(pane => pane.Bounds.Height).Distinct().Should().ContainSingle().Which.Should().Be(60);
                var body = panes.Single(pane => pane.Clip!.Left == (showFormulas ? 128 : 64) && pane.Clip.Top == 20);
                body.Bounds.Left.Should().Be(showFormulas ? -128 : -64);
                body.Bounds.Top.Should().Be(-20);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(FormControlKind.CheckBox)]
    [InlineData(FormControlKind.OptionButton)]
    [InlineData(FormControlKind.Button)]
    [InlineData(FormControlKind.DropDown)]
    [InlineData(FormControlKind.ListBox)]
    [InlineData(FormControlKind.Spinner)]
    [InlineData(FormControlKind.ScrollBar)]
    public async Task InsertControl_GroupedSheets_UsesSelectionStartAndOneUndo(FormControlKind kind)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var first = window.Session.ActiveSheet;
                var second = window.Session.Workbook.AddSheet("Second");
                window.Session.SelectAllVisibleSheets();
                window.Session.SelectRange(new GridRange(
                    new CellAddress(first.Id, 2, 2), new CellAddress(first.Id, 4, 4)));

                window.InsertFormControlAtActiveCell(kind);
                foreach (var sheet in new[] { first, second })
                {
                    var control = sheet.FormControls.Should().ContainSingle().Which;
                    control.Kind.Should().Be(kind);
                    control.Anchor!.Value.Start.Should().Be(new CellAddress(sheet.Id, 2, 2));
                }

                window.Session.UndoLastEdit().Success.Should().BeTrue();
                first.FormControls.Should().BeEmpty();
                second.FormControls.Should().BeEmpty();
                window.Session.RedoLastEdit().Success.Should().BeTrue();
                first.FormControls.Should().ContainSingle();
                second.FormControls.Should().ContainSingle();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FormControlBounds_UseWholeCellsOrPreservedOffsetsAtZoom()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var viewport = window.Session.Viewport;
                var control = new FormControlModel
                {
                    Kind = FormControlKind.CheckBox,
                    Anchor = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 2, 4)),
                };
                const double zoom = 1.5;
                MainWindow.TryResolveFormControlBounds(sheet, viewport, control, false, zoom, out var whole).Should().BeTrue();
                whole.Width.Should().BeApproximately(viewport.ColMetrics.Where(c => c.Col is >= 2 and <= 4).Sum(c => c.Width) * zoom, 0.01);
                whole.Height.Should().BeApproximately(viewport.RowMetrics.Single(r => r.Row == 2).Height * zoom, 0.01);

                control.AnchorOffsets = new DrawingAnchorRange(
                    new DrawingAnchorPoint(1, 5 * 9525, 1, 3 * 9525),
                    new DrawingAnchorPoint(3, 12 * 9525, 2, 8 * 9525));
                MainWindow.TryResolveFormControlBounds(sheet, viewport, control, false, zoom, out var offsets).Should().BeTrue();
                offsets.Width.Should().BeApproximately((viewport.ColMetrics.Where(c => c.Col is >= 2 and <= 3).Sum(c => c.Width) + 7) * zoom, 0.01);
                offsets.Height.Should().BeApproximately((viewport.RowMetrics.Single(r => r.Row == 2).Height + 5) * zoom, 0.01);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FormControlBounds_KeepScrolledAnchorsAndHiddenDimensions()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.RowHeights[8] = 30;
                sheet.HiddenRows.Add(9);
                sheet.HiddenCols.Add(3);
                var width = ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth);
                var viewport = window.Session.Viewport with
                {
                    RowMetrics = [new RowMetric(10, 20, 0), new RowMetric(11, 20, 20), new RowMetric(12, 20, 40)],
                    ColMetrics = [new ColMetric(5, width, 0), new ColMetric(6, width, width), new ColMetric(7, width, width * 2)],
                };
                var control = new FormControlModel
                {
                    Kind = FormControlKind.CheckBox,
                    Anchor = new GridRange(new CellAddress(sheet.Id, 8, 2), new CellAddress(sheet.Id, 11, 6)),
                };

                MainWindow.TryResolveFormControlBounds(sheet, viewport, control, false, 1, out var bounds).Should().BeTrue();
                bounds.Left.Should().BeApproximately(-2 * width, 0.01);
                bounds.Top.Should().BeApproximately(-30, 0.01);
                bounds.Width.Should().BeApproximately(4 * width, 0.01);
                bounds.Height.Should().BeApproximately(70, 0.01);

                var anchor = new DrawingAnchorRange(
                    new DrawingAnchorPoint(1, 5 * 9525, 7, 3 * 9525),
                    new DrawingAnchorPoint(5, 12 * 9525, 10, 8 * 9525));
                MainWindow.TryResolveDrawingAnchorBounds(sheet, viewport, anchor, false, 1,
                    wholeCells: false, minimumWidth: 80, minimumHeight: 44, out var imported).Should().BeTrue();
                imported.Left.Should().BeApproximately(-2 * width + 5, 0.01);
                imported.Top.Should().BeApproximately(-27, 0.01);
                imported.Width.Should().BeApproximately(3 * width + 7, 0.01);
                imported.Height.Should().BeApproximately(55, 0.01);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
