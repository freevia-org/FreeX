using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Auto Outline expectations measured against real Excel (Range.AutoOutline via COM).</summary>
public class AutoOutlineCommandTests
{
    private static (Sheet Sheet, ICommandContext Ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (sheet, new TestCommandContext(wb));
    }

    private static void N(Sheet s, uint r, uint c, double v) => s.SetCell(new CellAddress(s.Id, r, c), new NumberValue(v));
    private static void F(Sheet s, uint r, uint c, string f) => s.SetFormula(new CellAddress(s.Id, r, c), f);

    // Excel level = dictionary depth + 1; compare as Excel levels.
    private static string Rows(Sheet s, uint n) =>
        string.Join(",", Enumerable.Range(1, (int)n).Select(r => (s.RowOutlineLevels.TryGetValue((uint)r, out var l) ? l : 0) + 1));

    private static string Cols(Sheet s, uint n) =>
        string.Join(",", Enumerable.Range(1, (int)n).Select(c => (s.ColOutlineLevels.TryGetValue((uint)c, out var l) ? l : 0) + 1));

    [Fact]
    public void ReplacingCollapsedOutline_KeepsDetailRowsHidden()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        new AutoOutlineCommand(s.Id).Apply(ctx).Success.Should().BeTrue();
        foreach (var r in new uint[] { 1, 2, 3 }) s.GroupHiddenRows.Add(r);
        s.CollapsedAnchorRows.Add(4);

        new AutoOutlineCommand(s.Id).Apply(ctx).Success.Should().BeTrue();

