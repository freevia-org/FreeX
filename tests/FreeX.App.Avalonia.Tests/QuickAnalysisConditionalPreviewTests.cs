using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class QuickAnalysisConditionalPreviewTests
{
    [Fact]
    public void ColorScaleAndIconsUseValuesAcrossTheWholeSelection()
    {
        var workbook = new Workbook("Preview");
        var sheet = workbook.AddSheet("Data");
        CellAddress At(uint row) => new(sheet.Id, row, 1);
        sheet.SetCell(At(1), new NumberValue(100));
        sheet.SetCell(At(2), new TextValue("ignore"));
        sheet.SetCell(At(3), new NumberValue(0));
        sheet.SetCell(At(100), new NumberValue(50));
        sheet.SetCell(At(101), new NumberValue(1000));
        var range = new GridRange(At(1), At(100));
        var colors = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.ColorScale, sheet, range)!;
        colors.Evaluate(new NumberValue(0)).ColorScale!.Value.Fill.Should().Be(new PresentationRgb(99, 190, 123));
        colors.Evaluate(new NumberValue(50)).ColorScale!.Value.Fill.Should().Be(new PresentationRgb(255, 235, 132));
        colors.Evaluate(new NumberValue(100)).ColorScale!.Value.Fill.Should().Be(new PresentationRgb(248, 105, 107));
        colors.Evaluate(new TextValue("ignore")).ColorScale.Should().BeNull();
        var icons = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.IconSet, sheet, range)!;
        icons.Evaluate(new NumberValue(0)).IconSet!.Value.BucketIndex.Should().Be(0);
        icons.Evaluate(new NumberValue(100)).IconSet!.Value.BucketIndex.Should().Be(2);
        icons.Evaluate(BlankValue.Instance).IconSet.Should().BeNull();
    }

    [Fact]
    public void DataBarsUseTheZeroAxisForNegativeAndPositiveValues()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new NumberValue(-10));
        sheet.SetCell(last, new NumberValue(30));
        var preview = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.DataBars, sheet, new GridRange(first, last))!;
        var negative = preview.Evaluate(new NumberValue(-10)).DataBar!.Value;
        var positive = preview.Evaluate(new NumberValue(30)).DataBar!.Value;
        negative.IsNegative.Should().BeTrue();
        negative.EndFraction.Should().BeApproximately(negative.AxisFraction, .001);
        positive.StartFraction.Should().BeApproximately(positive.AxisFraction, .001);
        negative.AxisFraction.Should().BeApproximately(positive.AxisFraction, .001);
        preview.Evaluate(new TextValue("ignore")).DataBar.Should().BeNull();
    }
    [Fact]
    public void AverageHighlightsUseTheWholeSelectionAndExcludeNonNumericValues()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        CellAddress At(uint row) => new(sheet.Id, row, 1);
        sheet.SetCell(At(1), new NumberValue(0));
        sheet.SetCell(At(2), new TextValue("ignore"));
        sheet.SetCell(At(3), new NumberValue(10));
        sheet.SetCell(At(100), new NumberValue(20));
        sheet.SetCell(At(101), new NumberValue(1000));
        var range = new GridRange(At(1), At(100));
        var above = QuickAnalysisConditionalPreview.Create(
            QuickAnalysisPreviewVisualKind.Highlight, sheet, range, QuickAnalysisConditionalFormatCommand.AboveAverage)!;
        var below = QuickAnalysisConditionalPreview.Create(
            QuickAnalysisPreviewVisualKind.Highlight, sheet, range, QuickAnalysisConditionalFormatCommand.BelowAverage)!;
        above.Evaluate(new NumberValue(20)).HighlightMatches.Should().BeTrue();
        above.Evaluate(new NumberValue(10)).HighlightMatches.Should().BeFalse();
        below.Evaluate(new NumberValue(0)).HighlightMatches.Should().BeTrue();
        below.Evaluate(new NumberValue(10)).HighlightMatches.Should().BeFalse();
        below.Evaluate(new TextValue("ignore")).HighlightMatches.Should().BeFalse();
        below.Evaluate(BlankValue.Instance).HighlightMatches.Should().BeFalse();
    }

}
