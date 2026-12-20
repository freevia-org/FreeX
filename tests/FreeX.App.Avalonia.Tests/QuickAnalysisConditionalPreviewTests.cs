using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class QuickAnalysisConditionalPreviewTests
{
    [Fact]
    public void TextDateAndDuplicatePreviewsUseWorksheetMatching()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        CellAddress At(uint row) => new(sheet.Id, row, 1);
        sheet.SetCell(At(1), new TextValue("Apple"));
        sheet.SetCell(At(2), new TextValue("APPLE"));
        sheet.SetCell(At(3), new TextValue("pear"));
        sheet.SetCell(At(4), new DateTimeValue(DateTime.Today.ToOADate()));
        sheet.SetCell(At(5), new NumberValue(DateTime.Today.ToOADate()));
        var range = new GridRange(At(1), At(6));
        QuickAnalysisConditionalPreview Preview(QuickAnalysisConditionalFormatCommand command) =>
            QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.Highlight, sheet, range, command)!;
        var text = Preview(QuickAnalysisConditionalFormatCommand.TextContains);
        text.Evaluate(new TextValue("Apple")).HighlightMatches.Should().BeTrue();
        text.Evaluate(new TextValue("pear")).HighlightMatches.Should().BeTrue();
        text.Evaluate(new TextValue("fig")).HighlightMatches.Should().BeFalse();
        var date = Preview(QuickAnalysisConditionalFormatCommand.DateOccurring);
        date.Evaluate(new DateTimeValue(DateTime.Today.ToOADate())).HighlightMatches.Should().BeTrue();
        date.Evaluate(new NumberValue(DateTime.Today.AddDays(-1).ToOADate())).HighlightMatches.Should().BeFalse();
        var duplicates = Preview(QuickAnalysisConditionalFormatCommand.DuplicateValues);
        duplicates.Evaluate(new TextValue("apple")).HighlightMatches.Should().BeTrue();
        duplicates.Evaluate(new TextValue("pear")).HighlightMatches.Should().BeFalse();
        duplicates.Evaluate(new NumberValue(DateTime.Today.ToOADate())).HighlightMatches.Should().BeTrue();
        duplicates.Evaluate(BlankValue.Instance).HighlightMatches.Should().BeFalse();
    }

    [Fact]
    public void HighlightStyleMatchesTheAppliedPresetAndReturnsACopy()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(1));
        var range = new GridRange(address, address);
        var preview = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.Highlight,
            sheet, range, QuickAnalysisConditionalFormatCommand.GreaterThan)!;
        var expected = ConditionalFormatPresetFactory.BuildRule(ConditionalFormatPreset.HighlightGreaterThan, range).FormatIfTrue!;
        var style = preview.HighlightStyle!;
        style.FillColor.Should().Be(expected.FillColor);
        style.FontColor.Should().Be(expected.FontColor);
        style.Bold.Should().Be(expected.Bold);
        style.FillColor = null;
        preview.HighlightStyle!.FillColor.Should().Be(expected.FillColor);
    }

    [Theory]
    [InlineData(QuickAnalysisConditionalFormatCommand.GreaterThan, -1, false)]
    [InlineData(QuickAnalysisConditionalFormatCommand.GreaterThan, 0, false)]
    [InlineData(QuickAnalysisConditionalFormatCommand.GreaterThan, 1, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.LessThan, -1, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.EqualTo, 0, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.Between, 101, false)]
    [InlineData(QuickAnalysisConditionalFormatCommand.Between, 50, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.AboveAverage, 20, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.BelowAverage, -10, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.Top10Percent, 20, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.Bottom10Percent, -10, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.Bottom10Items, 20, true)]
    [InlineData(QuickAnalysisConditionalFormatCommand.Bottom10Items, 30, false)]
    public void NumericHighlightsEvaluateThePreset(QuickAnalysisConditionalFormatCommand command, double value, bool matches)
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        var first = new CellAddress(sheet.Id, 1, 1);
        for (uint row = 1; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue((row - 1) * 10d - 10));
        var preview = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.Highlight,
            sheet, new GridRange(first, new CellAddress(sheet.Id, 4, 1)), command)!;
        preview.Evaluate(new NumberValue(value)).HighlightMatches.Should().Be(matches);
        preview.Evaluate(new TextValue("ignore")).HighlightMatches.Should().BeFalse();
    }

    [Fact]
    public void PercentageRanksUseTheFullSelectionAndIncludeTies()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        for (uint row = 1; row <= 20; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(Math.Min(row, 19)));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 20, 1));
        var top = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.Highlight, sheet, range,
            QuickAnalysisConditionalFormatCommand.Top10Percent)!;
        top.Evaluate(new NumberValue(19)).HighlightMatches.Should().BeTrue();
        top.Evaluate(new NumberValue(18)).HighlightMatches.Should().BeFalse();
        var bottom = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.Highlight, sheet, range,
            QuickAnalysisConditionalFormatCommand.Bottom10Percent)!;
        bottom.Evaluate(new NumberValue(2)).HighlightMatches.Should().BeTrue();
        bottom.Evaluate(new NumberValue(3)).HighlightMatches.Should().BeFalse();
    }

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
    public void DataBarsFollowRightToLeftSheetDirection()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new NumberValue(-10));
        sheet.SetCell(last, new NumberValue(30));
        var range = new GridRange(first, last);
        var left = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.DataBars, sheet, range)!;
        sheet.IsRightToLeft = true;
        var right = QuickAnalysisConditionalPreview.Create(QuickAnalysisPreviewVisualKind.DataBars, sheet, range)!;
        foreach (var value in new[] { -10d, 30d })
        {
            var a = left.Evaluate(new NumberValue(value)).DataBar!.Value;
            var b = right.Evaluate(new NumberValue(value)).DataBar!.Value;
            b.IsRightToLeft.Should().BeTrue();
            b.StartFraction.Should().BeApproximately(1 - a.EndFraction, .001);
            b.EndFraction.Should().BeApproximately(1 - a.StartFraction, .001);
            b.AxisFraction.Should().BeApproximately(1 - a.AxisFraction, .001);
            b.Gradient.Should().Be(a.Gradient);
            b.FillColor.Should().Be(a.FillColor);
        }
    }

    [Fact]
    public void TopTenHighlightsIncludeTiesAcrossTheWholeSelection()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        CellAddress At(uint row) => new(sheet.Id, row, 1);
        for (uint row = 1; row <= 11; row++)
            sheet.SetCell(At(row), new NumberValue(Math.Max(2, row)));
        sheet.SetCell(At(12), new TextValue("ignore"));
        sheet.SetCell(At(13), new NumberValue(1000));
        var range = new GridRange(At(1), At(12));
        var preview = QuickAnalysisConditionalPreview.Create(
            QuickAnalysisPreviewVisualKind.Highlight, sheet, range, QuickAnalysisConditionalFormatCommand.Top10Items)!;
        preview.Evaluate(new NumberValue(2)).HighlightMatches.Should().BeTrue("the cutoff includes ties");
        preview.Evaluate(new NumberValue(1)).HighlightMatches.Should().BeFalse();
        preview.Evaluate(new NumberValue(11)).HighlightMatches.Should().BeTrue();
        preview.Evaluate(new TextValue("ignore")).HighlightMatches.Should().BeFalse();
        preview.Evaluate(BlankValue.Instance).HighlightMatches.Should().BeFalse();
    }

}
