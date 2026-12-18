using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class FormControlPdfPrintTests
{
    [Fact]
    public void BuildWithPageSetup_PrintsControlCaptionAndCheckedGlyph()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.FormControls.Add(new FormControlModel
        {
            Kind = FormControlKind.CheckBox, Caption = "Include tax", IsChecked = true,
            Anchor = GridRange.Parse("B2:D3", sheet.Id)
        });
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook));
        var groups = document.Pages.SelectMany(p => p.Ops).OfType<PdfClipGroup>().ToArray();
        groups.SelectMany(g => g.Ops).OfType<PdfText>().Should().Contain(t => t.Text == "Include tax");
        groups.SelectMany(g => g.Ops).OfType<PdfLine>().Should().HaveCountGreaterThanOrEqualTo(2);
        using var output = new MemoryStream();
        PortablePdfWriter.Write(document, output);
        output.Length.Should().BeGreaterThan(0);
    }
}