        s.GroupHiddenRows.Should().BeEquivalentTo(new uint[] { 1, 2, 3 });
        s.CollapsedAnchorRows.Should().BeEquivalentTo(new uint[] { 4 });
    }

    [Fact]
    public void Subtotals_AndGrandTotalOfSubtotals_NestThreeLevels()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        for (uint r = 5; r <= 7; r++) N(s, r, 1, r);
        F(s, 8, 1, "SUM(A5:A7)");
        F(s, 9, 1, "A4+A8");

        new AutoOutlineCommand(s.Id).Apply(ctx).Success.Should().BeTrue();

        Rows(s, 11).Should().Be("3,3,3,2,3,3,3,2,1,1,1");
    }

    [Fact]
    public void GrandTotalRangeCoveringSubtotals_NestsLikeExcel()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        for (uint r = 5; r <= 7; r++) N(s, r, 1, r);
        F(s, 8, 1, "SUM(A5:A7)");
        F(s, 9, 1, "SUM(A1:A8)");

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 11).Should().Be("3,3,3,2,3,3,3,2,1,1,1");
    }

    [Fact]
    public void SubtotalReferencedWithAdditionalRange_ExtendsOverReferencedDetail()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        N(s, 6, 1, 6); N(s, 7, 1, 7);
        F(s, 8, 1, "SUM(A4,A6:A7)");

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 10).Should().Be("3,3,3,2,2,2,2,1,1,1");
    }

    [Fact]
    public void ColumnSummary_GroupsDetailColumns()
    {
        var (s, ctx) = Setup();
        for (uint c = 1; c <= 3; c++) { N(s, 1, c, 1); N(s, 2, c, 2); }
        F(s, 1, 4, "SUM(A1:C1)");
        F(s, 2, 4, "SUM(A2:C2)");

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Cols(s, 6).Should().Be("2,2,2,1,1,1");
        Rows(s, 4).Should().Be("1,1,1,1");
    }

    [Fact]
    public void RowsAndColumns_AreOutlinedTogether()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 2; r++) for (uint c = 1; c <= 3; c++) N(s, r, c, 1);
        F(s, 1, 4, "SUM(A1:C1)");
        F(s, 2, 4, "SUM(A2:C2)");
        foreach (var (c, name) in new[] { (1u, "A"), (2u, "B"), (3u, "C"), (4u, "D") })
            F(s, 3, c, $"SUM({name}1:{name}2)");

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 5).Should().Be("2,2,1,1,1");
        Cols(s, 6).Should().Be("2,2,2,1,1,1");
    }

    [Fact]
    public void SummaryAboveDetail_FlipsSummaryBelowSetting()
    {
        var (s, ctx) = Setup();
        F(s, 1, 1, "SUM(A2:A4)");
        for (uint r = 2; r <= 4; r++) N(s, r, 1, r);

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 6).Should().Be("1,2,2,2,1,1");
        s.OutlineSummaryBelow.Should().BeFalse();
    }

    [Fact]
    public void SummaryLeftOfDetail_FlipsSummaryRightSetting()
    {
        var (s, ctx) = Setup();
        F(s, 1, 1, "SUM(B1:D1)");
        for (uint c = 2; c <= 4; c++) N(s, 1, c, c);

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Cols(s, 6).Should().Be("1,2,2,2,1,1");
        s.OutlineSummaryRight.Should().BeFalse();
    }

    [Fact]
    public void FirstSummaryFixesDirection_OppositeOnesAreIgnored()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        F(s, 6, 1, "SUM(A7:A9)");
        for (uint r = 7; r <= 9; r++) N(s, r, 1, r);

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 10).Should().Be("2,2,2,1,1,1,1,1,1,1");
    }

    [Fact]
    public void GapBetweenDetailAndSummary_IsIncludedInGroup()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 10, 1, "SUM(A1:A3)");

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 12).Should().Be("2,2,2,2,2,2,2,2,2,1,1,1");
    }

    [Fact]
    public void NonQualifyingFormulas_FailWithExcelMessage()
    {
        var (s, ctx) = Setup();
        N(s, 1, 1, 1);
        F(s, 2, 1, "A1*2");            // single reference
        F(s, 4, 2, "SUM(A1:A3)");      // different column than the summary
        F(s, 5, 1, "SUM(A1:B3)");      // range wider than one column
        F(s, 6, 1, "SUM(A1:A1)");      // single-cell range

        var outcome = new AutoOutlineCommand(s.Id).Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Be("Cannot create an outline.");
        s.RowOutlineLevels.Should().BeEmpty();
    }

    [Fact]
    public void SheetWithoutFormulas_Fails()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);

        new AutoOutlineCommand(s.Id).Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void ExistingOutline_IsReplaced()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        new GroupRowsCommand(s.Id, 8, 10, 1).Apply(ctx);

        new AutoOutlineCommand(s.Id).Apply(ctx);

        Rows(s, 11).Should().Be("2,2,2,1,1,1,1,1,1,1,1");
    }

    [Fact]
    public void RangeSelection_OnlyOutlinesFormulasInsideIt()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        for (uint r = 6; r <= 8; r++) N(s, r, 1, r);
        F(s, 9, 1, "SUM(A6:A8)");
        var scope = new GridRange(new CellAddress(s.Id, 1, 1), new CellAddress(s.Id, 4, 1));

        new AutoOutlineCommand(s.Id, scope).Apply(ctx);

        Rows(s, 11).Should().Be("2,2,2,1,1,1,1,1,1,1,1");
    }

    [Fact]
    public void SingleCellSelection_MeansWholeSheet()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        var cell = new CellAddress(s.Id, 4, 1);

        new AutoOutlineCommand(s.Id, new GridRange(cell, cell)).Apply(ctx);

        Rows(s, 5).Should().Be("2,2,2,1,1");
    }

    [Fact]
    public void Revert_RestoresOutlineAndDirection()
    {
        var (s, ctx) = Setup();
        F(s, 1, 1, "SUM(A2:A4)");
        for (uint r = 2; r <= 4; r++) N(s, r, 1, r);
        new GroupRowsCommand(s.Id, 8, 10, 1).Apply(ctx);
        var command = new AutoOutlineCommand(s.Id);

        command.Apply(ctx);
        command.Revert(ctx);

        Rows(s, 10).Should().Be("1,1,1,1,1,1,1,2,2,2");
        s.OutlineSummaryBelow.Should().BeNull();
    }

    [Fact]
    public void ProtectedSheet_IsRejected()
    {
        var (s, ctx) = Setup();
        for (uint r = 1; r <= 3; r++) N(s, r, 1, r);
        F(s, 4, 1, "SUM(A1:A3)");
        s.ProtectionPermissions.Clear();
        s.IsProtected = true;

        new AutoOutlineCommand(s.Id).Apply(ctx).Success.Should().BeFalse();
        s.RowOutlineLevels.Should().BeEmpty();
    }
}
