using FluentAssertions;
using System.Text.RegularExpressions;

namespace FreeX.App.Host.Tests;

public sealed class HomeClipboardCommandSourceTests
{

    [Fact]
    public void ClearCommands_RefreshFormulaBarFromActiveCell()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.ClipboardCommands.cs");
        const string active = "var activeCell = SheetGrid.ActiveCell ?? selectedRange.Start;";
        Regex.Matches(source, Regex.Escape(active)).Count.Should().Be(2);
    }

    [Fact]
    public void KeepSourceColumnWidths_PreservesCopiedAreaGapsInSingleAndMultipleDestinationRoutes()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.ClipboardCommands.cs");
        const string wiredCommand = "new PasteColumnWidthsCommand(sheetId, clip.SourceRange, sheetDestinationRange.Start.Col, sheetDestinationRange.ColCount, clip.SourceAreas)";
        const string boundingBoxOnly = "new PasteColumnWidthsCommand(sheetId, clip.SourceRange, sheetDestinationRange.Start.Col, sheetDestinationRange.ColCount)";

        Regex.Matches(source, Regex.Escape(wiredCommand)).Count.Should().Be(2);
        source.Should().NotContain(boundingBoxOnly);
    }


    [Fact]
    public void CellPaste_RecordsTheCompletedSelection_AndOptionsUndoPreservesTheCopy()
    {
        var clipboard = DialogSourceTestSupport.ReadHostSources("MainWindow.ClipboardCommands.cs").ReplaceLineEndings("\n");
        var options = DialogSourceTestSupport.ReadHostSources("MainWindow.PasteOptions.cs");
        var execution = DialogSourceTestSupport.ReadHostSources("MainWindow.CommandExecution.cs");

        clipboard.Should().Contain("if (!pasteOutcome.IsNoOp)\n                    RecordCompletedCellPaste(clip.IsCut, pasteOutcome);");
        clipboard.Should().Contain("if (!externalPasteOutcome.IsNoOp)\n            RecordCompletedCellPaste(clipboardCutMoveCompleted: false, externalPasteOutcome);");
        clipboard.Should().Contain("SynchronizeWorkbookSessionSelection();\n        // The pasted rows that follow their content are fitted again, in the paste's undo step.\n        _session.RefitRowsAfterCellChanges(outcome.AffectedCells ?? []);\n        _session.RecordCompletedPaste(clipboardCutMoveCompleted);");
        options.Should().Contain("_session.LastPasteRange != pastedRange");
        options.Should().Contain("ApplyWorkbookSessionHistoryResult(_session.UndoLastPasteForOptions(), preservePasteCopy: true)");
        execution.Should().Contain("if (!result.IsNoOp && !preservePasteCopy)");
    }

    [Fact]
    public void ClipboardCommandHandlers_RouteThroughCopyPasteModesAndPasteSpecialPlanner()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.ClipboardCommands.cs");

        source.Should().Contain("private void CutBtn_Click(object sender, RoutedEventArgs e)   { ExecuteCopy(isCut: true); }");
        source.Should().Contain("private void CopyBtn_Click(object sender, RoutedEventArgs e)  { ExecuteCopy(); }");
        source.Should().Contain("private void PasteBtn_Click(object sender, RoutedEventArgs e) { ExecutePaste(); }");
        source.Should().Contain("private void PasteMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePaste();");
        source.Should().Contain("private void PasteValuesMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePaste(PasteMode.Values);");
        source.Should().Contain("private void PasteFormulasMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePaste(PasteMode.Formulas);");
        source.Should().Contain("private void PasteFormattingMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePaste(PasteMode.Formats);");
        source.Should().Contain("ExecutePaste(PasteMode.All, keepColumnWidths: true)");
        source.Should().Contain("PasteSpecialContentKind.ValuesAndSourceFormatting");
        source.Should().Contain("ExecutePaste(PasteMode.All, new PasteSpecialOptions(Transpose: true))");
        source.Should().Contain("private void PasteLinkMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePasteLink(transpose: false);");
        source.Should().Contain("private void PastePictureMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePasteAsPicture(isLinkedPicture: false);");
        source.Should().Contain("private void PasteLinkedPictureMenuItem_Click(object sender, RoutedEventArgs e) => ExecutePasteAsPicture(isLinkedPicture: true);");
        source.Should().Contain("ClipboardPastePlanner.ToCorePasteMode(mode)");
        source.Should().Contain("ClipboardPastePlanner.ShouldPreserveClipboardVisualAfterPaste(clip.IsCut)");
        source.Should().Contain("ApplyClipboardVisualStateAfterInternalPaste(sourceRange, preserveClipboardVisual)");
        source.Should().Contain("ShouldFillSelectedDestinationRange(clip.IsCut, options)");
        source.Should().Contain("CompletePasteSelection(");
        source.Should().Contain("expandToSelectedRange: expandPasteToSelectedRange");
        source.Should().Contain("CompleteExternalPasteSelection(capturedRows, expandToSelectedRange: true)");
        source.Should().Contain("PasteSpecialPlanner.CreatePlan(dlg.Selection)");
        source.Should().Contain("ExecutePaste(plan.PasteMode, plan.Options, plan.KeepColumnWidths");
    }

    [Fact]
    public void FormatPainterHandlers_CaptureSingleAndPersistentSources()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.FormatPainter.cs");

        source.Should().Contain("private void FormatPainterBtn_Click(object sender, RoutedEventArgs e)");
        source.Should().Contain("CaptureFormatPainterSource(persistent: false)");
        source.Should().Contain("private void FormatPainterBtn_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)");
        source.Should().Contain("if (e.ClickCount != 2) return;");
        source.Should().Contain("CaptureFormatPainterSource(persistent: true)");
    }

    private static void ShouldContainLocalizedMenuHeader(string menuItem, string expectedHeader)
    {
        var match = Regex.Match(menuItem, @"\bHeader=""(?<value>[^""]+)""");
        match.Success.Should().BeTrue("the paste menu item should declare a Header");

        var resolved = LocalizedXamlTestSupport.ResolveLocalizedValue(match.Groups["value"].Value)
            ?? string.Empty;
        resolved.Replace("_", string.Empty, StringComparison.Ordinal)
            .Should().Be(expectedHeader, "WPF access-key underscores are part of the Excel-style menu label");
    }

}
