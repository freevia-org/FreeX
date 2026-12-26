using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorkbookSessionCommandBoundaryRegressionTests
{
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
