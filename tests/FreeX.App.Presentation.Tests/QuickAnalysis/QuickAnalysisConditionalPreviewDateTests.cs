using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.QuickAnalysis;

public sealed class QuickAnalysisConditionalPreviewDateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DatePreview_UsesWorkbookDateSystem(bool uses1904)
    {
        var workbook = new Workbook("Book") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet1");
        var range = GridRange.Parse("A1:A2", sheet.Id);
        var today = DateTime.Today;
        var serial = uses1904 ? (today - new DateTime(1904, 1, 1)).TotalDays : today.ToOADate();
        var preview = QuickAnalysisConditionalPreview.Create(
            QuickAnalysisPreviewVisualKind.Highlight, sheet, range,
            QuickAnalysisConditionalFormatCommand.DateOccurring, workbook.Uses1904DateSystem)!;

        preview.Evaluate(new NumberValue(serial)).HighlightMatches.Should().BeTrue();
        preview.Evaluate(new NumberValue(serial - 1)).HighlightMatches.Should().BeFalse();
    }
}
