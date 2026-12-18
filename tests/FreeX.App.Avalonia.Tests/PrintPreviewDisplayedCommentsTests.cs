using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using FluentAssertions;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PrintPreviewDisplayedCommentsTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrintPreviewPaintsOnlyPinnedCommentsOnPrintedCells(bool blackAndWhite)
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Pinned comments");
            var sheet = workbook.AddSheet("Sheet1");
            var shownNote = new CellAddress(sheet.Id, 1, 1);
            var shownThread = new CellAddress(sheet.Id, 2, 1);
            var unpinned = new CellAddress(sheet.Id, 3, 1);
            var outside = new CellAddress(sheet.Id, 4, 1);
            sheet.SetCell(shownNote, new TextValue("Sheet cell"));
            sheet.PrintArea = new GridRange(shownNote, unpinned);
            sheet.PrintComments = WorksheetPrintComments.AsDisplayed;
            sheet.PrintBlackAndWhite = blackAndWhite;
            sheet.Comments[shownNote] = "Pinned note";
            sheet.Comments[shownThread] = "Legacy placeholder";
            sheet.ThreadedComments[shownThread] = new ThreadedComment("Review", "Ana")
            {
                Replies = [new CommentReply("Done", "Bo")],
            };
            sheet.Comments[unpinned] = "Unpinned note";
            sheet.Comments[outside] = "Outside print area";
            sheet.ShownComments.UnionWith([shownNote, shownThread, outside]);

            var canvas = BuildCanvas(workbook, sheet);

            var colors = canvas.Children.OfType<Polygon>()
                .Select(polygon => ((ISolidColorBrush)polygon.Fill!).Color);
            colors.Should().Equal(
                blackAndWhite ? Colors.Black : Color.FromRgb(192, 0, 0),
                blackAndWhite ? Colors.Black : Color.FromRgb(124, 55, 158));
            canvas.Children.OfType<Rectangle>()
                .Count(rectangle => rectangle.Stroke is ISolidColorBrush &&
                    rectangle.Fill is ISolidColorBrush fill &&
                    fill.Color == (blackAndWhite ? Colors.White : Color.FromRgb(255, 255, 225)))
                .Should().Be(2);

            string.Join(" ", canvas.Children.OfType<TextBlock>().Select(block => block.Text))
                .Should().Contain("Pinned note").And.Contain("Ana: Review").And.Contain("Bo: Done")
                .And.NotContain("Legacy placeholder").And.NotContain("Unpinned note")
                .And.NotContain("Outside print area");

            sheet.PrintDraftQuality = true;
            var draftCanvas = BuildCanvas(workbook, sheet);
            draftCanvas.Children.OfType<Polygon>().Should().BeEmpty();
            draftCanvas.Children.OfType<TextBlock>()
                .Should().NotContain(block => block.Text == "Pinned note");
        }, CancellationToken.None);
    }

    [Fact]
    public Task CommentAppendixKeepsLongTextInPreviewAndPdf() => Session.Dispatch(() =>
    {
        var workbook = new Workbook("Comment appendix");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Value"));
        sheet.PrintArea = new GridRange(address, address);
        sheet.PrintComments = WorksheetPrintComments.AtEnd;
        sheet.Comments[address] = string.Join(" ", Enumerable.Repeat("Review this detail", 300)) + "\nFINAL-REPLY";

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, new AvaloniaTextMeasurer(), out var preview)
            .Should().BeTrue();
        var previewText = Enumerable.Range(0, preview.PageCount)
            .SelectMany(index => preview.BuildPainting(index)!.Instructions)
            .Where(instruction => instruction.Kind == PrintPreviewPaintKind.Text)
            .Select(instruction => instruction.Text).ToArray();
        previewText.Should().Contain(text => text.Contains("FINAL-REPLY"));

        var printPlan = WorkbookExportPrintPlanner.CreatePlan(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.VisibleWorkbook, WorkbookExportPrintOutputKind.Pdf),
            new WorkbookExportPrintPageCapacity(RowsPerPage: 20, ColumnsPerPage: 20),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.TotalPageCount.Should().Be(preview.PageCount);
        var pdf = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan);
        pdf.Pages.SelectMany(page => page.Ops.OfType<PdfText>())
            .Should().Contain(text => text.Text.Contains("FINAL-REPLY"));
        return true;
    }, CancellationToken.None);

    private static Canvas BuildCanvas(Workbook workbook, Sheet sheet)
    {
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, new AvaloniaTextMeasurer(), out var context)
            .Should().BeTrue();
        var page = MainWindow.BuildPreviewPageView(context, pageIndex: 0).Should().BeOfType<Border>().Subject;
        return page.Child.Should().BeAssignableTo<Canvas>().Which;
    }
}
