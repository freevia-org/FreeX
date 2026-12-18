using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;
using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaGroupedPdfExportTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(WorkbookExportPrintOutputKind.Pdf)]
    [InlineData(WorkbookExportPrintOutputKind.Xps)]
    public async Task ExportActiveSheets_UsesWorkbookOrderAndIncludesBlankAndCommentPagesInTheRange(
        WorkbookExportPrintOutputKind outputKind)
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            try
            {
                var workbook = window.Session.Workbook;
                var first = window.Session.ActiveSheet;
                var firstCell = CellAddress.Parse("A1", first.Id);
                first.SetCell(firstCell, new TextValue("Overview"));
                first.PrintComments = WorksheetPrintComments.AtEnd;
                first.Comments[firstCell] = "Review the overview";
                first.PageFooter = new WorksheetHeaderFooter("", "Page &P of &N", "");
                workbook.AddSheet("Outside group");
                var blank = workbook.AddSheet("Blank");
                blank.PageFooter = new WorksheetHeaderFooter("", "Page &P of &N", "");
                blank.FirstPageNumber = 5;
                window.Session.SelectSheetFromTab(blank.Id, selectRange: false, toggle: true);
                window.Session.IsWorkbookGrouped.Should().BeTrue();
                window.Session.ActiveSheet.Id.Should().Be(blank.Id);
                var options = ExportOptions.ExcelLikeDefault with { Scope = ExportContentScope.ActiveSheet };

                var fullPlan = CreateExportPlan(window, options, outputKind);
                fullPlan.IsReady.Should().BeTrue();
                fullPlan.PageRequests.Select(page => page.PrintRange.Start.Sheet)
                    .Should().Equal(first.Id, first.Id, blank.Id);
                fullPlan.PageRequests[1].IsCommentSummaryPage.Should().BeTrue();
                var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, fullPlan).Pages;
                pages[0].Ops.OfType<PdfText>().Should().Contain(op => op.Text == "Page 1 of 2");
                pages[2].Ops.OfType<PdfText>().Should().Contain(op => op.Text == "Page 5 of 1");

                var selectedPages = options with { PageRange = new ExportPageRange(2, 3) };
                PortablePdfExportPlanner.TryApplyOptions(fullPlan, selectedPages, out var filteredPlan, out var error)
                    .Should().BeTrue(error);
                filteredPlan.PageRequests.Select(page => page.PrintRange.Start.Sheet).Should().Equal(first.Id, blank.Id);
                var filteredPages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, filteredPlan).Pages;
                filteredPages[0].Ops.OfType<PdfText>().Should().Contain(op => op.Text == "A1: Review the overview");
                filteredPages[1].Ops.OfType<PdfText>().Should().Contain(op => op.Text == "Page 5 of 1");

                var outsidePages = options with { PageRange = new ExportPageRange(4, 4) };
                PortablePdfExportPlanner.TryApplyOptions(fullPlan, outsidePages, out _, out _).Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(ExportContentScope.Selection, WorkbookExportPrintOutputKind.Pdf, 1)]
    [InlineData(ExportContentScope.Selection, WorkbookExportPrintOutputKind.Xps, 1)]
    [InlineData(ExportContentScope.EntireWorkbook, WorkbookExportPrintOutputKind.Pdf, 3)]
    [InlineData(ExportContentScope.EntireWorkbook, WorkbookExportPrintOutputKind.Xps, 3)]
    public async Task GroupedTabsDoNotChangeOtherExportScopes(
        ExportContentScope scope,
        WorkbookExportPrintOutputKind outputKind,
        int pageCount)
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            try
            {
                var workbook = window.Session.Workbook;
                workbook.AddSheet("Outside group");
                var active = workbook.AddSheet("Active");
                window.Session.SelectSheetFromTab(active.Id, selectRange: false, toggle: true);
                window.Session.IsWorkbookGrouped.Should().BeTrue();
                var selection = GridRange.Parse("B2:C3", active.Id);
                window.Session.SelectRange(selection);

                var plan = CreateExportPlan(window, ExportOptions.ExcelLikeDefault with { Scope = scope }, outputKind);

                plan.IsReady.Should().BeTrue();
                plan.TotalPageCount.Should().Be(pageCount);
                if (scope == ExportContentScope.Selection)
                    plan.PageRequests.Should().ContainSingle().Which.PrintRange.Should().Be(selection);
                else
                    plan.PageRequests.Select(page => page.PrintRange.Start.Sheet)
                        .Should().Equal(workbook.Sheets.Select(sheet => sheet.Id));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(WorkbookExportPrintOutputKind.Pdf)]
    [InlineData(WorkbookExportPrintOutputKind.Xps)]
    public async Task SelectionExportIncludesEverySelectedArea(WorkbookExportPrintOutputKind outputKind)
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = GridRange.Parse("A1:B2", sheet.Id);
                var second = GridRange.Parse("D5:E6", sheet.Id);
                sheet.SetCell(first.Start, new TextValue("First area"));
                sheet.SetCell(second.Start, new TextValue("Second area"));
                sheet.SetCell(CellAddress.Parse("C3", sheet.Id), new TextValue("Outside selection"));
                window.Session.SelectRanges(first, [first, second]);

                var plan = CreateExportPlan(window,
                    ExportOptions.ExcelLikeDefault with { Scope = ExportContentScope.Selection }, outputKind);

                plan.IsReady.Should().BeTrue();
                plan.PageRequests.Select(page => page.PrintRange).Should().Equal(first, second);
                var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(window.Session.Workbook, plan).Pages;
                pages[0].Ops.OfType<PdfText>().Should().Contain(op => op.Text == "First area");
                pages[1].Ops.OfType<PdfText>().Should().Contain(op => op.Text == "Second area");
                pages.SelectMany(page => page.Ops.OfType<PdfText>())
                    .Should().NotContain(op => op.Text == "Outside selection");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SetPrintAreaFromMultipleSelectionsPreservesAreasAndUndo()
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var original = GridRange.Parse("A1:B2", sheet.Id);
                var first = GridRange.Parse("D4:E5", sheet.Id);
                var second = GridRange.Parse("G8:H9", sheet.Id);
                sheet.PrintArea = original;
                window.Session.SelectRanges(first, [first, second]);
                typeof(MainWindow).GetMethod("SetPrintAreaFromSelection", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);

                sheet.PrintAreas.Should().Equal(first, second);
                var plan = CreateExportPlan(window, ExportOptions.ExcelLikeDefault with { Scope = ExportContentScope.ActiveSheet },
                    WorkbookExportPrintOutputKind.Pdf);
                plan.PageRequests.Select(page => page.PrintRange).Should().Equal(first, second);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.PrintAreas.Should().Equal(original);
                window.Session.RedoLastEdit().Success.Should().BeTrue();
                sheet.PrintAreas.Should().Equal(first, second);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static PortablePdfExportPlan CreateExportPlan(
        MainWindow window,
        ExportOptions options,
        WorkbookExportPrintOutputKind outputKind) =>
        (PortablePdfExportPlan)typeof(MainWindow)
            .GetMethod("CreatePortableFixedLayoutExportPlan", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [options, outputKind])!;
}
