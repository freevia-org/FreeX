using System.Threading;

using Avalonia.Headless;

using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class IndependentWorkbookClipboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task CopyBetweenIndependentWindowsPreservesFormulaAndFormatting()
    {
        await Session.Dispatch(() =>
        {
            var source = new MainWindow([]);
            var destination = new MainWindow([]);
            try
            {
                source.Show();
                destination.Show();
                Assert.NotSame(source.Session.Workbook, destination.Session.Workbook);
                Assert.True(source.Session.CommitCellText("=1+2").Success);
                var color = new CellColor(17, 91, 143);
                Assert.True(source.Session.SetSelectedRangeFontColor(color).Success);
                var copy = source.Session.TryCopySelectedRangeText();
                Assert.True(copy.Success);
                var sheet = destination.Session.ActiveSheet;
                var target = new CellAddress(sheet.Id, 2, 2);
                destination.Session.SelectCell(target);

                var paste = destination.Session.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);
                Assert.True(paste.Success, paste.ErrorMessage);
                var cell = sheet.GetCell(target);
                Assert.NotNull(cell);
                Assert.Equal("1+2", cell.FormulaText);
                Assert.Equal(color, destination.Session.Workbook.GetStyle(cell.StyleId).ResolveFontColor(destination.Session.Workbook.Theme));
            }
            finally
            {
                source.Session.DiscardCellClipboard();
                source.AllowCloseWithoutDirtyPromptForParityCapture();
                destination.AllowCloseWithoutDirtyPromptForParityCapture();
                if (source.IsVisible)
                    source.Close();
                if (destination.IsVisible)
                    destination.Close();
            }
        }, CancellationToken.None);
    }
}
