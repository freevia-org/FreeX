using FluentAssertions;
using FreeX.App.Presentation.Editing;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class R202_CrossWorkbookInternalClipboardStyleTests
{
    [Fact]
    public void CopyInOneWorkbook_PasteInAnother_ResolvesStyleIdFromTheSourceWorkbook()
    {
        var clipboard = new WorkbookClipboardSession();
        var factory = new WorkbookSessionFactory(workbookClipboardSession: clipboard);

        var sourceWorkbook = new Workbook("Source");
        var sourceSheet = sourceWorkbook.AddSheet("Sheet1");
        sourceWorkbook.ActiveSheetIndex = 0;
        var sourceStyleId = sourceWorkbook.RegisterStyle(new CellStyle
        {
            Bold = true,
            FillColor = new CellColor(255, 255, 0)
        });
        var sourceAddress = new CellAddress(sourceSheet.Id, 1, 1);
        sourceSheet.SetCell(sourceAddress, new Cell
        {
            Value = new TextValue("source style"),
            StyleId = sourceStyleId
        });

        var destinationWorkbook = new Workbook("Destination");
        var destinationSheet = destinationWorkbook.AddSheet("Sheet1");
        destinationWorkbook.ActiveSheetIndex = 0;
        var destinationCollisionStyleId = destinationWorkbook.RegisterStyle(new CellStyle
        {
            Italic = true,
            FillColor = new CellColor(0, 112, 192)
        });
        sourceStyleId.Should().Be(destinationCollisionStyleId,
            "the two workbooks intentionally assign the same local style ID to different styles");

        var sourceSession = CreateSession(factory, sourceWorkbook);
        var destinationSession = CreateSession(factory, destinationWorkbook);
        sourceSession.SelectCell(sourceAddress);
        var copy = sourceSession.TryCopySelectedRangeText();
        copy.Success.Should().BeTrue();

        var destinationAddress = new CellAddress(destinationSheet.Id, 4, 3);
        destinationSession.SelectCell(destinationAddress);
        var paste = destinationSession.PasteClipboardTextAtActiveCell(
            copy.Text,
            clipboardMarker: copy.ClipboardMarker);

        paste.Success.Should().BeTrue();
        var pastedCell = destinationSheet.GetCell(destinationAddress);
        pastedCell.Should().NotBeNull();
        pastedCell!.Value.Should().Be(new TextValue("source style"));

        var pastedStyle = destinationWorkbook.GetStyle(pastedCell.StyleId);
        pastedStyle.Bold.Should().BeTrue();
        pastedStyle.FillColor.Should().Be(new CellColor(255, 255, 0));
        pastedStyle.Italic.Should().NotBe(true,
            "a source StyleId is workbook-local and must not alias the destination's unrelated style");
    }

    private static WorkbookSession CreateSession(WorkbookSessionFactory factory, Workbook workbook) =>
        factory.Create(
            new StartupWorkbookLoadResult(workbook, workbook.Name, $"Opened {workbook.Name}.", IsFallback: false),
            viewportHeight: 240,
            viewportWidth: 320);
}
