using FreeX.App.Presentation.Filtering;
using FreeX.App.Presentation.QuickAnalysis;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;
using FreeX.App.Presentation.TextToColumns;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.App.Presentation.Consolidate;
using FreeX.Core.Calc.AnalysisToolPak;

namespace FreeX.App.Services.Tests;

public sealed class ProtectedRangeEditTests
{
    [Fact]
    public void RepeatClearContents_ReauthorizesTheNewProtectedRange()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.IsProtected = false;
        sheet.SetCell(range.Start, new NumberValue(1));
        sheet.SetCell(range.End, new NumberValue(2));
        session.SelectCell(range.Start);
        session.ClearSelectedRangeContents().Success.Should().BeTrue();
        sheet.IsProtected = true;
        session.SelectCell(range.End);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, _) =>
        {
            prompts++;
            return null;
        };
        session.RepeatLastAction().Success.Should().BeFalse();
        prompts.Should().Be(1);
        sheet.GetValue(range.End).Should().Be(new NumberValue(2));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("wrong", false)]
    [InlineData("secret", true)]
    public void Import_RequestsPasswordsForWrittenAndClearedCellsOnly(string? secondPassword, bool succeeds)
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        var a1 = GridRange.Parse("A1:A1", sheet.Id);
        var b2 = GridRange.Parse("B2:B2", sheet.Id);
        var c1 = GridRange.Parse("C1:C1", sheet.Id);
        foreach (var range in new[] { a1, b2, c1 })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        }
        foreach (var address in GridRange.Parse("A1:B2", sheet.Id).AllCells())
            sheet.SetCell(address, new NumberValue(1));
        foreach (var address in new[] { new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, 2, 1) })
            sheet.GetCell(address)!.StyleId = session.Workbook.RegisterStyle(new CellStyle { Locked = false });

        var source = new Workbook("Source").AddSheet("Data");
        source.SetCell(new CellAddress(source.Id, 1, 1), new NumberValue(9));
        var metadata = new WorksheetTextImportSource(1, 1, "/data/source.csv", "Comma", "Utf8",
            null, false, null, null, null, 1, 1);
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) =>
        {
            prompts.Add(range);
            return range == b2 ? secondPassword : "secret";
        };

        var result = session.ExecuteImportCommand(
            new ImportSheetCommand(sheet.Id, a1.Start, source, (2, 2)),
            new SetWorksheetTextImportSourceCommand(sheet.Id, metadata));

        result.Success.Should().Be(succeeds, result.ErrorMessage);
        prompts.Should().Equal(a1, b2);
        if (succeeds)
        {
            sheet.GetValue(a1.Start).Should().Be(new NumberValue(9));
            sheet.GetValue(b2.Start).Should().Be(BlankValue.Instance);
            sheet.TextImportSources.Should().ContainSingle();
            session.UndoLastEdit().Success.Should().BeTrue();
        }
        else
            sheet.TextImportSources.Should().BeEmpty();

        sheet.GetValue(a1.Start).Should().Be(new NumberValue(1));
        sheet.GetValue(b2.Start).Should().Be(new NumberValue(1));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("wrong", false)]
    [InlineData("secret", true)]
    public void GoalSeek_RequestsChangingCellPasswordBeforeSolving(string? password, bool succeeds)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var range = GridRange.Parse("A1:B1", sheet.Id);
        sheet.SetCell(range.Start, new NumberValue(1));
        var setCell = new CellAddress(sheet.Id, 1, 3);
        sheet.SetFormula(setCell, "A1*3");
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        sheet.IsProtected = true;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false), 240, 320);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            requested.Should().Be(range);
            prompts++;
            return password;
        };

        var proposal = session.FindGoalSeekProposal(new GoalSeekRequest(setCell, 12, range.Start));
        proposal.Success.Should().Be(succeeds);
        prompts.Should().Be(1);
        if (succeeds)
        {
            session.ApplyGoalSeekProposal(proposal).Success.Should().BeTrue();
            prompts.Should().Be(1);
            sheet.GetValue(range.Start.Row, range.Start.Col).Should().BeOfType<NumberValue>()
                .Which.Value.Should().BeApproximately(4, 1e-4);
            session.UndoLastEdit().Success.Should().BeTrue();
        }
        else
        {
            sheet.UnlockedAllowEditRanges.Should().BeEmpty();
            session.IsDirty.Should().BeFalse();
            session.CanUndo.Should().BeFalse();
        }
        sheet.GetValue(range.Start.Row, range.Start.Col).Should().Be(new NumberValue(1));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("wrong", false)]
    [InlineData("secret", true)]
    public void DataTable_RequestsOnlyOutputRangePassword(string? password, bool succeeds)
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        var output = GridRange.Parse("C3:D4", sheet.Id);
        var header = GridRange.Parse("B2:D2", sheet.Id);
        foreach (var range in new[] { output, header })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        }
        var input = new CellAddress(sheet.Id, 1, 7);
        var formula = new CellAddress(sheet.Id, 2, 3);
        sheet.SetCell(input, new NumberValue(2));
        sheet.SetFormula(formula, "G1*2");
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(4));
        var plan = new DataTablePlan(DataTablePlanMode.OneVariable, GridRange.Parse("B2:D4", sheet.Id),
            formula, DataTableInputOrientation.Column, null, input, output);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            requested.Should().Be(output);
            prompts++;
            return password;
        };

        var result = session.ExecuteDataTablePlan(plan);
        result.Success.Should().Be(succeeds, result.ErrorMessage);
        prompts.Should().Be(1);
        if (succeeds)
        {
            session.UndoLastEdit().Success.Should().BeTrue();
            session.RedoLastEdit().Success.Should().BeTrue();
        }
        else
        {
            sheet.GetCell(output.Start).Should().BeNull();
            session.IsDirty.Should().BeFalse();
            session.CanUndo.Should().BeFalse();
        }
        sheet.UnlockedAllowEditRanges.Should().NotContain(header);
    }

    [Theory]
    [InlineData("secret", true)]
    [InlineData("wrong", false)]
    [InlineData(null, false)]
    public void ClearAll_UnlocksEditableCellsBeforeClearing(string? password, bool succeeds)
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);
        sheet.SetCell(range.Start, new TextValue("keep until authorized"));
        sheet.Hyperlinks[range.Start] = "https://example.com";
        session.SelectRange(range);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            requested.Should().Be(range);
            prompts++;
            return password;
        };

        var result = session.ClearSelectedRangeAll();
        result.Success.Should().Be(succeeds, result.ErrorMessage);
        prompts.Should().Be(1);
        if (succeeds)
        {
            sheet.GetValue(range.Start.Row, range.Start.Col).Should().Be(BlankValue.Instance);
            sheet.Hyperlinks.Should().NotContainKey(range.Start);
            session.UndoLastEdit().Success.Should().BeTrue();
        }
        sheet.GetValue(range.Start.Row, range.Start.Col).Should().Be(new TextValue("keep until authorized"));
        sheet.Hyperlinks[range.Start].Should().Be("https://example.com");
    }

    [Fact]
    public void ClearAll_WithProtectedValidation_DoesNotRequestAnIneffectivePassword()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);
        sheet.DataValidations.Add(new DataValidation { AppliesTo = range, Type = DvType.List, Formula1 = "Yes,No" });
        sheet.SetCell(range.Start, new TextValue("unchanged"));
        session.SelectRange(range);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, _) => { prompts++; return "secret"; };

        session.ClearSelectedRangeAll().Success.Should().BeFalse();
        prompts.Should().Be(0);
        sheet.GetValue(range.Start.Row, range.Start.Col).Should().Be(new TextValue("unchanged"));
        sheet.DataValidations.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearFormatsAndAll_PreserveProtectionFlagsOnProtectedSheets(bool clearAll)
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.FormatCells);
        sheet.SetCell(range.Start, new TextValue("editable"));
        var cell = sheet.GetCell(range.Start)!;
        cell.StyleId = session.Workbook.RegisterStyle(new CellStyle { Bold = true, Locked = false, Hidden = true });
        session.SelectCell(range.Start);
        session.AllowEditRangePasswordResolver = (_, _) => throw new InvalidOperationException("Unlocked cells need no password.");

        var result = clearAll ? session.ClearSelectedRangeAll() : session.ClearSelectedRangeFormats();
        result.Success.Should().BeTrue(result.ErrorMessage);
        var style = session.Workbook.GetStyle(sheet.GetEffectiveStyleId(range.Start.Row, range.Start.Col));
        style.Bold.Should().BeFalse();
        style.Locked.Should().BeFalse();
        style.Hidden.Should().BeTrue();
        session.UndoLastEdit().Success.Should().BeTrue();
        session.Workbook.GetStyle(sheet.GetEffectiveStyleId(range.Start.Row, range.Start.Col)).Bold.Should().BeTrue();
    }

    [Fact]
    public void ReplaceAll_UnlocksOnlyMatchingCellsBeforeChangingAnySheet()
    {
        var (session, first, original) = CreateProtectedSession();
        var second = session.Workbook.AddSheet("Second");
        first.AllowEditRanges.Remove(original);
        first.AllowEditRangePasswords.Remove(original);
        foreach (var sheet in new[] { first, second })
        {
            var match = GridRange.Parse("A1:A1", sheet.Id);
            var unrelated = GridRange.Parse("B1:B1", sheet.Id);
            sheet.IsProtected = true;
            sheet.AllowEditRanges.Add(match);
            sheet.AllowEditRangePasswords[match] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("match");
            sheet.AllowEditRanges.Add(unrelated);
            sheet.AllowEditRangePasswords[unrelated] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("other");
            sheet.SetCell(match.Start, new TextValue("needle"));
            sheet.SetCell(unrelated.Start, new TextValue("unchanged"));
        }

        var prompts = new List<(SheetId, GridRange)>();
        session.AllowEditRangePasswordResolver = (sheet, range) =>
        {
            prompts.Add((sheet.Id, range));
            return sheet == first ? "match" : null;
        };
        session.ReplaceAllValues("needle", "replacement", new FindOptions(FindWithin.Workbook)).Success.Should().BeFalse();
        prompts.Should().Equal((first.Id, GridRange.Parse("A1:A1", first.Id)), (second.Id, GridRange.Parse("A1:A1", second.Id)));
        first.GetValue(1, 1).Should().Be(new TextValue("needle"));
        second.GetValue(1, 1).Should().Be(new TextValue("needle"));

        session.AllowEditRangePasswordResolver = (sheet, range) =>
        {
            sheet.Should().BeSameAs(second);
            range.Should().Be(GridRange.Parse("A1:A1", second.Id));
            return "match";
        };
        var result = session.ReplaceAllValues("needle", "replacement", new FindOptions(FindWithin.Workbook));
        result.Success.Should().BeTrue(result.ErrorMessage);
        result.ReplacedCount.Should().Be(2);
        first.GetValue(1, 1).Should().Be(new TextValue("replacement"));
        second.GetValue(1, 1).Should().Be(new TextValue("replacement"));
        session.UndoLastEdit().Success.Should().BeTrue();
        first.GetValue(1, 1).Should().Be(new TextValue("needle"));
        second.GetValue(1, 1).Should().Be(new TextValue("needle"));
    }

    [Theory]
    [InlineData("total.sum", "C1:C2", "G5:G6", "SUM(A1:B1)")]
    [InlineData("total.sum.row", "A3:B3", "E7:F7", "SUM(A1:A2)")]
    public void QuickAnalysisTotals_UnlocksOnlyDestinationsBeforeEditing(
        string itemId, string firstDestination, string secondDestination, string formula)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var first = GridRange.Parse("A1:B2", sheet.Id);
        var second = GridRange.Parse("E5:F6", sheet.Id);
        var sourcePasswordRange = first;
        var firstTarget = GridRange.Parse(firstDestination, sheet.Id);
        var secondTarget = GridRange.Parse(secondDestination, sheet.Id);
        sheet.IsProtected = true;
        foreach (var (range, password) in new[] { (sourcePasswordRange, "source"), (firstTarget, "first"), (secondTarget, "second") })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash(password);
        }
        foreach (var address in first.AllCells().Concat(second.AllCells()))
            sheet.SetCell(address, new NumberValue(1));
        session.SelectRanges(first, [first, second]);

        var plan = new QuickAnalysisShellSession().PlanOpen(sheet, first, QuickAnalysisShellCapabilities.DialogBacked);
        var operation = QuickAnalysisHostOperationPlanner.Plan(plan.ShellPlan.AllItems().Single(item => item.Id == itemId));
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) =>
        {
            prompts.Add(range);
            return range == firstTarget ? "first" : null;
        };
        var canceled = session.ExecuteQuickAnalysisTotal(operation);
        canceled.Success.Should().BeFalse();
        prompts.Should().Equal(firstTarget, secondTarget);
        sheet.GetCell(firstTarget.Start).Should().BeNull();
        session.CanUndo.Should().BeFalse();

        session.AllowEditRangePasswordResolver = (_, range) =>
        {
            range.Should().Be(secondTarget);
            return "second";
        };
        var result = session.ExecuteQuickAnalysisTotal(operation);
        result.Success.Should().BeTrue(result.ErrorMessage);
        sheet.GetCell(firstTarget.Start)!.FormulaText.Should().Be(formula);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetCell(firstTarget.Start).Should().BeNull();
    }

    [Fact]
    public void ReplaceNext_CanceledPasswordLeavesMatchUnchanged()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.SetCell(range.Start, new TextValue("needle"));
        session.AllowEditRangePasswordResolver = (_, requested) => { requested.Should().Be(range); return null; };
        session.ReplaceNextValue("needle", "replacement").Success.Should().BeFalse();
        sheet.GetValue(range.Start).Should().Be(new TextValue("needle"));
        session.AllowEditRangePasswordResolver = (_, _) => "secret";
        var result = session.ReplaceNextValue("needle", "replacement");
        result.Success.Should().BeTrue(result.ErrorMessage);
        sheet.GetValue(range.Start).Should().Be(new TextValue("replacement"));
    }

    [Fact]
    public void GroupedAutoSum_UnlocksOnlyTotalsBeforeWritingAnySheet()
    {
        var (session, first, original) = CreateProtectedSession();
        var second = session.Workbook.AddSheet("Second");
        first.AllowEditRanges.Remove(original);
        first.AllowEditRangePasswords.Remove(original);
        foreach (var sheet in new[] { first, second })
        {
            var source = GridRange.Parse("A1:B2", sheet.Id);
            var totals = GridRange.Parse("A3:B3", sheet.Id);
            sheet.IsProtected = true;
            sheet.AllowEditRanges.Add(source);
            sheet.AllowEditRangePasswords[source] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("source");
            sheet.AllowEditRanges.Add(totals);
            sheet.AllowEditRangePasswords[totals] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("totals");
            foreach (var address in source.AllCells())
                sheet.SetCell(address, new NumberValue(1));
        }

        session.SelectAllVisibleSheets();
        session.SelectRange(GridRange.Parse("A3:B3", first.Id));
        var prompts = new List<(SheetId, GridRange)>();
        session.AllowEditRangePasswordResolver = (sheet, range) =>
        {
            prompts.Add((sheet.Id, range));
            return sheet == first ? "totals" : null;
        };
        session.InsertAutoSumFormula("SUM").Success.Should().BeFalse();
        prompts.Should().Equal((first.Id, GridRange.Parse("A3:B3", first.Id)),
            (second.Id, GridRange.Parse("A3:B3", second.Id)));
        first.GetCell(new CellAddress(first.Id, 3, 1)).Should().BeNull();
        second.GetCell(new CellAddress(second.Id, 3, 1)).Should().BeNull();

        session.AllowEditRangePasswordResolver = (sheet, range) =>
        {
            sheet.Should().BeSameAs(second);
            range.Should().Be(GridRange.Parse("A3:B3", second.Id));
            return "totals";
        };
        var result = session.InsertAutoSumFormula("SUM");
        result.Success.Should().BeTrue(result.ErrorMessage);
        foreach (var sheet in new[] { first, second })
        {
            sheet.GetCell(new CellAddress(sheet.Id, 3, 1))!.FormulaText.Should().Be("SUM(A1:A2)");
            sheet.GetCell(new CellAddress(sheet.Id, 3, 2))!.FormulaText.Should().Be("SUM(B1:B2)");
        }
        session.UndoLastEdit().Success.Should().BeTrue();
        first.GetCell(new CellAddress(first.Id, 3, 1)).Should().BeNull();
        second.GetCell(new CellAddress(second.Id, 3, 1)).Should().BeNull();
    }

    [Fact]
    public void DataAnalysisChart_RequiresObjectPermissionAndUnlockedOutput()
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        var output = GridRange.Parse("C1:D20", sheet.Id);
        sheet.AllowEditRanges.Add(output);
        sheet.AllowEditRangePasswords[output] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        for (uint row = 1; row <= 5; row++) sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.MovingAverage)
        { InputRange = "A1:A5", Interval = "2", OutputRange = "C1", ChartOutput = true });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, _) => { prompts++; return "secret"; };
        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeFalse();
        prompts.Should().Be(0);
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.EditObjects);
        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.Charts.Should().NotBeEmpty();
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Charts.Should().BeEmpty();
    }

    [Fact]
    public void GroupedSort_AuthorizesEverySheetBeforeChangingAnyRows()
    {
        var (session, first, original) = CreateProtectedSession();
        var second = session.Workbook.AddSheet("Second");
        first.AllowEditRanges.Remove(original);
        first.AllowEditRangePasswords.Remove(original);
        foreach (var sheet in new[] { first, second })
        {
            var range = GridRange.Parse("A1:A2", sheet.Id);
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
            sheet.IsProtected = true;
            sheet.ProtectionPermissions.Add(SheetProtectionPermission.Sort);
            sheet.SetCell(range.Start, new NumberValue(2));
            sheet.SetCell(range.End, new NumberValue(1));
        }
        session.SelectAllVisibleSheets();
        session.SelectRange(GridRange.Parse("A1:A2", first.Id));
        var prompted = new List<SheetId>();
        session.AllowEditRangePasswordResolver = (sheet, _) => { prompted.Add(sheet.Id); return sheet == first ? "secret" : null; };
        session.SortSelectedRange(true).Success.Should().BeFalse();
        prompted.Should().BeEquivalentTo(new[] { first.Id, second.Id });
        first.GetValue(1, 1).Should().Be(new NumberValue(2));
        second.GetValue(1, 1).Should().Be(new NumberValue(2));
        session.AllowEditRangePasswordResolver = (_, _) => "secret";
        session.SortSelectedRange(true).Success.Should().BeTrue();
        first.GetValue(1, 1).Should().Be(new NumberValue(1));
        second.GetValue(1, 1).Should().Be(new NumberValue(1));
    }

    [Fact]
    public void Sort_RequiresSortPermissionAndUnlocksOnlyThePopulatedRange()
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        var range = GridRange.Parse("A1:A3", sheet.Id);
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        sheet.SetCell(range.Start, new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(range.End, new NumberValue(2));
        session.SelectRange(range);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts++; requested.Should().Be(range); return "secret"; };
        session.SortSelectedRange(true).Success.Should().BeFalse();
        prompts.Should().Be(0);

        sheet.ProtectionPermissions.Add(SheetProtectionPermission.Sort);
        session.AllowEditRangePasswordResolver = (_, _) => null;
        session.SortSelectedRange(true).Success.Should().BeFalse();
        sheet.GetValue(1, 1).Should().Be(new NumberValue(3));
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts++; requested.Should().Be(range); return "secret"; };
        session.SortSelectedRange(true).Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.GetValue(1, 1).Should().Be(new NumberValue(1));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(1, 1).Should().Be(new NumberValue(3));
    }

    [Theory]
    [InlineData("ascending")]
    [InlineData("descending")]
    [InlineData("color")]
    [InlineData("icon")]
    public void AutoFilterSort_UnlocksOnlyDataBodyBeforeSorting(string kind)
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        var header = GridRange.Parse("A1:A1", sheet.Id);
        var data = GridRange.Parse("A2:A4", sheet.Id);
        foreach (var range in new[] { header, data })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        }
        sheet.SetCell(header.Start, new TextValue("Header"));
        sheet.SetCell(data.Start, new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(1));
        sheet.SetCell(data.End, new NumberValue(2));
        var rangeWithHeader = GridRange.Parse("A1:A4", sheet.Id);
        var result = kind switch
        {
            "ascending" => new AutoFilterDialogResult(AutoFilterSortDirection.Ascending, [], "", ""),
            "descending" => new AutoFilterDialogResult(AutoFilterSortDirection.Descending, [], "", ""),
            "color" => new AutoFilterDialogResult(AutoFilterSortDirection.None, [], "", "",
                SortByColorFilter: new(AutoFilterColorFilterKind.CellFillColor, new CellColor(12, 34, 56))),
            _ => new AutoFilterDialogResult(AutoFilterSortDirection.None, [], "", "",
                SortByIconFilter: new("3Arrows", 0))
        };
        var plan = new WorksheetFilterWorkflowSession().PlanDialogResult(sheet, rangeWithHeader, 0, result);
        plan.Success.Should().BeTrue();
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) => { prompts.Add(range); return null; };

        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeFalse();
        prompts.Should().BeEmpty();
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.Sort);
        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeFalse();
        prompts.Should().Equal(data);
        sheet.GetValue(data.Start).Should().Be(new NumberValue(3));

        session.AllowEditRangePasswordResolver = (_, range) => { prompts.Add(range); return "secret"; };
        var sorted = session.ExecuteWorksheetFilterMutationPlan(plan);
        sorted.Success.Should().BeTrue(sorted.ErrorMessage);
        prompts.Should().Equal(data, data);
        sheet.GetValue(header.Start).Should().Be(new TextValue("Header"));
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(data.Start).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void AutoFilterSort_RepeatRechecksTheNewDataBody()
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.Sort);
        var first = GridRange.Parse("A2:A4", sheet.Id);
        var second = GridRange.Parse("C2:C4", sheet.Id);
        foreach (var range in new[] { first, second })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
            sheet.SetCell(range.Start, new NumberValue(3));
            sheet.SetCell(new CellAddress(sheet.Id, 3, range.Start.Col), new NumberValue(1));
            sheet.SetCell(range.End, new NumberValue(2));
        }
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) => { prompts.Add(range); return range == first ? "secret" : "wrong"; };
        var plan = new WorksheetFilterWorkflowSession().PlanDialogResult(
            sheet, GridRange.Parse("A1:A4", sheet.Id), 0,
            new AutoFilterDialogResult(AutoFilterSortDirection.Ascending, [], "", ""));
        session.ExecuteWorksheetFilterMutationPlan(plan).Success.Should().BeTrue();
        session.SelectRange(GridRange.Parse("C1:C4", sheet.Id));
        session.RepeatLastAction().Success.Should().BeFalse();
        prompts.Should().Equal(first, second);
        sheet.GetValue(second.Start).Should().Be(new NumberValue(3));
    }

    [Fact]
    public void Consolidate_UnlocksOnlyDestinationBeforeWriting()
    {
        var (session, sheet, destination) = CreateProtectedSession();
        var source = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(source, new NumberValue(12));
        var request = new ConsolidateDialogResult([new GridRange(source, source)], destination.Start, ConsolidateFunction.Sum);
        var plan = ConsolidateApplicationWorkflow.Plan(session.Workbook, request, overwriteConfirmed: true);
        plan.CanExecute.Should().BeTrue();
        IWorkbookCommand CreateCommand() => new ConsolidateCommand(request.SourceRanges, request.DestinationCell,
            request.Function, request.UseTopRowLabels, request.UseLeftColumnLabels, request.CreateLinksToSourceData);
        session.AllowEditRangePasswordResolver = (_, _) => null;
        session.ExecuteConsolidate(plan.ApplyPlan!, CreateCommand).Success.Should().BeFalse();
        sheet.GetCell(destination.Start).Should().BeNull();
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, range) => { prompts++; range.Should().Be(destination); return "secret"; };
        session.ExecuteConsolidate(plan.ApplyPlan!, CreateCommand).Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.GetValue(1, 1).Should().Be(new NumberValue(12));
    }

    [Fact]
    public void TextToColumns_UnlocksDestinationsWithoutPromptingForSource()
    {
        var (session, sheet, destination) = CreateProtectedSession();
        var sourceAddress = new CellAddress(sheet.Id, 2, 1);
        var source = new GridRange(sourceAddress, sourceAddress);
        sheet.SetCell(source.Start, new TextValue("East,12"));
        var options = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",", Destination: destination.Start);
        session.AllowEditRangePasswordResolver = (_, requested) => { requested.Should().Be(destination); return null; };
        session.ExecuteTextToColumns(source, options).Success.Should().BeFalse();
        sheet.GetCell(destination.Start).Should().BeNull();

        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts++; requested.Should().Be(destination); return "secret"; };
        session.ExecuteTextToColumns(source, options).Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.GetValue(1, 1).Should().Be(new TextValue("East"));
        sheet.GetValue(1, 2).Should().Be(new NumberValue(12));
        sheet.GetValue(2, 1).Should().Be(new TextValue("East,12"));
    }

    [Fact]
    public void DataAnalysis_UnlocksOutputSheetRangeBeforeWriting()
    {
        var (session, sheet, original) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(original);
        sheet.AllowEditRangePasswords.Remove(original);
        var output = GridRange.Parse("C1:D15", sheet.Id);
        sheet.AllowEditRanges.Add(output);
        sheet.AllowEditRangePasswords[output] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Sales"));
        for (uint row = 2; row <= 5; row++) sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
        var plan = DataAnalysisPlanner.CreatePlan(session.Workbook, sheet.Id, new DataAnalysisRequest(AnalysisToolKind.DescriptiveStatistics)
        { InputRange = "A1:A5", Labels = true, SummaryStatistics = true, OutputRange = "C1" });
        plan.IsReady.Should().BeTrue(plan.ErrorMessage);
        session.AllowEditRangePasswordResolver = (_, _) => "wrong";
        session.ExecuteDataAnalysisPlan(plan).Success.Should().BeFalse();
        sheet.GetCell(output.Start).Should().BeNull();
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts++; requested.Should().Be(output); return "secret"; };
        var result = session.ExecuteDataAnalysisPlan(plan);
        result.Success.Should().BeTrue(result.ErrorMessage);
        prompts.Should().Be(1);
        sheet.GetValue(1, 3).Should().Be(new TextValue("Sales"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public void Entry_DoesNotChangeLockedCellWhenPasswordIsCanceledOrIncorrect(string? password)
    {
        var (session, sheet, range) = CreateProtectedSession();
        session.AllowEditRangePasswordResolver = (_, _) => password;

        var result = session.CommitCellText("new");

        result.Success.Should().BeFalse();
        sheet.GetCell(range.Start).Should().BeNull();
        sheet.UnlockedAllowEditRanges.Should().BeEmpty();
    }

    [Fact]
    public void Entry_UnlocksRangeForSessionAndDoesNotPromptAgain()
    {
        var (session, sheet, range) = CreateProtectedSession();
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (promptSheet, promptRange) =>
        {
            promptSheet.Should().BeSameAs(sheet);
            promptRange.Should().Be(range);
            prompts++;
            return "secret";
        };

        session.CommitCellText("first").Success.Should().BeTrue();
        session.SelectCell(range.End);
        session.CommitCellText("second").Success.Should().BeTrue();

        prompts.Should().Be(1);
        sheet.UnlockedAllowEditRanges.Should().Contain(range);
        sheet.GetCell(range.End)!.Value.Should().Be(new TextValue("second"));
    }

    [Fact]
    public void ClearAndPaste_RequestPasswordAndKeepOtherLockedCellsProtected()
    {
        var (session, sheet, range) = CreateProtectedSession();
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, _) => { prompts++; return "secret"; };

        session.PasteExternalTextAtActiveCell("one\ttwo").Success.Should().BeTrue();
        session.ClearSelectedRangeContents().Success.Should().BeTrue();
        prompts.Should().Be(1);
        var outside = new CellAddress(sheet.Id, 2, 1);
        session.SelectCell(outside);
        session.CommitCellText("blocked").Success.Should().BeFalse();
        sheet.GetCell(outside).Should().BeNull();
    }

    [Fact]
    public void Fill_RequestsPasswordOnlyForTargets()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.SetCell(range.Start, new TextValue("source"));
        // The source is in its own protected range. Filling right only needs the target password.
        sheet.AllowEditRanges.Remove(range);
        sheet.AllowEditRangePasswords.Remove(range);
        var sourceRange = new GridRange(range.Start, range.Start);
        var targetRange = new GridRange(range.End, range.End);
        sheet.AllowEditRanges.AddRange([sourceRange, targetRange]);
        sheet.AllowEditRangePasswords[sourceRange] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("source");
        sheet.AllowEditRangePasswords[targetRange] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("target");
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts.Add(requested); return "target"; };
        session.SelectRange(range);

        session.FillSelectedRange(FillCellsDirection.Right).Success.Should().BeTrue();
        prompts.Should().Equal(targetRange);
        sheet.GetCell(range.End)!.Value.Should().Be(new TextValue("source"));
        sheet.UnlockedAllowEditRanges.Should().NotContain(sourceRange);
    }

    [Fact]
    public void Autofill_RequestsPasswordBeforeWriting()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.SetCell(range.Start, new NumberValue(1));
        var target = new GridRange(range.End, range.End);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, _) => { prompts++; return "secret"; };

        session.AutofillDragRange(new GridRange(range.Start, range.Start), target).Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.GetCell(range.End).Should().NotBeNull();
    }

    [Fact]
    public void GroupedEntry_RequiresEachSheetsPasswordBeforeEditingAnySheet()
    {
        var (session, first, range) = CreateProtectedSession();
        var second = session.Workbook.AddSheet("Second");
        var secondRange = new GridRange(
            new CellAddress(second.Id, 1, 1), new CellAddress(second.Id, 1, 2));
        second.AllowEditRanges.Add(secondRange);
        second.AllowEditRangePasswords[secondRange] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("other");
        second.IsProtected = true;
        session.SelectAllVisibleSheets();
        session.SelectCell(range.Start);
        session.AllowEditRangePasswordResolver = (sheet, _) => sheet == first ? "secret" : null;

        session.CommitCellText("new").Success.Should().BeFalse();
        first.GetCell(range.Start).Should().BeNull();
        second.GetCell(secondRange.Start).Should().BeNull();

        session.AllowEditRangePasswordResolver = (sheet, _) => sheet == first ? "secret" : "other";
        session.CommitCellText("new").Success.Should().BeTrue();
        first.GetCell(range.Start)!.Value.Should().Be(new TextValue("new"));
        second.GetCell(secondRange.Start)!.Value.Should().Be(new TextValue("new"));
    }

    [Fact]
    public void FlashFill_RequestsOnlyForBlankTargetCells()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(range);
        sheet.AllowEditRangePasswords.Remove(range);
        var example = new CellAddress(sheet.Id, 1, 2);
        var target = new CellAddress(sheet.Id, 2, 2);
        var exampleRange = new GridRange(example, example);
        var targetRange = new GridRange(target, target);
        sheet.AllowEditRanges.AddRange([exampleRange, targetRange]);
        sheet.AllowEditRangePasswords[exampleRange] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("example");
        sheet.AllowEditRangePasswords[targetRange] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("target");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("John Smith"));
        sheet.SetCell(example, new TextValue("John"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jane Doe"));
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, requested) => { prompts.Add(requested); return "target"; };
        session.SelectRange(new GridRange(example, target));

        session.FlashFillSelectedRange().Success.Should().BeTrue();
        prompts.Should().Equal(targetRange);
        sheet.GetCell(target)!.Value.Should().Be(new TextValue("Jane"));
    }

    [Fact]
    public void Move_RequiresSourceAndDestinationPasswordsBeforeChangingCells()
    {
        var (session, sheet, range) = CreateProtectedSession();
        sheet.AllowEditRanges.Remove(range);
        sheet.AllowEditRangePasswords.Remove(range);
        var source = new GridRange(range.Start, range.Start);
        var destination = new GridRange(range.End, range.End);
        sheet.AllowEditRanges.AddRange([source, destination]);
        sheet.AllowEditRangePasswords[source] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("source");
        sheet.AllowEditRangePasswords[destination] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("destination");
        sheet.SetCell(range.Start, new TextValue("value"));
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            prompts.Add(requested);
            return requested == source ? "source" : null;
        };

        session.MoveSelectedRangeTo(source, destination).Success.Should().BeFalse();
        prompts.Should().Equal(source, destination);
        sheet.GetCell(range.Start)!.Value.Should().Be(new TextValue("value"));
        sheet.GetCell(range.End).Should().BeNull();

        session.AllowEditRangePasswordResolver = (_, _) => "destination";
        session.MoveSelectedRangeTo(source, destination).Success.Should().BeTrue();
        sheet.GetCell(range.Start).Should().BeNull();
        sheet.GetCell(range.End)!.Value.Should().Be(new TextValue("value"));
    }

    [Fact]
    public void HyperlinkInsertion_RequiresSheetPermissionAndRangePassword()
    {
        var (session, sheet, range) = CreateProtectedSession();
        var plan = new HyperlinkDialogPlan(HyperlinkTargetKind.ExistingFileOrWebPage,
            "https://example.test", "Example", "", "");
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            prompts++;
            requested.Should().Be(range);
            return "secret";
        };

        session.SetSelectedRangeHyperlink(plan).Success.Should().BeFalse();
        prompts.Should().Be(0);
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.InsertHyperlinks);
        session.AllowEditRangePasswordResolver = (_, _) => null;
        session.SetSelectedRangeHyperlink(plan).Success.Should().BeFalse();
        sheet.Hyperlinks.Should().BeEmpty();

        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            prompts++;
            requested.Should().Be(range);
            return "secret";
        };
        session.SetSelectedRangeHyperlink(plan).Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.Hyperlinks[range.Start].Should().Be(plan.Target);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Hyperlinks.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HyperlinkRemoval_PromptsOnlyForExistingLinks(bool removeFormatting)
    {
        var (session, sheet, range) = CreateProtectedSession();
        session.SelectRange(range);
        var prompts = 0;
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            prompts++;
            requested.Should().Be(range);
            return "secret";
        };
        WorkbookCellEditResult Remove() => removeFormatting
            ? session.RemoveSelectedRangeHyperlinks()
            : session.ClearSelectedRangeHyperlinks();

        Remove().Success.Should().BeTrue();
        prompts.Should().Be(0);
        sheet.Hyperlinks[range.End] = "https://example.test";
        session.AllowEditRangePasswordResolver = (_, _) => "wrong";
        Remove().Success.Should().BeFalse();
        sheet.Hyperlinks.Should().ContainKey(range.End);
        session.AllowEditRangePasswordResolver = (_, requested) =>
        {
            prompts++;
            requested.Should().Be(range);
            return "secret";
        };
        Remove().Success.Should().BeTrue();
        prompts.Should().Be(1);
        sheet.Hyperlinks.Should().BeEmpty();
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.Hyperlinks.Should().ContainKey(range.End);
    }

    [Fact]
    public void PasteLink_UnlocksTransposedDestinationsOnGroupedSheetsWithoutPromptingForSource()
    {
        var (session, first, source) = CreateProtectedSession();
        var second = session.Workbook.AddSheet("Second");
        var firstTarget = GridRange.Parse("D1:D2", first.Id);
        var secondTarget = GridRange.Parse("D1:D2", second.Id);
        foreach (var (sheet, target) in new[] { (first, firstTarget), (second, secondTarget) })
        {
            sheet.IsProtected = true;
            sheet.AllowEditRanges.Add(target);
            sheet.AllowEditRangePasswords[target] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("target");
        }
        first.SetCell(source.Start, new NumberValue(1));
        first.SetCell(source.End, new NumberValue(2));
        session.SelectRange(source);
        var clipboard = session.CopySelectedRangeText();
        session.SelectAllVisibleSheets();
        session.SelectCell(firstTarget.Start);

        var prompts = new List<(SheetId Sheet, GridRange Range)>();
        session.AllowEditRangePasswordResolver = (sheet, range) =>
        {
            prompts.Add((sheet.Id, range));
            return sheet == first ? "target" : null;
        };
        session.PasteLinkFromClipboardAtActiveCell(clipboard, transpose: true).Success.Should().BeFalse();
        prompts.Should().Equal((first.Id, firstTarget), (second.Id, secondTarget));
        first.GetCell(firstTarget.Start).Should().BeNull();
        second.GetCell(secondTarget.Start).Should().BeNull();
        first.UnlockedAllowEditRanges.Should().NotContain(source);

        session.AllowEditRangePasswordResolver = (sheet, range) =>
        {
            sheet.Should().BeSameAs(second);
            range.Should().Be(secondTarget);
            return "target";
        };
        var result = session.PasteLinkFromClipboardAtActiveCell(clipboard, transpose: true);
        result.Success.Should().BeTrue(result.ErrorMessage);
        first.GetCell(firstTarget.Start)!.FormulaText.Should().Be("Sheet1!A1");
        first.GetCell(firstTarget.End)!.FormulaText.Should().Be("Sheet1!B1");
        second.GetCell(secondTarget.End)!.FormulaText.Should().Be("Sheet1!B1");
        session.UndoLastEdit().Success.Should().BeTrue();
        first.GetCell(firstTarget.Start).Should().BeNull();
        second.GetCell(secondTarget.Start).Should().BeNull();
    }

    [Fact]
    public void PasteLink_DisjointSourceDoesNotRequestPasswordForUntouchedGap()
    {
        var (session, sheet, _) = CreateProtectedSession();
        var a1 = GridRange.Parse("A1:A1", sheet.Id);
        var c1 = GridRange.Parse("C1:C1", sheet.Id);
        var d1 = GridRange.Parse("D1:D1", sheet.Id);
        var e1 = GridRange.Parse("E1:E1", sheet.Id);
        var f1 = GridRange.Parse("F1:F1", sheet.Id);
        foreach (var range in new[] { d1, e1, f1 })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("target");
        }
        sheet.SetCell(a1.Start, new NumberValue(1));
        sheet.SetCell(c1.Start, new NumberValue(3));
        sheet.SetCell(e1.Start, new TextValue("keep"));
        session.SelectRanges(a1, [a1, c1]);
        var clipboard = session.CopySelectedRangeText();
        session.SelectCell(d1.Start);
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) => { prompts.Add(range); return range == e1 ? null : "target"; };

        var result = session.PasteLinkFromClipboardAtActiveCell(clipboard);
        result.Success.Should().BeTrue(result.ErrorMessage);
        prompts.Should().Equal(d1, f1);
        sheet.GetCell(d1.Start)!.FormulaText.Should().Be("Sheet1!A1");
        sheet.GetValue(e1.Start).Should().Be(new TextValue("keep"));
        sheet.GetCell(f1.Start)!.FormulaText.Should().Be("Sheet1!C1");
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(e1.Start).Should().Be(new TextValue("keep"));
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(null, false, true)]
    [InlineData("wrong", false, false)]
    [InlineData("wrong", false, true)]
    [InlineData("secret", true, false)]
    [InlineData("secret", true, true)]
    public void RepeatSort_RequestsPasswordForTheNewSelection(string? password, bool succeeds, bool custom)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var first = GridRange.Parse("A1:A3", sheet.Id);
        var second = GridRange.Parse("C1:C3", sheet.Id);
        foreach (var range in new[] { first, second })
        {
            sheet.AllowEditRanges.Add(range);
            sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
            sheet.SetCell(range.Start, new NumberValue(3));
            sheet.SetCell(new CellAddress(sheet.Id, 2, range.Start.Col), new NumberValue(1));
            sheet.SetCell(range.End, new NumberValue(2));
        }
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.Sort);
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var prompts = new List<GridRange>();
        session.AllowEditRangePasswordResolver = (_, range) =>
        {
            prompts.Add(range);
            return range == first ? "secret" : password;
        };
        session.SelectRange(first);
        var initial = custom
            ? session.SortSelectedRange([new SortKey(0, true)], new SortOptions(), hasHeaders: false)
            : session.SortSelectedRange(true);
        initial.Success.Should().BeTrue(initial.ErrorMessage);
        session.SelectRange(second);
        var repeat = session.RepeatLastAction();
        repeat.Success.Should().Be(succeeds, repeat.ErrorMessage);
        prompts.Should().Equal(first, second);
        sheet.GetValue(second.Start).Should().Be(new NumberValue(succeeds ? 1 : 3));
        if (succeeds)
        {
            session.UndoLastEdit().Success.Should().BeTrue();
            sheet.GetValue(second.Start).Should().Be(new NumberValue(3));
        }
    }

    private static (WorkbookSession Session, Sheet Sheet, GridRange Range) CreateProtectedSession()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        workbook.ActiveSheetIndex = 0;
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 2));
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangePasswords[range] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("secret");
        sheet.IsProtected = true;
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        session.SelectCell(range.Start);
        return (session, sheet, range);
    }
}
