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
    public async Task CopyBetweenIndependentWindowsPreservesConditionalFormattingAtCopyTimeAndUndo()
    {
        await Session.Dispatch(() =>
        {
            var source = new MainWindow([]);
            var destination = new MainWindow([]);
            try
            {
                var sourceSheet = source.Session.ActiveSheet;
                var sourceCell = source.Session.ActiveCell;
                Assert.True(source.Session.CommitCellText("1").Success);
                var rule = new ConditionalFormat
                {
                    AppliesTo = new GridRange(sourceCell, sourceCell),
                    RuleType = CfRuleType.Formula,
                    FormulaText = "A1>0",
                };
                sourceSheet.ConditionalFormats.Add(rule);
                var copy = source.Session.TryCopySelectedRangeText();
                Assert.True(copy.Success);
                rule.FormulaText = "A1<0";

                var targetSheet = destination.Session.ActiveSheet;
                var target = new CellAddress(targetSheet.Id, 2, 2);
                targetSheet.ConditionalFormats.Add(new ConditionalFormat
                {
                    AppliesTo = new GridRange(target, target),
                    RuleType = CfRuleType.Formula,
                    FormulaText = "B2=0",
                });
                destination.Session.SelectCell(target);
                var paste = destination.Session.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);
                Assert.True(paste.Success, paste.ErrorMessage);
                var pasted = Assert.Single(targetSheet.ConditionalFormats);
                Assert.Equal(new GridRange(target, target), pasted.AppliesTo);
                Assert.Equal("B2>0", pasted.FormulaText);
                Assert.True(destination.Session.UndoLastEdit().Success);
                Assert.Equal("B2=0", Assert.Single(targetSheet.ConditionalFormats).FormulaText);
            }
            finally
            {
                source.Session.DiscardCellClipboard();
                source.AllowCloseWithoutDirtyPromptForParityCapture();
                destination.AllowCloseWithoutDirtyPromptForParityCapture();
                source.Close();
                destination.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CopyBetweenIndependentWindowsPreservesMergedCellsAtCopyTimeAndUndo()
    {
        await Session.Dispatch(() =>
        {
            var source = new MainWindow([]);
            var destination = new MainWindow([]);
            try
            {
                var sheet = source.Session.ActiveSheet;
                var a1 = new CellAddress(sheet.Id, 1, 1);
                var b1 = new CellAddress(sheet.Id, 1, 2);
                var region = new GridRange(a1, b1);
                source.Session.SelectCell(a1);
                Assert.True(source.Session.CommitCellText("merged").Success);
                sheet.AddMergedRegion(region);
                source.Session.SelectRange(region);
                var copy = source.Session.TryCopySelectedRangeText();
                Assert.True(copy.Success);
                sheet.RemoveMergedRegion(region);

                var targetSheet = destination.Session.ActiveSheet;
                var b2 = new CellAddress(targetSheet.Id, 2, 2);
                var c2 = new CellAddress(targetSheet.Id, 2, 3);
                destination.Session.SelectCell(b2);
                var paste = destination.Session.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);
                Assert.True(paste.Success, paste.ErrorMessage);
                Assert.Contains(new GridRange(b2, c2), targetSheet.MergedRegions);
                Assert.True(destination.Session.UndoLastEdit().Success);
                Assert.Empty(targetSheet.MergedRegions);
            }
            finally
            {
                source.Session.DiscardCellClipboard();
                source.AllowCloseWithoutDirtyPromptForParityCapture();
                destination.AllowCloseWithoutDirtyPromptForParityCapture();
                source.Close();
                destination.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CopyBetweenIndependentWindowsPreservesValidationAtCopyTimeAndUndo()
    {
        await Session.Dispatch(() =>
        {
            var source = new MainWindow([]);
            var destination = new MainWindow([]);
            try
            {
                var sourceSheet = source.Session.ActiveSheet;
                var sourceCell = source.Session.ActiveCell;
                Assert.True(source.Session.CommitCellText("source").Success);
                var rule = new DataValidation
                {
                    AppliesTo = new GridRange(sourceCell, sourceCell),
                    Type = DvType.List,
                    Formula1 = "Yes,No",
                };
                sourceSheet.DataValidations.Add(rule);
                var copy = source.Session.TryCopySelectedRangeText();
                Assert.True(copy.Success);
                rule.Formula1 = "Changed";

                var targetSheet = destination.Session.ActiveSheet;
                var target = new CellAddress(targetSheet.Id, 2, 2);
                targetSheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(target, target),
                    Type = DvType.List,
                    Formula1 = "Old",
                });
                destination.Session.SelectCell(target);
                var paste = destination.Session.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);
                Assert.True(paste.Success, paste.ErrorMessage);
                var pasted = Assert.Single(targetSheet.DataValidations);
                Assert.Equal(new GridRange(target, target), pasted.AppliesTo);
                Assert.Equal("Yes,No", pasted.Formula1);
                Assert.True(destination.Session.UndoLastEdit().Success);
                Assert.Equal("Old", Assert.Single(targetSheet.DataValidations).Formula1);
            }
            finally
            {
                source.Session.DiscardCellClipboard();
                source.AllowCloseWithoutDirtyPromptForParityCapture();
                destination.AllowCloseWithoutDirtyPromptForParityCapture();
                source.Close();
                destination.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyBetweenIndependentWindowsPreservesCommentsAndUndo(bool threaded)
    {
        await Session.Dispatch(() =>
        {
            var source = new MainWindow([]);
            var destination = new MainWindow([]);
            try
            {
                source.Show();
                destination.Show();
                var sourceSheet = source.Session.ActiveSheet;
                var sourceCell = source.Session.ActiveCell;
                Assert.True(source.Session.CommitCellText("source").Success);
                if (threaded)
                    sourceSheet.ThreadedComments[sourceCell] = new ThreadedComment("thread", "Author");
                else
                {
                    sourceSheet.Comments[sourceCell] = "note";
                    sourceSheet.CommentAuthors[sourceCell] = "Author";
                    sourceSheet.ShownComments.Add(sourceCell);
                }

                var copy = source.Session.TryCopySelectedRangeText();
                Assert.True(copy.Success);
                var targetSheet = destination.Session.ActiveSheet;
                var target = new CellAddress(targetSheet.Id, 2, 2);
                targetSheet.Comments[target] = "previous";
                destination.Session.SelectCell(target);
                var paste = destination.Session.PasteClipboardTextAtActiveCell(copy.Text, clipboardMarker: copy.ClipboardMarker);
                Assert.True(paste.Success, paste.ErrorMessage);
                if (threaded)
                {
                    Assert.Equal("thread", targetSheet.ThreadedComments[target].Text);
                    Assert.False(targetSheet.Comments.ContainsKey(target));
                }
                else
                {
                    Assert.Equal("note", targetSheet.Comments[target]);
                    Assert.Equal("Author", targetSheet.CommentAuthors[target]);
                    Assert.Contains(target, targetSheet.ShownComments);
                }

                Assert.True(destination.Session.UndoLastEdit().Success);
                Assert.Equal("previous", targetSheet.Comments[target]);
                Assert.False(targetSheet.ThreadedComments.ContainsKey(target));
            }
            finally
            {
                source.Session.DiscardCellClipboard();
                source.AllowCloseWithoutDirtyPromptForParityCapture();
                destination.AllowCloseWithoutDirtyPromptForParityCapture();
                source.Close();
                destination.Close();
            }
        }, CancellationToken.None);
    }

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
