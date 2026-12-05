using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class StartupEditorKeyboardFocusTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private readonly TestTemporaryDirectory _temporary = new("FreeW.StartupFocus-");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ShownActiveWindowAcceptsTheFirstTextInputWithoutAnEditorClick(bool openDocument) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current!;
        var fluent = new FluentTheme();
        application.Styles.Add(fluent);
        MainWindow? window = null;
        string? sourcePath = null;
        byte[]? sourceBytes = null;
        try
        {
            if (openDocument)
            {
                sourcePath = Path.Combine(_temporary.Path, "source.docx");
                var document = DocumentEmbeddedFontTests.Document();
                document.Blocks.Clear();
                document.Blocks.Add(new FreeW.Core.Model.Paragraph("existing"));
                DocxWriter.Write(document, sourcePath);
                sourceBytes = File.ReadAllBytes(sourcePath);
            }
            window = new MainWindow(sourcePath is null ? [] : [sourcePath], new FreeWOptions(),
                new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.IsVisible.Should().BeTrue();
            window.IsActive.Should().BeTrue();
            window.Editor.IsVisible.Should().BeTrue();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor,
                "the first text input after opening a document must already target its live editor");

            var before = window.Editor.PlainText;
            window.KeyTextInput("STARTUPMARK");
            Dispatcher.UIThread.RunJobs();
            window.Editor.PlainText.Should().Be("STARTUPMARK" + before);
            window.Editor.CanUndo.Should().BeTrue();
            window.Editor.Undo();
            window.Editor.PlainText.Should().Be(before);
            window.Editor.Redo();
            window.Editor.PlainText.Should().Be("STARTUPMARK" + before);
            if (sourcePath is not null) File.ReadAllBytes(sourcePath).Should().Equal(sourceBytes!);
        }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            application.Styles.Remove(fluent).Should().BeTrue();
        }
    }, CancellationToken.None);

    [Fact]
    public Task OpenedTableDocumentTargetsItsFirstCellWithoutAPointerClick() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var table = FreeW.Core.Model.Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(new FreeW.Core.Model.Paragraph("FIRST_CELL"));
        document.Blocks.Add(table);
        var path = Path.Combine(_temporary.Path, "table-first.docx");
        DocxWriter.Write(document, path);
        var originalBytes = File.ReadAllBytes(path);
        WithWindow(window =>
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.IsActive.Should().BeTrue();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor);
            var accepted = window.Editor.Document.Blocks[0].Should().BeOfType<FreeW.Core.Model.Table>().Subject;
            var cell = accepted.Rows[0].Cells[0];
            var caret = window.Editor.CaretTableCell();
            caret.Should().NotBeNull("opening a document starts at its first editable content, including a table cell");
            caret!.Value.Table.Should().BeSameAs(accepted);
            caret.Value.RowIndex.Should().Be(0);
            caret.Value.ColumnIndex.Should().Be(0);
            window.KeyTextInput("STARTUPMARK");
            Dispatcher.UIThread.RunJobs();
            cell.Paragraphs[0].PlainText.Should().Be("STARTUPMARKFIRST_CELL");
            window.Editor.Document.Blocks.OfType<FreeW.Core.Model.Paragraph>()
                .Should().OnlyContain(paragraph => paragraph.PlainText.Length == 0);
            window.Editor.Undo();
            cell.Paragraphs[0].PlainText.Should().Be("FIRST_CELL");
            window.Editor.Redo();
            cell.Paragraphs[0].PlainText.Should().Be("STARTUPMARKFIRST_CELL");
            File.ReadAllBytes(path).Should().Equal(originalBytes);
        }, path);
    }, CancellationToken.None);

    [Fact]
    public Task ActivationDoesNotReplaceTheUsersToolbarFocus() => Session.Dispatch(() =>
        WithWindow(window =>
        {
            // Let startup focus establish the live formatting target before using its toolbar.
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var before = window.Editor.PlainText;
            var size = window.GetVisualDescendants().OfType<ComboBox>()
                .Single(control => Equals(control.Tag, "freew.font-size") && control.IsVisible);
            var text = size.GetVisualDescendants().OfType<TextBox>().Single();
            text.Focus().Should().BeTrue();
            var other = new Window { Width = 200, Height = 100 };
            try
            {
                other.Show();
                other.Activate();
                Dispatcher.UIThread.RunJobs();
                window.Activate();
                Dispatcher.UIThread.RunJobs();
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(text);
                window.Editor.PlainText.Should().Be(before);
            }
            finally { other.Close(); }
        }), CancellationToken.None);

    [Fact]
    public Task StartupCallbackDoesNotReplaceAnOwnedDialogsFocus() => Session.Dispatch(() =>
        WithWindow(window =>
        {
            var before = window.Editor.PlainText;
            var text = new TextBox();
            var dialog = new Window { Content = text, Width = 200, Height = 100 };
            try
            {
                dialog.Show(window);
                dialog.Activate();
                text.Focus().Should().BeTrue();
                Dispatcher.UIThread.RunJobs();
                dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(text);
                window.Editor.PlainText.Should().Be(before);
            }
            finally { dialog.Close(); }
        }), CancellationToken.None);

    private static void WithWindow(Action<MainWindow> action, string? sourcePath = null)
    {
        var application = global::Avalonia.Application.Current!;
        var fluent = new FluentTheme();
        application.Styles.Add(fluent);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(sourcePath is null ? [] : [sourcePath], new FreeWOptions(),
                new InMemoryApplicationOptionsStore<FreeWOptions>(),
                printService: new NoPrinterService(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true);
            window.Show();
            window.Activate();
            window.UpdateLayout();
            action(window);
        }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            application.Styles.Remove(fluent).Should().BeTrue();
        }
    }

    public void Dispose() => _temporary.Dispose();

    private sealed class NoPrinterService : IPlatformPrintService
    {
        public bool IsSupported => false;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.NoPrinters, [], null));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("This focus fixture must not submit a print job.");
    }
}
