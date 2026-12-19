using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PrintCellScriptPdfTests
{
    [Theory]
    [InlineData(true, false, 0.33)]
    [InlineData(false, true, -0.14)]
    public void PageSetupExportEmitsScriptSizeAndBaseline(bool superscript, bool subscript, double shift)
    {
        var workbook = new Workbook("Scripts");
        var sheet = workbook.AddSheet("Sheet1");
        foreach (var (row, text, script) in new[] { (1u, "base", false), (2u, "script", true) })
        {
            var cell = Cell.FromValue(new TextValue(text));
            cell.StyleId = workbook.RegisterStyle(new CellStyle
            {
                FontSize = 12,
                Superscript = script && superscript,
                Subscript = script && subscript
            });
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), cell);
        }
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan)).Pages[0];
        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops) =>
            ops.SelectMany(op => op switch
            {
                PdfText text => new[] { text },
                PdfClipGroup clip => Texts(clip.Ops),
                PdfRotationGroup rotation => Texts(rotation.Ops),
                _ => Array.Empty<PdfText>()
            });
        var texts = Texts(page.Ops).ToArray();
        var normal = texts.Single(t => t.Text == "base");
        var scriptText = texts.Single(t => t.Text == "script");
        Assert.Equal(normal.FontSize * 0.583, scriptText.FontSize, 5);
        // Default row height is 15 points. PDF coordinates increase upward.
        Assert.Equal(normal.Y - 15 + normal.FontSize * shift, scriptText.Y, 5);
    }
}
