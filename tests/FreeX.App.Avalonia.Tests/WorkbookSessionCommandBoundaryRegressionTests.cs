using FreeX.App.Services;
using FreeX.App.Presentation.Editing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorkbookSessionCommandBoundaryRegressionTests
{
    [Theory]
    [InlineData(CopyFromAboveMode.FormulaOrContent)]
    [InlineData(CopyFromAboveMode.Value)]
    public void CopyFromAbove_UsesActiveCellWithinExtendedSelection(CopyFromAboveMode mode)
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var selection = GridRange.Parse("B2:D4", sheet.Id);
        var active = selection.End;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("wrong source"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 4), new TextValue("active source"));
        session.SelectRanges(selection, [selection], active);

        session.CopyFromAbove(mode)!.Success.Should().BeTrue();
        sheet.GetValue(active).Should().Be(new TextValue("active source"));
        sheet.GetValue(selection.Start).Should().Be(BlankValue.Instance);
        session.SelectedRange.Should().Be(selection);
        session.ActiveCell.Should().Be(active);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(active).Should().Be(BlankValue.Instance);
    }

    [Fact]
    public void PasteKeepingSourceWidths_TilesWidthsAcrossSelectedDestinationAndUndoes()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var source = GridRange.Parse("A1:B1", sheet.Id);
        sheet.SetCell(source.Start, new NumberValue(1));
        sheet.SetCell(source.End, new NumberValue(2));
        sheet.ColumnWidths[1] = 21;
        sheet.ColumnWidths[2] = 32;
        for (uint col = 4; col <= 7; col++)
            sheet.ColumnWidths[col] = 10 + col;

        session.SelectRange(source);
        var clipboard = session.CopySelectedRangeText();
        session.SelectRange(GridRange.Parse("D1:G1", sheet.Id));
        var result = session.PasteSpecialClipboardAtActiveCell(
            clipboard, PasteCellsMode.All, default, keepSourceColumnWidths: true);

        result.Success.Should().BeTrue();
        for (uint col = 4; col <= 7; col++)
            sheet.ColumnWidths[col].Should().Be(col % 2 == 0 ? 21 : 32);
        session.UndoLastEdit().Success.Should().BeTrue();
        for (uint col = 4; col <= 7; col++)
            sheet.ColumnWidths[col].Should().Be(10 + col);
        session.RedoLastEdit().Success.Should().BeTrue();
        sheet.ColumnWidths[6].Should().Be(21);
        sheet.ColumnWidths[7].Should().Be(32);
    }

    [Fact]
    public void SharedReviewCommandBoundary_DoesNotDirtyAvaloniaSessionForNoOp()
    {
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);

        var result = session.ExecuteReviewCommand(
            new SetFreezePanesCommand(session.ActiveSheet.Id, frozenRows: 0, frozenCols: 0));

        result.Success.Should().BeTrue();
        result.IsNoOp.Should().BeTrue();
        session.IsDirty.Should().BeFalse();
        session.CanUndo.Should().BeFalse();
    }
}
