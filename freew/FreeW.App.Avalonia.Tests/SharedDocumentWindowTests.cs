using Avalonia;
using Avalonia.Input;
using Free.Shared.AppServices;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class SharedDocumentWindowTests
{
    // These editor tests do not exercise crash recovery. Do not scan or offer the
    // machine's recovery snapshots while showing a headless window.
    [Fact]
    public Task PeerEdit_DiscardsTableDocumentEdgeProjection() =>
        HeadlessUiThread.RunAsync(async () =>
        {
            using var temp = new TestTemporaryDirectory("FreeW.SharedEdge-");
            var first = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            MainWindow? second = null;
            first.Show();
            try
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(new Paragraph("first"));
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0] = new TableCell("middle");
                document.Blocks.Add(table);
                document.Blocks.Add(new Paragraph("last"));
                first.SharedWindowEditor.LoadDocument(document);
                second = first.OpenSharedDocumentWindow();
                Assert.NotNull(second);

                var view = first.SharedWindowEditor;
                view.PlaceCaretInCell(1, 0, 0, 0, 2);
                Assert.True(view.TryHandleMacBodyNavigation(new KeyEventArgs
                {
                    Key = Key.Up,
                    KeyModifiers = KeyModifiers.Meta | KeyModifiers.Shift
                }, isMacOS: true));
                Assert.Equal("first\nmi", view.SelectedText);
                // The projection holds paragraph identities and offsets from before the peer edit.
                var projection = view.GetType().GetField("_tableDocumentEdgeSelection",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.NotNull(projection);
                Assert.NotNull(projection.GetValue(view));

                second.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 0);
                second.SharedWindowEditor.InsertText("Peer ");
                Assert.Equal("Peer first", ((Paragraph)document.Blocks[0]).PlainText);
                Assert.Empty(view.SelectedText);
                Assert.Null(projection.GetValue(view));
                second.SharedWindowEditor.Undo();
                Assert.Equal("first", ((Paragraph)document.Blocks[0]).PlainText);
                Assert.Null(projection.GetValue(view));
            }
            finally
            {
                if (second is { IsVisible: true })
                    await second.TryCloseForApplicationQuitAsync();
                if (first.IsVisible)
                    await first.TryCloseForApplicationQuitAsync();
            }
        });

    [Fact]
    public Task CellTypingAndPaste_CancelPeerPreviewBeforeMutating() =>
        HeadlessUiThread.RunAsync(async () =>
        {
            using var temp = new TestTemporaryDirectory("FreeW.SharedCells-");
            var first = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            MainWindow? second = null;
            first.Show();
            try
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(new Paragraph("Body"));
                var table = Table.Create(1, 2);
                table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("Cell"));
                document.Blocks.Add(table);
                first.SharedWindowEditor.LoadDocument(document);
                second = first.OpenSharedDocumentWindow();
                Assert.NotNull(second);

                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 0);
                first.SharedWindowEditor.PreviewParagraphStyle("Heading1");
                Assert.Equal("Heading1", ((Paragraph)document.Blocks[0]).StyleId);
                second.SharedWindowEditor.PlaceCaretInCell(1, 0, 0, 0, 0);
                second.SharedWindowEditor.InsertText("Typed ");
                Assert.Null(((Paragraph)document.Blocks[0]).StyleId);
                Assert.Contains("Typed", string.Concat(table.Rows[0].Cells[0].Paragraphs[0].Runs.Select(run => run.Text)));

                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 0);
                first.SharedWindowEditor.PreviewParagraphStyle("Heading1");
                var source = TextDocument.CreateEmpty();
                source.Blocks.Clear();
                var sourceTable = Table.Create(1, 2);
                sourceTable.Rows[0].Cells[0].Paragraphs.Clear();
                sourceTable.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("Paste A"));
                sourceTable.Rows[0].Cells[1].Paragraphs.Clear();
                sourceTable.Rows[0].Cells[1].Paragraphs.Add(new Paragraph("Paste B"));
                source.Blocks.Add(sourceTable);
                second.SharedWindowEditor.SetCellBlockSelection(1, 0, 0, 0, 1);
                Assert.True(second.SharedWindowEditor.PasteKeepSourceFormatting(source));
                Assert.Null(((Paragraph)document.Blocks[0]).StyleId);
                var pastedTable = Assert.IsType<Table>(document.Blocks[1]);
                Assert.Contains("Paste A", string.Concat(pastedTable.Rows[0].Cells[0].Paragraphs[0].Runs.Select(run => run.Text)));
                Assert.Contains("Paste B", string.Concat(pastedTable.Rows[0].Cells[1].Paragraphs[0].Runs.Select(run => run.Text)));
                second.SharedWindowEditor.Undo();
                var restoredTable = Assert.IsType<Table>(document.Blocks[1]);
                Assert.Contains("Typed", string.Concat(restoredTable.Rows[0].Cells[0].Paragraphs[0].Runs.Select(run => run.Text)));
            }
            finally
            {
                if (second is { IsVisible: true })
                    await second.TryCloseForApplicationQuitAsync();
                if (first.IsVisible)
                    await first.TryCloseForApplicationQuitAsync();
            }
        });

    [Fact]
    public Task PassivePeerLayout_DoesNotCancelPreviewOrSplitTypingUndo() =>
        HeadlessUiThread.RunAsync(async () =>
        {
            using var temp = new TestTemporaryDirectory("FreeW.PassivePeer-");
            var first = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            MainWindow? second = null;
            first.Show();
            try
            {
                second = first.OpenSharedDocumentWindow();
                Assert.NotNull(second);
                first.SharedWindowEditor.AutoCorrectEnabled = false;
                void Type(string text) => first.SharedWindowEditor.RaiseEvent(new TextInputEventArgs
                    { RoutedEvent = InputElement.TextInputEvent, Text = text });
                Type("a");
                second.SharedWindowEditor.Measure(new Size(816, 1056));
                second.SharedWindowEditor.Arrange(new Rect(0, 0, 816, 1056));
                _ = second.SharedWindowEditor.Document.PlainText;
                _ = second.SharedWindowEditor.CanUndo;
                Type("b");
                first.SharedWindowEditor.Undo();
                Assert.Equal("", first.SharedWindowEditor.Document.PlainText);

                first.SharedWindowEditor.PreviewParagraphStyle("Heading1");
                second.SharedWindowEditor.Measure(new Size(816, 1056));
                second.SharedWindowEditor.Arrange(new Rect(0, 0, 816, 1056));
                Assert.Equal("Heading1", ((Paragraph)second.SharedWindowEditor.Document.Blocks[0]).StyleId);
                first.SharedWindowEditor.CancelParagraphStylePreview();
                Assert.Null(((Paragraph)first.SharedWindowEditor.Document.Blocks[0]).StyleId);
            }
            finally
            {
                if (second is { IsVisible: true })
                    await second.TryCloseForApplicationQuitAsync();
                if (first.IsVisible)
                    await first.TryCloseForApplicationQuitAsync();
            }
        });

    [Fact]
    public Task PeerChanges_ClearStaleSelectionsAndShareReviewAndPreviewState() =>
        HeadlessUiThread.RunAsync(async () =>
        {
            using var temp = new TestTemporaryDirectory("FreeW.SharedSelection-");
            var first = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            MainWindow? second = null;
            first.Show();
            try
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Blocks.Add(new Paragraph("Original"));
                first.SharedWindowEditor.LoadDocument(document);
                second = first.OpenSharedDocumentWindow();
                Assert.NotNull(second);
                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 3);
                second.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 0);
                second.SharedWindowEditor.InsertText("Peer ");
                Assert.Empty(first.SharedWindowEditor.SelectedText);
                Assert.Equal("Peer Original", document.PlainText.Trim());

                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 4);
                second.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 5);
                second.SharedWindowEditor.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Delete
                });
                Assert.Empty(first.SharedWindowEditor.SelectedText);
                Assert.Equal("Original", document.PlainText.Trim());
                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 3);
                second.SharedWindowEditor.Undo();
                Assert.Empty(first.SharedWindowEditor.SelectedText);
                Assert.Equal("Peer Original", document.PlainText.Trim());
                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 3);
                second.SharedWindowEditor.InsertTable(2, 2);
                Assert.Empty(first.SharedWindowEditor.SelectedText);
                Assert.Contains(document.Blocks, block => block is Table);
                second.SharedWindowEditor.Undo();
                Assert.DoesNotContain(document.Blocks, block => block is Table);

                Assert.True(first.SharedWindowEditor.ToggleTrackChanges());
                Assert.True(second.SharedWindowEditor.TrackChangesEnabled);
                second.SharedWindowEditor.InsertText("Tracked ");
                Assert.Contains(document.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs),
                    run => run.Revision == RevisionKind.Inserted);
                Assert.False(second.SharedWindowEditor.ToggleTrackChanges());
                Assert.False(first.SharedWindowEditor.TrackChangesEnabled);
                first.SharedWindowEditor.SetProtection(ProtectionMode.ReadOnly);
                Assert.True(second.SharedWindowEditor.IsEditingLocked);
                second.SharedWindowEditor.SetProtection(ProtectionMode.None);
                Assert.False(first.SharedWindowEditor.IsEditingLocked);
                first.SharedWindowEditor.SetProtection(ProtectionMode.TrackChangesOnly);
                Assert.True(second.SharedWindowEditor.TrackChangesEnabled);
                second.SharedWindowEditor.SetProtection(ProtectionMode.None);
                Assert.False(first.SharedWindowEditor.TrackChangesEnabled);

                first.SharedWindowEditor.PreviewParagraphStyle("Heading1");
                Assert.Equal("Heading1", ((Paragraph)document.Blocks[0]).StyleId);
                second.SharedWindowEditor.InsertText("After ");
                Assert.Null(((Paragraph)document.Blocks[0]).StyleId);
                first.SharedWindowEditor.PreviewParagraphStyle("Heading1");
                var path = Path.Combine(temp.Path, "baseline.docx");
                Assert.True(await first.SaveSharedWindowToPathAsync(path));
                Assert.Null(((Paragraph)DocxReader.Read(path).Blocks[0]).StyleId);
            }
            finally
            {
                if (second is { IsVisible: true })
                    await second.TryCloseForApplicationQuitAsync();
                if (first.IsVisible)
                    await first.TryCloseForApplicationQuitAsync();
            }
        });

    [Fact]
    public Task PreviewAndDocumentSwitch_PreserveTheOtherWindowsDocumentAndHistory() =>
        HeadlessUiThread.RunAsync(async () =>
        {
            using var temp = new TestTemporaryDirectory("FreeW.SharedPreview-");
            var first = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            MainWindow? second = null;
            first.Show();
            try
            {
                var template = TextDocument.CreateEmpty();
                template.Blocks.Clear();
                template.Blocks.Add(new Paragraph("Dear «Name»"));
                first.SharedWindowEditor.LoadDocument(template);
                second = first.OpenSharedDocumentWindow();
                Assert.NotNull(second);

                first.MailMergeForTests.LoadRecipientsCsv("Name\nAlice");
                first.MailMergeForTests.TogglePreview();
                Assert.True(first.MailMergeForTests.Session.IsPreviewing);
                Assert.Contains("Alice", first.SharedWindowEditor.Document.PlainText);
                Assert.Same(template, second.SharedWindowEditor.Document);
                second.SharedWindowEditor.InsertText("Peer ");
                second.SharedWindowEditor.PreviewParagraphStyle("Heading1");
                Assert.Equal("Heading1", ((Paragraph)template.Blocks[0]).StyleId);
                var path = Path.Combine(temp.Path, "template.docx");
                Assert.True(await first.SaveSharedWindowToPathAsync(path));
                Assert.Null(((Paragraph)template.Blocks[0]).StyleId);
                Assert.Null(((Paragraph)DocxReader.Read(path).Blocks[0]).StyleId);
                Assert.Contains("«Name»", DocxReader.Read(path).PlainText);
                Assert.DoesNotContain("Alice", DocxReader.Read(path).PlainText);
                Assert.Equal(path, second.SharedWindowPath);

                first.MailMergeForTests.TogglePreview();
                Assert.Same(template, first.SharedWindowEditor.Document);
                first.SharedWindowEditor.Undo();
                Assert.DoesNotContain("Peer ", template.PlainText);
                first.LoadDocumentContent(TextDocument.CreateEmpty());
                Assert.NotSame(first.SharedWindowEditor.Document, second.SharedWindowEditor.Document);
                second.SharedWindowEditor.InsertText("Remaining ");
                Assert.Contains("Remaining ", template.PlainText);
                Assert.True(await second.SaveSharedWindowToPathAsync(path));
                Assert.True(await first.SaveSharedWindowToPathAsync(Path.Combine(temp.Path, "new.docx")));
                Assert.True(await second.TryCloseForApplicationQuitAsync());
                Assert.True(await first.TryCloseForApplicationQuitAsync());
            }
            finally
            {
                if (second is { IsVisible: true })
                    await second.TryCloseForApplicationQuitAsync();
                if (first.IsVisible)
                    await first.TryCloseForApplicationQuitAsync();
            }
        });

    [Fact]
    public Task NewWindow_SharesEditsHistoryAndSaveIdentity_ButKeepsIndependentCaret() =>
        HeadlessUiThread.RunAsync(async () =>
        {
            using var temp = new TestTemporaryDirectory("FreeW.SharedWindows-");
            var prompts = 0;
            var decision = SaveChangesPrompt.Cancel;
            var first = new MainWindow([], new FreeWOptions(),
                ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json")),
                promptSaveChangesAsync: _ => { prompts++; return Task.FromResult(decision); },
                suppressStartupRecoveryOffer: true);
            MainWindow? second = null;
            first.Show();
            try
            {
                first.SharedWindowEditor.InsertText("Original");
                second = first.OpenSharedDocumentWindow();
                Assert.NotNull(second);
                Assert.Same(first.SharedWindowEditor.Document, second.SharedWindowEditor.Document);
                Assert.True(second.SharedWindowIsDirty);
                first.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 3);
                second.SharedWindowEditor.SetSelectionRangePublic(0, 0, 0, 0);
                Assert.Equal("Ori", first.SharedWindowEditor.SelectedText);
                Assert.Empty(second.SharedWindowEditor.SelectedText);
                second.SharedWindowEditor.InsertText("Peer ");
                Assert.Contains("Peer ", ((Paragraph)first.SharedWindowEditor.Document.Blocks[0]).PlainText);
                first.SharedWindowEditor.Undo();
                Assert.Equal("Original", ((Paragraph)second.SharedWindowEditor.Document.Blocks[0]).PlainText);
                second.SharedWindowEditor.Redo();
                Assert.Contains("Peer ", ((Paragraph)first.SharedWindowEditor.Document.Blocks[0]).PlainText);

                var path = Path.Combine(temp.Path, "shared.docx");
                Assert.True(await second.SaveSharedWindowToPathAsync(path));
                Assert.Equal(path, first.SharedWindowPath);
                Assert.Equal(path, second.SharedWindowPath);
                Assert.False(first.SharedWindowIsDirty);
                Assert.False(second.SharedWindowIsDirty);
                Assert.Contains("Peer ", ((Paragraph)DocxReader.Read(path).Blocks[0]).PlainText);

                second.SharedWindowEditor.InsertText("more ");
                Assert.True(first.SharedWindowIsDirty);
                Assert.True(await second.TryCloseForApplicationQuitAsync());
                Assert.Equal(0, prompts);
                Assert.False(await first.TryCloseForApplicationQuitAsync());
                Assert.Equal(1, prompts);
                Assert.True(first.SharedWindowIsDirty);
                decision = SaveChangesPrompt.DontSave;
                Assert.True(await first.TryCloseForApplicationQuitAsync());
                Assert.Equal(2, prompts);
            }
            finally
            {
                if (second is { IsVisible: true })
                    await second.TryCloseForApplicationQuitAsync();
                if (first.IsVisible)
                {
                    decision = SaveChangesPrompt.DontSave;
                    await first.TryCloseForApplicationQuitAsync();
                }
            }
        });
}
