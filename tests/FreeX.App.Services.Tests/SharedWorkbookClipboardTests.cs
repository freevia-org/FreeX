using FluentAssertions;

using FreeX.App.Presentation.Editing;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class SharedWorkbookClipboardTests
{
    [Fact]
    public void IndependentWorkbooks_CopyPreservesFormulaAndRegistersSourceStyle()
    {
        var clipboard = new WorkbookClipboardSession();
        var factory = new WorkbookSessionFactory(workbookClipboardSession: clipboard);
        using var source = factory.CreateNew(240, 320);
        using var destination = factory.CreateNew(240, 320);
        var sourceAddress = source.ActiveCell;
        source.CommitCellText("=5*3").Success.Should().BeTrue();
        var sourceCell = source.ActiveSheet.GetCell(sourceAddress)!;
        sourceCell.StyleId = source.Workbook.RegisterStyle(new CellStyle { Bold = true, NumberFormat = "0.00" });
        var copy = source.TryCopySelectedRangeText();
        copy.Success.Should().BeTrue();

        var target = new CellAddress(destination.ActiveSheet.Id, 4, 4);
        destination.SelectCell(target);
        var paste = destination.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);

        paste.Success.Should().BeTrue();
        var pasted = destination.ActiveSheet.GetCell(target)!;
        pasted.FormulaText.Should().Be("5*3");
        var style = destination.Workbook.GetStyle(pasted.StyleId);
        style.Bold.Should().BeTrue();
        style.NumberFormat.Should().Be("0.00");
        source.ActiveSheet.GetCell(sourceAddress)!.FormulaText.Should().Be("5*3");
        destination.CanUndo.Should().BeTrue();
        destination.UndoLastEdit().Success.Should().BeTrue();
        source.ActiveSheet.GetCell(sourceAddress)!.FormulaText.Should().Be("5*3");
    }

    [Fact]
    public void IndependentWorkbooks_CutIsRejectedBeforeEitherWorkbookChanges()
    {
        var clipboard = new WorkbookClipboardSession();
        var factory = new WorkbookSessionFactory(workbookClipboardSession: clipboard);
        using var source = factory.CreateNew(240, 320);
        using var destination = factory.CreateNew(240, 320);
        var sourceAddress = source.ActiveCell;
        source.CommitCellText("source").Success.Should().BeTrue();
        var cut = source.TryCutSelectedRangeText();
        cut.Success.Should().BeTrue();
        var target = destination.ActiveCell;
        destination.CommitCellText("destination").Success.Should().BeTrue();
        var sourceHistory = source.UndoStackDepth;
        var destinationHistory = destination.UndoStackDepth;

        var paste = destination.PasteClipboardTextAtActiveCell(cut.Text, clipboardMarker: cut.ClipboardMarker);

        paste.Success.Should().BeFalse();
        paste.ErrorMessage.Should().Contain("between workbooks");
        source.ActiveSheet.GetValue(sourceAddress).Should().Be(new TextValue("source"));
        destination.ActiveSheet.GetValue(target).Should().Be(new TextValue("destination"));
        source.UndoStackDepth.Should().Be(sourceHistory);
        destination.UndoStackDepth.Should().Be(destinationHistory);
    }

    [Fact]
    public void IndependentWorkbookEditsAndDisposal_DoNotClearAnotherOwnersCopy()
    {
        var clipboard = new WorkbookClipboardSession();
        var factory = new WorkbookSessionFactory(workbookClipboardSession: clipboard);
        using var source = factory.CreateNew(240, 320);
        var other = factory.CreateNew(240, 320);
        source.CommitCellText("=7+1").Success.Should().BeTrue();
        var copy = source.TryCopySelectedRangeText();
        copy.Success.Should().BeTrue();

        other.CommitCellText("unrelated").Success.Should().BeTrue();
        other.Dispose();
        source.HasPendingClipboardMarquee.Should().BeTrue();

        var target = new CellAddress(source.ActiveSheet.Id, 3, 3);
        source.SelectCell(target);
        source.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker).Success.Should().BeTrue();
        source.ActiveSheet.GetCell(target)!.FormulaText.Should().Be("7+1");

        source.Dispose();
        clipboard.HasContent.Should().BeFalse();
    }
}
