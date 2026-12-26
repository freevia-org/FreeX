using FluentAssertions;
using FreeX.App.Presentation.Consolidate;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Consolidate;

public sealed class ConsolidateVariableLabelRangesTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Parse_AllowsDifferentSizesWhenMatchingCategories(bool top, bool left)
    {
        var id = SheetId.New();
        var parsed = ConsolidateDialogPlanner.TryParse(id, "A1:C3; E1:F5", "H1",
            ConsolidateFunction.Sum, top, left, false, out var result, out var issue);

        parsed.Should().BeTrue();
        issue.HasIssue.Should().BeFalse();
        result.SourceRanges.Should().HaveCount(2);
    }

    [Fact]
    public void PositionConsolidation_StillRejectsDifferentSizes()
    {
        var id = SheetId.New();
        ConsolidateDialogPlanner.TryParse(id, "A1:C3; E1:F5", "H1", out _, out var issue)
            .Should().BeFalse();
        issue.Kind.Should().Be(ConsolidateDialogIssueKind.MismatchedSourceSizes);
    }

    [Fact]
    public void Workflow_MatchesUnequalSourcesByLabelAndIgnoresUnlabelledData()
    {
        var workbook = new Workbook("Consolidate");
        var sheet = workbook.AddSheet("Data");
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, new TextValue(""));
        Set(1, 2, new TextValue("Sales"));
        Set(2, 1, new TextValue("North"));
        Set(2, 2, new NumberValue(2));
        Set(1, 4, new TextValue(""));
        Set(1, 5, new TextValue("sales"));
        Set(1, 6, new TextValue("Costs"));
        Set(2, 4, new TextValue("north"));
        Set(2, 5, new NumberValue(3));
        Set(2, 6, new NumberValue(7));
        Set(3, 5, new NumberValue(999)); // no row label
        Set(4, 4, new TextValue("South"));
        Set(4, 5, new NumberValue(11));
        var ranges = new[]
        {
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
            new GridRange(new CellAddress(sheet.Id, 1, 4), new CellAddress(sheet.Id, 4, 6))
        };
        var destination = new CellAddress(sheet.Id, 1, 8);
        var request = new ConsolidateDialogResult(ranges, destination, ConsolidateFunction.Sum,
            UseTopRowLabels: true, UseLeftColumnLabels: true);

        var plan = ConsolidateApplicationWorkflow.Plan(workbook, request, overwriteConfirmed: true);
        plan.CanExecute.Should().BeTrue();
        var edits = plan.ApplyPlan!.Edits;
        edits.Single(e => e.Address == new CellAddress(sheet.Id, 2, 9)).NewCell.Value.Should().Be(new NumberValue(5));
        edits.Single(e => e.Address == new CellAddress(sheet.Id, 2, 10)).NewCell.Value.Should().Be(new NumberValue(7));
        edits.Select(e => e.NewCell.Value).OfType<TextValue>().Select(t => t.Value).Should().NotContain("");

        var outcome = ConsolidateApplicationWorkflow.Execute(plan, factory =>
        {
            var applied = factory().Apply(new TestContext(workbook));
            return new ConsolidateCommandAdapterResult(applied.Success, applied.ErrorMessage);
        });
        outcome.Status.Should().Be(ConsolidateExecutionStatus.Applied);
        sheet.GetValue(2, 9).Should().Be(new NumberValue(5));
        sheet.GetValue(3, 9).Should().Be(new NumberValue(11));
    }

    private sealed class TestContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }
}
