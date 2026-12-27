using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Free.Shared.AppServices;
using FreeX.Core.Model;
using static FreeX.App.Avalonia.Tests.ShippingWhatIfDialogFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping what-if dialogs: validation, accepted commands, history and persisted results.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingWhatIfDialogBehaviorTests
{
    public static IEnumerable<object?[]> GoalSeekErrors()
    {
        string?[][] rows =
        [
            ["", "10", "B1", "GoalSeekSetCellBox", "GoalSeek_SetCellRequiredMessage", null],
            ["bad[", "10", "B1", "GoalSeekSetCellBox", "GoalSeek_InvalidCellAddressMessage", "bad["],
            ["A1", "n/a", "B1", "GoalSeekTargetValueBox", "GoalSeek_InvalidNumberMessage", "n/a"],
            ["A1", "10", "", "GoalSeekChangingCellBox", "GoalSeek_ByChangingCellRequiredMessage", null],
            ["A1", "10", "bad[", "GoalSeekChangingCellBox", "GoalSeek_InvalidCellAddressMessage", "bad["],
            ["A1", "10", "A1", "GoalSeekChangingCellBox", "GoalSeek_CellsMustDifferMessage", null],
        ];
        foreach (var culture in new[] { "en-US", "fr-FR" })
            foreach (var row in rows) yield return [culture, .. row];
    }

    [Theory]
    [MemberData(nameof(GoalSeekErrors))]
    public Task GoalSeek_InvalidAccept_ShowsLocalizedOwnedWarning_AndSelectsInvalidInputWithoutMutation(
        string culture, string setCell, string target, string changing, string invalidId, string messageKey, string? argument) =>
        Run(async fixture =>
        {
            var before = fixture.Capture();
            var dialog = await fixture.OpenAsync("goal");
            SetGoalSeek(dialog, setCell, target, changing);
            var invalid = Find<TextBox>(dialog, invalidId);
            Find<TextBox>(dialog, invalidId == "GoalSeekSetCellBox" ? "GoalSeekChangingCellBox" : "GoalSeekSetCellBox")
                .Focus().Should().BeTrue();
            Click(dialog, "GoalSeekOkButton");
            await DrainAsync();
            fixture.AssertUnchanged(before);
            await AssertWarningAsync(dialog, invalid, argument is null ? ExpectedWarning(culture, messageKey) : ExpectedWarning(culture, messageKey, argument));
            fixture.PendingOpener!.IsCompleted.Should().BeFalse();
            fixture.AssertUnchanged(before);
            Click(dialog, "GoalSeekCancelButton");
            await fixture.AwaitClosedAsync();
            fixture.AssertUnchanged(before);
        }, culture);

    [Theory]
    [InlineData("keep")]
    [InlineData("restore")]
    [InlineData("escape")]
    [InlineData("close")]
    public Task GoalSeek_StatusChoice_AppliesOnlyKeep_WithUndoRedoAndXlsxReload(string choice) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var input = await fixture.OpenAsync("goal");
        SetGoalSeek(input, "A1", "10", "B1");
        Click(input, "GoalSeekOkButton");
        await DrainAsync();
        var status = fixture.CurrentDialog("GoalSeekStatusDialog");
        fixture.AssertUnchanged(before); // Finding a proposal must not publish it before Keep.
        if (choice == "keep") Click(status, "GoalSeekKeepResultButton");
        else if (choice == "restore") Click(status, "GoalSeekRestoreOriginalValuesButton");
        else if (choice == "escape") status.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        else status.Close();
        await fixture.AwaitClosedAsync();
        if (choice != "keep")
        {
            fixture.AssertUnchanged(before);
            return;
        }
        void Accepted()
        {
            Number(fixture.Sheet, "B1").Should().BeApproximately(5, 0.00001);
            Number(fixture.Sheet, "A1").Should().BeApproximately(10, 0.00001);
            fixture.Sheet.GetCell(fixture.Address("A1"))!.FormulaText.Should().Be("B1*2");
        }
        await fixture.AssertUndoRedoAsync(before, Accepted, workbook =>
        {
            var sheet = workbook.Sheets.Single(sheet => sheet.Name == "WhatIfSynthetic");
            Number(sheet, "B1").Should().BeApproximately(5, 0.00001);
            sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!.FormulaText.Should().Be("B1*2");
        });
    });

    [Fact]
    public Task GoalSeek_InputCancelAfterEditing_DoesNotCalculateOrMutateHistory() => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync("goal");
        SetGoalSeek(dialog, "A1", "900", "B1");
        Click(dialog, "GoalSeekCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    public static IEnumerable<object[]> DataTableErrors()
    {
        string[][] rows =
        [
            ["bad[", "", "DataTableRowInputCellBox", "DataTable_InvalidRowInputMessage"],
            ["", "bad[", "DataTableColumnInputCellBox", "DataTable_InvalidColumnInputMessage"],
            ["", "", "DataTableRowInputCellBox", "DataTable_MissingInputMessage"],
            ["B3", "", "DataTableRowInputCellBox", "DataTable_RowInputInsideRangeMessage"],
            ["", "C3", "DataTableColumnInputCellBox", "DataTable_ColumnInputInsideRangeMessage"],
            ["G1", "G1", "DataTableColumnInputCellBox", "DataTable_SameInputCellMessage"],
        ];
        foreach (var culture in new[] { "en-US", "fr-FR" })
            foreach (var row in rows) yield return [culture, .. row];
    }

    [Theory]
    [MemberData(nameof(DataTableErrors))]
    public Task DataTable_InvalidAccept_UsesWpfLocalizedOwnedWarning_AndPreservesModelAndFocus(
        string culture, string row, string column, string invalidId, string messageKey) => Run(async fixture =>
    {
        fixture.Session.SelectRange(fixture.Range("B2", "D4"));
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync("table");
        Find<TextBox>(dialog, "DataTableRowInputCellBox").Text = row;
        Find<TextBox>(dialog, "DataTableColumnInputCellBox").Text = column;
        var invalid = Find<TextBox>(dialog, invalidId);
        Find<TextBox>(dialog, invalidId == "DataTableRowInputCellBox" ? "DataTableColumnInputCellBox" : "DataTableRowInputCellBox")
            .Focus().Should().BeTrue();
        Click(dialog, "DataTableOkButton");
        await DrainAsync();
        fixture.AssertUnchanged(before);
        await AssertWarningAsync(dialog, invalid, ExpectedWarning(culture, messageKey));
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        fixture.AssertUnchanged(before);
        Click(dialog, "DataTableCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    }, culture);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DataTable_AcceptCreatesCalculatedOutputAndHistory_CancelPreservesEverything(bool cancel) => Run(async fixture =>
    {
        fixture.Session.SelectRange(fixture.Range("B2", "D4"));
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync("table");
        Find<TextBox>(dialog, "DataTableColumnInputCellBox").Text = "G1";
        Click(dialog, cancel ? "DataTableCancelButton" : "DataTableOkButton");
        await fixture.AwaitClosedAsync();
        if (cancel) { fixture.AssertUnchanged(before); return; }
        // In memory the body holds substituted formulas. Saved to .xlsx it becomes Excel's
        // {=TABLE(,G1)} form, so on reload the body holds cached values and the registered table
        // re-derives it when a driver changes.
        static void AssertOutput(Sheet sheet, bool reloaded)
        {
            (sheet.GetCell(CellAddress.Parse("C3", sheet.Id))?.FormulaText).Should().Be(reloaded ? null : "B3*2");
            (sheet.GetCell(CellAddress.Parse("C4", sheet.Id))?.FormulaText).Should().Be(reloaded ? null : "B4*2");
            Number(sheet, "C3").Should().Be(4);
            Number(sheet, "C4").Should().Be(6);
            Number(sheet, "G1").Should().Be(1);
            (sheet.GetCell(CellAddress.Parse("D3", sheet.Id))?.FormulaText).Should().BeNull();
            sheet.DataTableRegistrations.Should().ContainSingle(registration =>
                registration.BodyRange.Start == CellAddress.Parse("C3", sheet.Id) &&
                registration.InputCell == CellAddress.Parse("G1", sheet.Id) &&
                registration.SecondInputCell == null);
        }
        await fixture.AssertUndoRedoAsync(before, () => AssertOutput(fixture.Sheet, reloaded: false),
            workbook => AssertOutput(workbook.Sheets.Single(sheet => sheet.Name == "WhatIfSynthetic"), reloaded: true));
    });

    public static IEnumerable<object[]> ScenarioErrors()
    {
        foreach (var culture in new[] { "en-US", "fr-FR" })
            foreach (var field in new[] { "name", "changing", "result" }) yield return [culture, field];
    }

    [Theory]
    [MemberData(nameof(ScenarioErrors))]
    public Task ScenarioManager_InvalidAccept_RestoresExplicitInvalidFieldAfterOwnedWarning(string culture, string field) => Run(async fixture =>
    {
        SeedScenario(fixture);
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync("scenario");
        var name = Find<TextBox>(dialog, "ScenarioManagerNameBox");
        var changing = Find<TextBox>(dialog, "ScenarioManagerChangingCellsBox");
        var result = Find<TextBox>(dialog, "ScenarioManagerResultCellsBox");
        name.Text = field == "name" ? "   " : "Synthetic scenario";
        changing.Text = field == "changing" ? "bad[" : "B1";
        result.Text = field == "result" ? "bad[" : "A1";
        var invalid = field == "name" ? name : field == "changing" ? changing : result;
        (field == "name" ? changing : name).Focus().Should().BeTrue();
        Click(dialog, field == "result" ? "ScenarioManagerSummaryButton" : "ScenarioManagerSaveButton");
        await DrainAsync();
        fixture.AssertUnchanged(before);
        var key = field switch
        {
            "name" => "ScenarioManager_EnterScenarioName", "changing" => "ScenarioManager_EnterValidChangingCellsReference",
            _ => "ScenarioManager_EnterValidResultCellsReference",
        };
        await AssertWarningAsync(dialog, invalid, ExpectedWarning(culture, key));
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        fixture.AssertUnchanged(before);
        Click(dialog, "ScenarioManagerCloseButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    }, culture);

    [Fact]
    public Task ScenarioManager_AddEditShowDelete_UsesActualButtons_WithUndoRedoAndXlsx() => Run(async fixture =>
    {
        fixture.Session.SelectCell(fixture.Address("B1"));
        var dialog = await fixture.OpenAsync("scenario");
        var before = fixture.Capture();
        Find<TextBox>(dialog, "ScenarioManagerNameBox").Text = "Synthetic scenario";
        Find<TextBox>(dialog, "ScenarioManagerChangingCellsBox").Text = "B1";
        Find<TextBox>(dialog, "ScenarioManagerCommentBox").Text = "Synthetic comment";
        Find<CheckBox>(dialog, "ScenarioManagerHideBox").IsChecked = true;
        Find<CheckBox>(dialog, "ScenarioManagerPreventChangesBox").IsChecked = true;
        Click(dialog, "ScenarioManagerSaveButton");
        await DrainAsync();
        await fixture.AssertUndoRedoAsync(before, () => AssertScenario(fixture.Session.Workbook, "Synthetic scenario", "Synthetic comment"),
            workbook => AssertScenario(workbook, "Synthetic scenario", "Synthetic comment"));
        dialog.IsVisible.Should().BeTrue();

        Find<TextBox>(dialog, "ScenarioManagerNameBox").Text = "Edited synthetic scenario";
        Find<TextBox>(dialog, "ScenarioManagerCommentBox").Text = "Edited synthetic comment";
        before = fixture.Capture();
        Click(dialog, "ScenarioManagerEditButton");
        await DrainAsync();
        await fixture.AssertUndoRedoAsync(before, () => AssertScenario(fixture.Session.Workbook, "Edited synthetic scenario", "Edited synthetic comment"),
            workbook => AssertScenario(workbook, "Edited synthetic scenario", "Edited synthetic comment"));

        fixture.Sheet.SetCell(fixture.Address("B1"), new NumberValue(9));
        fixture.Session.RecalculateWorkbook();
        before = fixture.Capture();
        Click(dialog, "ScenarioManagerShowButton");
        await DrainAsync();
        await fixture.AssertUndoRedoAsync(before, () =>
        {
            Number(fixture.Sheet, "B1").Should().Be(1);
            Number(fixture.Sheet, "A1").Should().Be(2);
        }, workbook => Number(workbook.Sheets.Single(sheet => sheet.Name == "WhatIfSynthetic"), "B1").Should().Be(1));

        before = fixture.Capture();
        Click(dialog, "ScenarioManagerDeleteButton");
        await DrainAsync();
        await fixture.AssertUndoRedoAsync(before, () => fixture.Session.Workbook.Scenarios.Should().BeEmpty(), workbook => workbook.Scenarios.Should().BeEmpty());
        Click(dialog, "ScenarioManagerCloseButton");
        await fixture.AwaitClosedAsync();
    });

    [Fact]
    public Task ScenarioManager_SummaryCreatesRealFormulaResults_WithUndoRedoAndXlsx() => Run(async fixture =>
    {
        SeedScenario(fixture);
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync("scenario");
        Find<TextBox>(dialog, "ScenarioManagerResultCellsBox").Text = "A1";
        Click(dialog, "ScenarioManagerSummaryButton");
        await DrainAsync();
        void AssertReport(Workbook workbook)
        {
            var report = workbook.Sheets.Single(sheet => sheet.Name == "Scenario Summary");
            report.GetValue(1, 1).Should().Be(new TextValue("Scenario Summary"));
            report.GetValue(4, 2).Should().Be(new NumberValue(7));
            report.GetValue(8, 2).Should().Be(new NumberValue(14));
            AssertScenario(workbook, "Existing synthetic scenario", "Synthetic baseline", 7);
        }
        await fixture.AssertUndoRedoAsync(before, () => AssertReport(fixture.Session.Workbook), AssertReport);
        Click(dialog, "ScenarioManagerCloseButton");
        await fixture.AwaitClosedAsync();
    });

    [Fact]
    public Task ScenarioManager_CloseAfterEditingFields_DoesNotPublishChanges() => Run(async fixture =>
    {
        SeedScenario(fixture);
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync("scenario");
        Find<TextBox>(dialog, "ScenarioManagerNameBox").Text = "Discard this edit";
        Find<TextBox>(dialog, "ScenarioManagerChangingCellsBox").Text = "G1";
        Find<TextBox>(dialog, "ScenarioManagerCommentBox").Text = "Discard this comment";
        Find<CheckBox>(dialog, "ScenarioManagerHideBox").IsChecked = false;
        Click(dialog, "ScenarioManagerCloseButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task GoalSeek_CorrectInvalidTargetInSameEditor_ThenKeepProducesUndoablePersistedResult(string culture) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var editor = await fixture.OpenAsync("goal");
        SetGoalSeek(editor, "A1", "not-a-number", "B1");
        var target = Find<TextBox>(editor, "GoalSeekTargetValueBox");
        Find<TextBox>(editor, "GoalSeekSetCellBox").Focus().Should().BeTrue();
        Click(editor, "GoalSeekOkButton");
        await AssertWarningAsync(editor, target, ExpectedWarning(culture, "GoalSeek_InvalidNumberMessage", "not-a-number"));
        fixture.CurrentDialog("GoalSeekCompactDialog").Should().BeSameAs(editor);
        fixture.AssertUnchanged(before);

        target.Text = "10";
        Click(editor, "GoalSeekOkButton");
        await DrainAsync();
        editor.IsVisible.Should().BeFalse();
        var status = fixture.CurrentDialog("GoalSeekStatusDialog");
        fixture.AssertUnchanged(before);
        Click(status, "GoalSeekKeepResultButton");
        await fixture.AwaitClosedAsync();
        void Accepted()
        {
            Number(fixture.Sheet, "B1").Should().BeApproximately(5, 0.00001);
            Number(fixture.Sheet, "A1").Should().BeApproximately(10, 0.00001);
            fixture.Sheet.GetCell(fixture.Address("A1"))!.FormulaText.Should().Be("B1*2");
        }
        await fixture.AssertUndoRedoAsync(before, Accepted, workbook =>
        {
            var sheet = workbook.Sheets.Single(sheet => sheet.Name == "WhatIfSynthetic");
            Number(sheet, "B1").Should().BeApproximately(5, 0.00001);
            Number(sheet, "A1").Should().BeApproximately(10, 0.00001);
            sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!.FormulaText.Should().Be("B1*2");
        });
    }, culture);

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task DataTable_CorrectInvalidReferenceInSameEditor_ThenAcceptProducesUndoablePersistedOutput(string culture) => Run(async fixture =>
    {
        fixture.Session.SelectRange(fixture.Range("B2", "D4"));
        var before = fixture.Capture();
        var editor = await fixture.OpenAsync("table");
        var row = Find<TextBox>(editor, "DataTableRowInputCellBox");
        var column = Find<TextBox>(editor, "DataTableColumnInputCellBox");
        row.Text = "bad[";
        column.Text = "";
        column.Focus().Should().BeTrue();
        Click(editor, "DataTableOkButton");
        await AssertWarningAsync(editor, row, ExpectedWarning(culture, "DataTable_InvalidRowInputMessage"));
        fixture.CurrentDialog("DataTableCompactDialog").Should().BeSameAs(editor);
        fixture.AssertUnchanged(before);

        row.Text = "";
        column.Text = "G1";
        Click(editor, "DataTableOkButton");
        await fixture.AwaitClosedAsync();
        // In memory the body holds substituted formulas. Saved to .xlsx it becomes Excel's
        // {=TABLE(,G1)} form, so on reload the body holds cached values and the registered table
        // re-derives it when a driver changes.
        static void AssertOutput(Sheet sheet, bool reloaded)
        {
            (sheet.GetCell(CellAddress.Parse("C3", sheet.Id))?.FormulaText).Should().Be(reloaded ? null : "B3*2");
            (sheet.GetCell(CellAddress.Parse("C4", sheet.Id))?.FormulaText).Should().Be(reloaded ? null : "B4*2");
            Number(sheet, "C3").Should().Be(4);
            Number(sheet, "C4").Should().Be(6);
            Number(sheet, "G1").Should().Be(1);
            (sheet.GetCell(CellAddress.Parse("D3", sheet.Id))?.FormulaText).Should().BeNull();
            sheet.DataTableRegistrations.Should().ContainSingle(registration =>
                registration.BodyRange.Start == CellAddress.Parse("C3", sheet.Id) &&
                registration.InputCell == CellAddress.Parse("G1", sheet.Id) &&
                registration.SecondInputCell == null);
        }
        await fixture.AssertUndoRedoAsync(before, () => AssertOutput(fixture.Sheet, reloaded: false),
            workbook => AssertOutput(workbook.Sheets.Single(sheet => sheet.Name == "WhatIfSynthetic"), reloaded: true));
    }, culture);

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task ScenarioManager_CorrectInvalidNameInSameEditor_ThenAddProducesUndoablePersistedScenario(string culture) => Run(async fixture =>
    {
        fixture.Session.SelectCell(fixture.Address("B1"));
        var before = fixture.Capture();
        var editor = await fixture.OpenAsync("scenario");
        var name = Find<TextBox>(editor, "ScenarioManagerNameBox");
        var changing = Find<TextBox>(editor, "ScenarioManagerChangingCellsBox");
        name.Text = "   ";
        changing.Text = "B1";
        changing.Focus().Should().BeTrue();
        Click(editor, "ScenarioManagerSaveButton");
        await AssertWarningAsync(editor, name, ExpectedWarning(culture, "ScenarioManager_EnterScenarioName"));
        fixture.CurrentDialog("ScenarioManagerCompactDialog").Should().BeSameAs(editor);
        fixture.AssertUnchanged(before);

        name.Text = "Corrected synthetic scenario";
        Find<TextBox>(editor, "ScenarioManagerCommentBox").Text = "Corrected synthetic comment";
        Find<CheckBox>(editor, "ScenarioManagerHideBox").IsChecked = true;
        Find<CheckBox>(editor, "ScenarioManagerPreventChangesBox").IsChecked = true;
        Click(editor, "ScenarioManagerSaveButton");
        await DrainAsync();
        fixture.CurrentDialog("ScenarioManagerCompactDialog").Should().BeSameAs(editor);
        await fixture.AssertUndoRedoAsync(before,
            () => AssertScenario(fixture.Session.Workbook, "Corrected synthetic scenario", "Corrected synthetic comment"),
            workbook => AssertScenario(workbook, "Corrected synthetic scenario", "Corrected synthetic comment"));
        Click(editor, "ScenarioManagerCloseButton");
        await fixture.AwaitClosedAsync();
    }, culture);

    // Independent French warning goldens from the app-owned fr-FR catalog. Do not resolve
    // French expectations through UiText: actual and expected text could otherwise share
    // the same neutral-resource fallback and still pass these localization assertions.
    private static string ExpectedWarning(string culture, string key, params object?[] arguments)
    {
        if (culture != "fr-FR")
            return arguments.Length == 0 ? UiText.Get(key) : UiText.Format(key, arguments);

        var template = key switch
        {
            "DataTable_ColumnInputInsideRangeMessage" => "La cellule d'entrée de colonne ne peut pas se trouver à l'intérieur de la plage du tableau de données.",
            "DataTable_InvalidColumnInputMessage" => "Entrez une cellule de saisie de colonne valide.",
            "DataTable_InvalidRowInputMessage" => "Entrez une cellule de saisie de ligne valide.",
            "DataTable_MissingInputMessage" => "Saisissez une cellule d'entrée de ligne ou une cellule d'entrée de colonne.",
            "DataTable_RowInputInsideRangeMessage" => "La cellule d'entrée de ligne ne peut pas se trouver à l'intérieur de la plage du tableau de données.",
            "DataTable_SameInputCellMessage" => "Les cellules d'entrée de ligne et de colonne doivent être différentes.",
            "GoalSeek_ByChangingCellRequiredMessage" => "Veuillez saisir l'adresse En changeant l'adresse de cellule.",
            "GoalSeek_CellsMustDifferMessage" => "La cellule Set et la cellule By change doivent être différentes.",
            "GoalSeek_InvalidCellAddressMessage" => "'{0}' n'est pas une adresse de cellule valide.",
            "GoalSeek_InvalidNumberMessage" => "'{0}' n'est pas un numéro valide.",
            "GoalSeek_SetCellRequiredMessage" => "Veuillez saisir l'adresse de cellule définie.",
            "ScenarioManager_EnterScenarioName" => "Saisissez un nom de scénario.",
            "ScenarioManager_EnterValidChangingCellsReference" => "Entrez une référence de cellule changeante valide.",
            "ScenarioManager_EnterValidResultCellsReference" => "Entrez une référence de cellule de résultat valide.",
            _ => throw new InvalidOperationException($"Missing independent French what-if warning golden: {key}"),
        };
        return string.Format(CultureInfo.GetCultureInfo("fr-FR"), template, arguments);
    }

    private static void SetGoalSeek(Window dialog, string setCell, string target, string changing)
    {
        Find<TextBox>(dialog, "GoalSeekSetCellBox").Text = setCell;
        Find<TextBox>(dialog, "GoalSeekTargetValueBox").Text = target;
        Find<TextBox>(dialog, "GoalSeekChangingCellBox").Text = changing;
    }
    private static double Number(Sheet sheet, string a1) => sheet.GetValue(CellAddress.Parse(a1, sheet.Id))
        .Should().BeOfType<NumberValue>().Subject.Value;
    private static void SeedScenario(ShippingWhatIfDialogFixture fixture)
    {
        fixture.Session.Workbook.Scenarios.Add(new WorkbookScenario("Existing synthetic scenario",
            [new ScenarioCellValue(fixture.Address("B1"), new NumberValue(7))], "Synthetic baseline", Hidden: true, Locked: true));
        fixture.Session.MarkSavedFromHost();
    }
    private static void AssertScenario(Workbook workbook, string name, string comment, double value = 1)
    {
        var scenario = workbook.Scenarios.Should().ContainSingle().Which;
        scenario.Name.Should().Be(name);
        scenario.Comment.Should().Be(comment);
        scenario.Hidden.Should().BeTrue();
        scenario.Locked.Should().BeTrue();
        var cell = scenario.ChangingCells.Should().ContainSingle().Which;
        cell.Address.ToA1().Should().Be("B1");
        cell.Value.Should().Be(new NumberValue(value));
    }
}
