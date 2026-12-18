using FluentAssertions;
using FreeX.App.Presentation.DataTools;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PivotUI;

public sealed class SpillAwareSourceLabelsTests
{
    [Fact]
    public void PivotAndSubtotalHeadersAndHyperlinkPrefillUseSpilledValues()
    {
        var workbook = new Workbook();
        var source = workbook.AddSheet("Source");
        var destination = workbook.AddSheet("Pivot");
        var anchor = new CellAddress(source.Id, 1, 1);
        var member = new CellAddress(source.Id, 1, 2);
        source.SetCell(anchor, new TextValue("Region"));
        source.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new TextValue("Region"), new TextValue("Amount") } }, 1, 1));
        var range = new GridRange(anchor, new CellAddress(source.Id, 2, 2));
        var pivot = new PivotTableModel { Name = "P", SourceRange = range, TargetRange = new GridRange(
            new CellAddress(destination.Id, 1, 1), new CellAddress(destination.Id, 3, 3)) };

        PivotSourceContext.ReadHeaders(workbook, pivot).Should().Equal("Region", "Amount");
        SubtotalDialogPlanner.BuildColumnChoices(source, range).Select(c => c.Header)
            .Should().Equal("Region", "Amount");
        HyperlinkDialogPrefill.FromCell(source, member).DisplayText.Should().Be("Amount");
    }
}
