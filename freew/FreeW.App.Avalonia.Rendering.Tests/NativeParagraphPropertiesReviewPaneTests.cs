using System.Runtime.ExceptionServices;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Actual normal pane/ribbon controls for the BODY paragraph-properties row. Routed test
/// events prove native control dispatch, not physical mouse/keyboard or Word UI behavior.</summary>
public sealed class NativeParagraphPropertiesReviewPaneTests
{
    private const string Token = "BODY_PROPERTIES_TARGET";
    private const string OtherToken = "UNRELATED_BODY";
    private const string Reviewer = "Native reviewer";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("pane", false)]
    [InlineData("pane", true)]
    [InlineData("ribbon", false)]
    [InlineData("ribbon", true)]
    public Task ActualPropertiesRowResolvesOnlyItsStyleRevisionWithOneUndoStep(string route, bool accept) =>
        InWindow(async (window, temporary) =>
        {
            var editor = window.Editor; var document = editor.Document;
            document.TrackRevisions.Should().BeTrue(); document.DoNotTrackFormatting.Should().BeFalse();
            document.Blocks.Should().HaveCount(3); document.Blocks[0].Should().BeOfType<Table>();
            var paragraph = document.Blocks[1].Should().BeOfType<Paragraph>().Which;
            paragraph.PlainText.Should().Be(Token); paragraph.StyleId.Should().Be("Normal");
            paragraph.ParagraphFormatRevision.Should().BeNull();
            var originalRun = paragraph.Runs.Should().ContainSingle().Which;
            var originalRunFormatting = originalRun.Formatting; var originalFormatting = paragraph.Formatting;
            var table = document.Blocks[0]; var other = document.Blocks[2];
            var tableBefore = JsonSerializer.Serialize((object)table); var otherBefore = JsonSerializer.Serialize((object)other);
            var original = Snapshot(document);
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();

            SelectReviewTab(window); ClickRibbon(window, "freew.reviewing-pane");
            var pane = window.GetVisualDescendants().OfType<ReviewingPane>().Single();
            pane.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(pane).Should().BeSameAs(window);
            var list = pane.GetVisualDescendants().OfType<ListBox>().Single();
            list.Items.Should().ContainSingle().Which.Should().BeOfType<ReviewingPane.RevisionItemView>()
                .Which.Entry.Target.Should().Be(RevisionEntryTarget.ParagraphMark);

            editor.RevisionAuthor = Reviewer; editor.Focus().Should().BeTrue();
            editor.FindNext(Token).Should().BeTrue();
            editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(paragraph);
            editor.ApplyNamedStyle("Quote").Should().Be("Quote"); Layout(window);
            var revision = paragraph.ParagraphFormatRevision; revision.Should().NotBeNull();
            revision!.PreviousStyle.Should().NotBeNull(); revision.PreviousStyle!.StyleId.Should().Be("Normal");
            revision.Author.Should().Be(Reviewer); revision.DateXml.Should().NotBeNullOrWhiteSpace();
            paragraph.StyleId.Should().Be("Quote"); AssertUntouchedSource();

            // The pane was already visible: only the real DocumentChanged refresh can add this row.
            list.Items.Should().HaveCount(2);
            var properties = list.Items.OfType<ReviewingPane.RevisionItemView>()
                .Should().ContainSingle(item => item.Entry.Target == RevisionEntryTarget.ParagraphProperties).Which;
            properties.Entry.Paragraph.Should().BeSameAs(paragraph); properties.Entry.Run.Should().BeNull();
            properties.Entry.Kind.Should().Be(RevisionEntryKind.Formatting);
            properties.Entry.BlockIndex.Should().Be(2, "two earlier table-cell paragraphs precede body block1 in the flattened walk");
            document.Blocks.IndexOf(paragraph).Should().Be(1);
            var rowText = properties.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToArray();
            rowText.Should().Contain("Formatting").And.Contain(Reviewer).And.Contain(Token);

            // Capture the real start-caret geometry with the pane already open, then navigate away.
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left }); Layout(window);
            editor.SelectedText.Should().BeEmpty(); editor.CurrentParagraphStyleId.Should().Be("Quote");
            var targetTop = editor.CaretTop; var targetLeft = editor.CaretLeft;
            targetTop.Should().BeGreaterThan(0); targetLeft.Should().BeGreaterThan(0);
            editor.FindNext(OtherToken).Should().BeTrue(); editor.CurrentParagraphStyleId.Should().Be("Normal");
            list.SelectedIndex = -1; Layout(window);
            list.SelectedItem = properties; Layout(window);
            // Selection renders a new set of native row controls; retain its current selected row.
            properties = list.SelectedItem.Should().BeOfType<ReviewingPane.RevisionItemView>().Which;
            properties.Entry.Target.Should().Be(RevisionEntryTarget.ParagraphProperties);
            properties.Entry.Paragraph.Should().BeSameAs(paragraph);
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
            editor.CurrentParagraphStyleId.Should().Be("Quote"); editor.SelectedText.Should().BeEmpty();
            editor.CellCaretInfo.Should().BeNull();
            editor.CaretTop.Should().BeApproximately(targetTop, 0.01);
            editor.CaretLeft.Should().BeApproximately(targetLeft, 0.01);

            var pending = Snapshot(document);
            var pendingPath = Path.Combine(temporary.Path, "pending.docx");
            (await window.SaveCopyToPathAsync(pendingPath)).Should().BeTrue();
            Snapshot(document).Should().Be(pending); AssertSaved(pendingPath, "Quote", pendingRevision: true);
            properties = list.SelectedItem.Should().BeOfType<ReviewingPane.RevisionItemView>().Which;
            properties.Entry.Target.Should().Be(RevisionEntryTarget.ParagraphProperties);

            if (route == "pane")
            {
                var button = properties.GetVisualDescendants().OfType<Button>()
                    .Single(item => Equals(item.Content, accept ? "Accept" : "Reject"));
                Click(window, button);
            }
            else ClickRibbon(window, accept ? "freew.accept-this" : "freew.reject-this");
            Layout(window);
            paragraph.StyleId.Should().Be(accept ? "Quote" : "Normal");
            paragraph.ParagraphFormatRevision.Should().BeNull(); AssertUntouchedSource();
            list.Items.Should().ContainSingle().Which.Should().BeOfType<ReviewingPane.RevisionItemView>()
                .Which.Entry.Target.Should().Be(RevisionEntryTarget.ParagraphMark);
            var resolved = Snapshot(document);
            editor.CanUndo.Should().BeTrue(); editor.Undo(); Layout(window);
            Snapshot(document).Should().Be(pending); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
            editor.CanRedo.Should().BeTrue(); AssertUntouchedSource();
            editor.Redo(); Layout(window); Snapshot(document).Should().Be(resolved); AssertUntouchedSource();

            var resolvedPath = Path.Combine(temporary.Path, "resolved.docx");
            (await window.SaveCopyToPathAsync(resolvedPath)).Should().BeTrue();
            Snapshot(document).Should().Be(resolved);
            AssertSaved(resolvedPath, accept ? "Quote" : "Normal", pendingRevision: false);

            // Exactly one resolution step sits above the independently accepted style application.
            editor.Undo(); Layout(window); Snapshot(document).Should().Be(pending);
            editor.Undo(); Layout(window); Snapshot(document).Should().Be(original);
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue(); AssertUntouchedSource();
            editor.Redo(); Layout(window); Snapshot(document).Should().Be(pending);
            paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
            editor.Redo(); Layout(window); Snapshot(document).Should().Be(resolved);
            editor.CanRedo.Should().BeFalse(); AssertUntouchedSource();

            void AssertUntouchedSource()
            {
                document.Blocks.Should().HaveCount(3); document.Blocks[0].Should().BeSameAs(table);
                document.Blocks[1].Should().BeSameAs(paragraph); document.Blocks[2].Should().BeSameAs(other);
                JsonSerializer.Serialize((object)table).Should().Be(tableBefore); JsonSerializer.Serialize((object)other).Should().Be(otherBefore);
                paragraph.Formatting.Should().BeSameAs(originalFormatting);
                paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
                originalRun.Text.Should().Be(Token); originalRun.StyleId.Should().Be("Emphasis");
                originalRun.Formatting.Should().BeSameAs(originalRunFormatting); originalRun.FormatRevision.Should().BeNull();
                originalRun.Revision.Should().Be(RevisionKind.None);
                paragraph.MarkRevision.Should().Be(RevisionKind.Inserted);
                paragraph.MarkRevisionAuthor.Should().Be("Mark sentinel");
                paragraph.MarkRevisionDateXml.Should().Be("2026-01-02T03:04:05Z");
            }
            void AssertSaved(string path, string style, bool pendingRevision)
            {
                var saved = DocxReader.Read(path); var savedParagraph = (Paragraph)saved.Blocks[1];
                savedParagraph.StyleId.Should().Be(style); savedParagraph.PlainText.Should().Be(Token);
                savedParagraph.MarkRevision.Should().Be(RevisionKind.Inserted);
                savedParagraph.Runs.Should().ContainSingle().Which.StyleId.Should().Be("Emphasis");
                if (!pendingRevision) savedParagraph.ParagraphFormatRevision.Should().BeNull();
                else
                {
                    savedParagraph.ParagraphFormatRevision.Should().NotBeNull();
                    savedParagraph.ParagraphFormatRevision!.PreviousStyle!.StyleId.Should().Be("Normal");
                    savedParagraph.ParagraphFormatRevision.Author.Should().Be(Reviewer);
                    savedParagraph.ParagraphFormatRevision.DateXml.Should().Be(revision.DateXml);
                }
            }
        });

    private static TextDocument CreateDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Properties.Clear();
        document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 240; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([120, 120]);
        for (var index = 0; index < 2; index++)
        {
            var cellParagraph = table.Rows[0].Cells[index].Paragraphs.Single();
            cellParagraph.Runs.Clear(); cellParagraph.Runs.Add(new global::FreeW.Core.Model.Run("TABLE_" + index, DocumentEmbeddedFontTests.Formatting()));
        }
        document.Blocks.Add(table);
        var target = new Paragraph { StyleId = "Normal", Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true },
            MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Mark sentinel", MarkRevisionDateXml = "2026-01-02T03:04:05Z" };
        target.Runs.Add(new global::FreeW.Core.Model.Run(Token, DocumentEmbeddedFontTests.Formatting()) { StyleId = "Emphasis" });
        document.Blocks.Add(target);
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new global::FreeW.Core.Model.Run(OtherToken, DocumentEmbeddedFontTests.Formatting()) } });
        return document;
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private static void SelectReviewTab(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "review")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter").ApplyTemplate();
        Layout(window); tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "review")); Layout(window);
    }
    private static void ClickRibbon(MainWindow window, string command) => Click(window,
        window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, command) && item.IsVisible));
    private static void Click(MainWindow window, Button button)
    {
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(button).Should().BeSameAs(window);
        button.Focus().Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
    }
    private static void Layout(MainWindow window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static Task InWindow(Func<MainWindow, TestTemporaryDirectory, Task> action) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(NativeParagraphPropertiesReviewPaneTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(CreateDocument(), path);
        using (var zip = ZipFile.OpenRead(path))
            foreach (var name in new[] { "docProps/core.xml", "docProps/app.xml" })
                if (zip.GetEntry(name) is { } entry)
                {
                    using var stream = entry.Open();
                    XDocument.Load(stream).Descendants().Where(element => element.Name.LocalName is
                        "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                        .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value),
                            "the authored source fixture must not carry personal author/company/path metadata");
                }
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        var autosaves = new List<FreeWAutosaveSession>();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([path], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, store, "paragraph-review-" + Guid.NewGuid().ToString("N"));
                    autosaves.Add(session); return session;
                }) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); await action(window, temporary);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try
                {
                    window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
                catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var session in autosaves) try { session.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
        return true;
    }, CancellationToken.None);
}
