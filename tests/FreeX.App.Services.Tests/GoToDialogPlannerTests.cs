using FluentAssertions;
using Free.Shared.Shell;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class GoToDialogPlannerTests
{
    [Fact]
    public void FindReplaceDialogSize_MatchesSharedWpfLogicalEvidenceTarget()
    {
        FindReplaceDialogPlanner.Width.Should().Be(720);
        FindReplaceDialogPlanner.Height.Should().Be(430);
        FindReplaceDialogPlanner.MinWidth.Should().Be(520);
        FindReplaceDialogPlanner.MinHeight.Should().Be(360);
    }

    [Fact]
    public void FindReplaceDialogLayout_UsesSharedWpfAuthorityMetrics()
    {
        FindReplaceDialogPlanner.RootMargin.Should().Be(12);
        FindReplaceDialogPlanner.TabContentMargin.Should().Be(10);
        FindReplaceDialogPlanner.FindTabHeight.Should().Be(74);
        FindReplaceDialogPlanner.ReplaceTabHeight.Should().Be(108);
        FindReplaceDialogPlanner.FieldLabelColumnWidth.Should().Be(88);
        FindReplaceDialogPlanner.FieldMinWidth.Should().Be(260);
        FindReplaceDialogPlanner.FormatButtonWidth.Should().Be(84);
        FindReplaceDialogPlanner.ClearFormatButtonWidth.Should().Be(52);
        FindReplaceDialogPlanner.ChooseFormatButtonWidth.Should().Be(136);
        FindReplaceDialogPlanner.ResultsMinimumHeight.Should().Be(120);
        FindReplaceDialogPlanner.ResultsHeaderHeight.Should().Be(24);
        FindReplaceDialogPlanner.ActionButtonSpacing.Should().Be(8);
        FindReplaceDialogPlanner.ActionButtonHeight.Should().Be(20);
        FindReplaceDialogPlanner.OptionsHeaderMinimumWidth.Should().Be(112);
        FindReplaceDialogPlanner.AvaloniaOptionsBottomMargin.Should().Be(13);
        FindReplaceDialogPlanner.ResultBookColumnWidth.Should().Be(110);
        FindReplaceDialogPlanner.ResultSheetColumnWidth.Should().Be(100);
        FindReplaceDialogPlanner.ResultNameColumnWidth.Should().Be(90);
        FindReplaceDialogPlanner.ResultCellColumnWidth.Should().Be(70);
    }

    [Fact]
    public void GoToSpecialDialogSize_MatchesSharedWpfLogicalEvidenceTarget()
    {
        GoToSpecialDialogMetrics.Width.Should().Be(430);
        GoToSpecialDialogMetrics.Height.Should().Be(438);
    }

    [Fact]
    public void GoToSpecialDialogLayout_UsesSharedWpfEvidenceMetrics()
    {
        GoToSpecialDialogMetrics.ContentMargin.Should().Be(12);
        GoToSpecialDialogMetrics.AvaloniaContentLeftMargin.Should().Be(13);
        GoToSpecialDialogMetrics.AvaloniaContentTopMargin.Should().Be(12);
        GoToSpecialDialogMetrics.AvaloniaContentRightMargin.Should().Be(29);
        GoToSpecialDialogMetrics.ActionRowTopMargin.Should().Be(10);
        GoToSpecialDialogMetrics.ActionRowRightMargin.Should().Be(28);
        GoToSpecialDialogMetrics.ActionRowBottomMargin.Should().Be(49);
        GoToSpecialDialogMetrics.ActionButtonHeight.Should().Be(20);
        GoToSpecialDialogMetrics.AvaloniaChoiceGroupTopMargin.Should().Be(3);
        GoToSpecialDialogMetrics.AvaloniaChoiceGroupBottomMargin.Should().Be(13);
        GoToSpecialDialogMetrics.AvaloniaChoiceGroupHorizontalPadding.Should().Be(8);
        GoToSpecialDialogMetrics.AvaloniaChoiceGroupBottomPadding.Should().Be(9);
        GoToSpecialDialogMetrics.AvaloniaValueTypeGroupBottomPadding.Should().Be(4);
        GoToSpecialDialogMetrics.AvaloniaValueTypeSpacing.Should().Be(16);
        GoToSpecialDialogMetrics.AvaloniaChoiceButtonRightMargin.Should().Be(12);
        GoToSpecialDialogMetrics.AvaloniaChoiceButtonBottomMargin.Should().Be(1);
    }

    [Fact]
    public void BuildChoices_UsesSharedExcelOrder()
    {
        GoToSpecialDialogPlanner.BuildChoices().Select(choice => choice.Kind).Should().Equal(
            GoToSpecialKind.Blanks,
            GoToSpecialKind.Constants,
            GoToSpecialKind.Formulas,
            GoToSpecialKind.Comments,
            GoToSpecialKind.CurrentRegion,
            GoToSpecialKind.RowDifferences,
            GoToSpecialKind.ColumnDifferences,
            GoToSpecialKind.LastCell,
            GoToSpecialKind.ConditionalFormats,
            GoToSpecialKind.Objects,
            GoToSpecialKind.Precedents,
            GoToSpecialKind.Dependents,
            GoToSpecialKind.DataValidation,
            GoToSpecialKind.VisibleCellsOnly);
    }

    [Theory]
    [InlineData("blanks", GoToSpecialKind.Blanks)]
    [InlineData("constant", GoToSpecialKind.Constants)]
    [InlineData("constants", GoToSpecialKind.Constants)]
    [InlineData("formula", GoToSpecialKind.Formulas)]
    [InlineData("formulas", GoToSpecialKind.Formulas)]
    [InlineData("comment", GoToSpecialKind.Comments)]
    [InlineData("comments", GoToSpecialKind.Comments)]
    [InlineData("validation", GoToSpecialKind.DataValidation)]
    [InlineData("data validation", GoToSpecialKind.DataValidation)]
    [InlineData("Data validation", GoToSpecialKind.DataValidation)]
    [InlineData("Data valid_ation", GoToSpecialKind.DataValidation)]
    [InlineData("visible", GoToSpecialKind.VisibleCellsOnly)]
    [InlineData("visible cells", GoToSpecialKind.VisibleCellsOnly)]
    [InlineData("visible cells only", GoToSpecialKind.VisibleCellsOnly)]
    [InlineData("row differences", GoToSpecialKind.RowDifferences)]
    [InlineData("column differences", GoToSpecialKind.ColumnDifferences)]
    [InlineData("current region", GoToSpecialKind.CurrentRegion)]
    [InlineData("last cell", GoToSpecialKind.LastCell)]
    [InlineData("conditional formats", GoToSpecialKind.ConditionalFormats)]
    [InlineData("Conditional forma_ts", GoToSpecialKind.ConditionalFormats)]
    [InlineData("object", GoToSpecialKind.Objects)]
    [InlineData("objects", GoToSpecialKind.Objects)]
    [InlineData("precedent", GoToSpecialKind.Precedents)]
    [InlineData("precedents", GoToSpecialKind.Precedents)]
    [InlineData("dependent", GoToSpecialKind.Dependents)]
    [InlineData("dependents", GoToSpecialKind.Dependents)]
    [InlineData("unknown", GoToSpecialKind.Blanks)]
    public void TryParseChoice_MapsPromptTextToGoToSpecialKind(string input, GoToSpecialKind expected)
    {
        GoToSpecialDialogPlanner.TryParseChoice(input, out var kind).Should().BeTrue();
        kind.Should().Be(expected);
    }

    [Fact]
    public void BuildOptions_UsesValueTypesOnlyForConstantsAndFormulas()
    {
        var selectedTypes = GoToSpecialValueTypes.Numbers | GoToSpecialValueTypes.Errors;

        GoToSpecialDialogPlanner.BuildOptions(GoToSpecialKind.Constants, selectedTypes).ValueTypes
            .Should().Be(selectedTypes);
        GoToSpecialDialogPlanner.BuildOptions(GoToSpecialKind.Formulas, selectedTypes).ValueTypes
            .Should().Be(selectedTypes);
        GoToSpecialDialogPlanner.BuildOptions(GoToSpecialKind.Blanks, selectedTypes).ValueTypes
            .Should().Be(GoToSpecialValueTypes.All);
    }

    [Fact]
    public void BuildDefinedNamesForSheet_IncludesGlobalAndActiveSheetScopedNames()
    {
        var workbook = new Workbook("Book1");
        var sheet1 = workbook.AddSheet("Sheet1");
        var sheet2 = workbook.AddSheet("Sheet2");
        var globalRange = new GridRange(new CellAddress(sheet1.Id, 1, 1), new CellAddress(sheet1.Id, 1, 1));
        var scopedRange = new GridRange(new CellAddress(sheet1.Id, 4, 4), new CellAddress(sheet1.Id, 4, 4));
        var otherSheetRange = new GridRange(new CellAddress(sheet2.Id, 5, 5), new CellAddress(sheet2.Id, 5, 5));
        workbook.DefineNamedRange("GlobalName", globalRange);
        workbook.DefineNamedRange("ScopedName", scopedRange, metadata: null, scopeSheetId: sheet1.Id);
        workbook.DefineNamedRange("OtherSheetName", otherSheetRange, metadata: null, scopeSheetId: sheet2.Id);

        var names = GoToDialogPlanner.BuildDefinedNamesForSheet(workbook, sheet1.Id);

        names.Should().ContainKey("GlobalName").WhoseValue.Should().Be(globalRange);
        names.Should().ContainKey("ScopedName").WhoseValue.Should().Be(scopedRange);
        names.Should().NotContainKey("OtherSheetName");
    }

    [Fact]
    public void BuildDefinedNamesForSheet_ScopedNameShadowsSameNamedGlobalName()
    {
        var workbook = new Workbook("Book1");
        var sheet1 = workbook.AddSheet("Sheet1");
        var globalRange = new GridRange(new CellAddress(sheet1.Id, 1, 1), new CellAddress(sheet1.Id, 1, 1));
        var scopedRange = new GridRange(new CellAddress(sheet1.Id, 9, 9), new CellAddress(sheet1.Id, 9, 9));
        workbook.DefineNamedRange("Shadowed", globalRange);
        workbook.DefineNamedRange("Shadowed", scopedRange, metadata: null, scopeSheetId: sheet1.Id);

        var names = GoToDialogPlanner.BuildDefinedNamesForSheet(workbook, sheet1.Id);

        names["Shadowed"].Should().Be(scopedRange,
            "a sheet-scoped name takes precedence over a same-named workbook-global name, matching Workbook.TryGetNamedRange");
    }

    [Fact]
    public void TryParseReferenceRange_WithResolveScopedName_PrefersScopedRangeOverGlobalDictionary()
    {
        var sheetId = SheetId.New();
        var globalRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 1, 1));
        var scopedRange = new GridRange(new CellAddress(sheetId, 9, 9), new CellAddress(sheetId, 9, 9));
        var definedNames = new Dictionary<string, GridRange>(StringComparer.OrdinalIgnoreCase)
        {
            ["Shadowed"] = globalRange
        };

        GoToDialogPlanner.TryParseReferenceRange(
            "Shadowed",
            sheetId,
            resolveSheetId: static _ => null,
            definedNames,
            resolveScopedName: (name, id) => string.Equals(name, "Shadowed", StringComparison.OrdinalIgnoreCase) && id.Equals(sheetId)
                ? scopedRange
                : null,
            out var range).Should().BeTrue();

        range.Should().Be(scopedRange);
    }

    [Theory]
    [InlineData("B2:")]
    [InlineData(":B2")]
    [InlineData(" B2: ")]
    public void TryParseReferenceRange_RejectsHalfTypedRangeLikeExcel(string text)
    {
        var sheetId = new Workbook("t").AddSheet("Sheet1").Id;

        GoToDialogPlanner.TryParseReferenceRange(text, sheetId, null, out _).Should().BeFalse();
    }

    [Fact]
    public void ResolveAgainstLiveWorkbook_KeepsRangeOnExistingSheet()
    {
        var sheet = SheetId.New();
        var range = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 4, 3));

        GoToDialogPlanner.ResolveAgainstLiveWorkbook(range, sheet, sheet, id => id.Equals(sheet))
            .Should().Be(range);
    }

    [Fact]
    public void ResolveAgainstLiveWorkbook_MovesUnqualifiedRangeToActiveSheetWhenWorkbookWasReplaced()
    {
        // Ctrl+G pressed while a startup file open was still loading: the dialog parsed "B2:C4"
        // against the blank startup workbook's sheet, and the open finished inside the modal loop.
        var replacedSheet = SheetId.New();
        var liveSheet = SheetId.New();
        var range = new GridRange(new CellAddress(replacedSheet, 2, 2), new CellAddress(replacedSheet, 4, 3));

        var resolved = GoToDialogPlanner.ResolveAgainstLiveWorkbook(range, replacedSheet, liveSheet, id => id.Equals(liveSheet));

        resolved.Should().Be(new GridRange(new CellAddress(liveSheet, 2, 2), new CellAddress(liveSheet, 4, 3)));
    }

    [Fact]
    public void ResolveAgainstLiveWorkbook_DropsReferenceToAnotherSheetThatNoLongerExists()
    {
        var dialogSheet = SheetId.New();
        var otherSheet = SheetId.New();
        var liveSheet = SheetId.New();
        var range = new GridRange(new CellAddress(otherSheet, 1, 1), new CellAddress(otherSheet, 1, 1));

        GoToDialogPlanner.ResolveAgainstLiveWorkbook(range, dialogSheet, liveSheet, id => id.Equals(liveSheet))
            .Should().BeNull();
    }

    [Fact]
    public void ListedDefinedNames_LeaveOutHiddenNames_ButTheyStillResolve()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1));
        workbook.DefineNamedRange("Shown", range);
        workbook.DefineNamedRange("HiddenName", range, NamedRangeMetadata.WorkbookScope with { Hidden = true });
        workbook.DefineNamedRange("LocalHidden", range, new NamedRangeMetadata("Data", "", Hidden: true), sheet.Id);

        GoToDialogPlanner.BuildListedDefinedNamesForSheet(workbook, sheet.Id).Should().Equal("Shown");
        GoToDialogPlanner.BuildDefinedNamesForSheet(workbook, sheet.Id).Keys
            .Should().Contain(["Shown", "HiddenName", "LocalHidden"]);
    }
}
