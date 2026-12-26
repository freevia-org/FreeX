using FluentAssertions;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSessionFilterRepeatTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatSort_UsesDestinationSheetAndItsProtection(bool ascending)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var source = session.ActiveSheet;
        var target = session.Workbook.AddSheet("Target");
        var sourceRange = GridRange.Parse("A1:A4", source.Id);
        var targetRange = GridRange.Parse("C1:C4", target.Id);
        foreach (var (sheet, range) in new[] { (source, sourceRange), (target, targetRange) })
        {
            sheet.SetCell(range.Start, new TextValue("Header"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, range.Start.Col), new NumberValue(3));
            sheet.SetCell(new CellAddress(sheet.Id, 3, range.Start.Col), new NumberValue(1));
            sheet.SetCell(range.End, new NumberValue(2));
        }
        var allowed = GridRange.Parse("C2:C4", target.Id);
        target.AllowEditRanges.Add(allowed);
        target.AllowEditRangePasswords[allowed] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        target.IsProtected = true;
        target.ProtectionPermissions.Add(SheetProtectionPermission.Sort);
        var prompts = new List<SheetId>();
        session.AllowEditRangePasswordResolver = (sheet, _) => { prompts.Add(sheet.Id); return "secret"; };

        var result = new AutoFilterDialogResult(
            ascending ? AutoFilterSortDirection.Ascending : AutoFilterSortDirection.Descending, [], "", "");
        var plan = new WorksheetFilterWorkflowSession().PlanDialogResult(source, sourceRange, 0, result);
        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeTrue();
        // Preserve a distinct source value so an accidental second sort is observable.
        source.SetCell(new CellAddress(source.Id, 2, 1), new NumberValue(99));
        session.SelectSheet(target.Id).Should().BeTrue();
        session.SelectRange(targetRange);
        var repeat = session.RepeatLastAction();
        repeat.Success.Should().BeTrue(repeat.ErrorMessage);
        prompts.Should().Equal(target.Id);
        source.GetValue(2, 1).Should().Be(new NumberValue(99));
        target.GetValue(2, 3).Should().Be(new NumberValue(ascending ? 1 : 3));
        session.UndoLastEdit().Success.Should().BeTrue();
        target.GetValue(2, 3).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void RepeatFilter_RejectsSelectionWithoutTheFilterColumn()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var source = session.ActiveSheet;
        var target = session.Workbook.AddSheet("Target");
        source.SetCell(new CellAddress(source.Id, 1, 2), new TextValue("Region"));
        source.SetCell(new CellAddress(source.Id, 2, 2), new TextValue("North"));
        source.SetCell(new CellAddress(source.Id, 3, 2), new TextValue("South"));
        var plan = new WorksheetFilterWorkflowSession().PlanAllowedValues(
            source.Id, GridRange.Parse("A1:B3", source.Id), 1, ["North"]);
        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeTrue();
        session.SelectSheet(target.Id).Should().BeTrue();
        session.SelectRange(GridRange.Parse("C1:C3", target.Id));
        session.RepeatLastAction().Success.Should().BeFalse();
        source.FilterHiddenRows.Should().Contain(3);
        target.FilterHiddenRows.Should().BeEmpty();
    }

    [Fact]
    public void RepeatColorFilter_UsesDestinationFormattingAndPreservesSource()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var source = session.ActiveSheet;
        var target = session.Workbook.AddSheet("Target");
        var first = GridRange.Parse("A1:A3", source.Id);
        var second = GridRange.Parse("C1:C3", target.Id);
        var color = new CellColor(12, 34, 56);
        var style = CellStyle.Default.Clone();
        style.FillColor = color;
        var styleId = session.Workbook.RegisterStyle(style);
        foreach (var (sheet, range, coloredRow) in new[] { (source, first, 2u), (target, second, 3u) })
        {
            sheet.SetCell(range.Start, new TextValue("Header"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, range.Start.Col), new NumberValue(2));
            sheet.SetCell(range.End, new NumberValue(3));
            sheet.GetCell(coloredRow, range.Start.Col)!.StyleId = styleId;
        }
        var result = new AutoFilterDialogResult(AutoFilterSortDirection.None, [], "", "",
            ColorFilter: new(AutoFilterColorFilterKind.CellFillColor, color));
        var plan = new WorksheetFilterWorkflowSession().PlanDialogResult(source, first, 0, result);
        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeTrue();
        session.SelectSheet(target.Id).Should().BeTrue();
        session.SelectRange(second);
        session.RepeatLastAction().Success.Should().BeTrue();
        source.FilterHiddenRows.Should().Contain(3);
        target.FilterHiddenRows.Should().Contain(2);
        target.FilterHiddenRows.Should().NotContain(3);
        session.UndoLastEdit().Success.Should().BeTrue();
        target.FilterHiddenRows.Should().NotContain(2);
        source.FilterHiddenRows.Should().Contain(3);
    }

    [Fact]
    public void RepeatAllowedValues_FiltersDestinationSheet()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var source = session.ActiveSheet;
        var target = session.Workbook.AddSheet("Target");
        var first = GridRange.Parse("A1:A3", source.Id);
        var second = GridRange.Parse("C1:C3", target.Id);
        foreach (var (sheet, range) in new[] { (source, first), (target, second) })
        {
            sheet.SetCell(range.Start, new TextValue("Region"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, range.Start.Col), new TextValue("North"));
            sheet.SetCell(range.End, new TextValue("South"));
        }
        var plan = new WorksheetFilterWorkflowSession().PlanAllowedValues(source.Id, first, 0, ["North"]);
        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeTrue();
        session.SelectSheet(target.Id).Should().BeTrue();
        session.SelectRange(second);
        session.RepeatLastAction().Success.Should().BeTrue();
        source.FilterHiddenRows.Should().Contain(3);
        target.FilterHiddenRows.Should().Contain(3);
        target.ActiveValueFilterColumns.Should().ContainKey(3);
        session.UndoLastEdit().Success.Should().BeTrue();
        target.FilterHiddenRows.Should().NotContain(3);
        source.FilterHiddenRows.Should().Contain(3);
    }
}
