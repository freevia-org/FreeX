using System.Runtime.ExceptionServices;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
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

using System.Security.Cryptography;
using Free.Shared.Ribbon;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Panes;
using BindingFlags = System.Reflection.BindingFlags;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Normal startup/file-owner and actual pane/ribbon dispatch. Routed events are not physical input
// or a live Word policy witness. The same source deliberately contains run, mark and pPr revisions.
public sealed class NativeReviewResolutionProtectionTests
{
    private const string Token = "PROPERTIES_SOURCE";
    private static readonly string[] ResolutionIds = ["freew.accept-this", "freew.reject-this", "freew.accept-all", "freew.reject-all"];
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        Converters = { new SnapshotXElementConverter() },
    };

    [Fact]
    public void SourceSnapshotPreservesRawXmlValuesWithoutFollowingTheirParentGraph()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("Snapshot source"));
        var settings = new XElement("settings", new XAttribute("snapshotProbe", "original"));
        document.Preserved.OriginalSettings = settings;
        var before = Snapshot(document);
        Snapshot(document).Should().Be(before);
        settings.Attribute("snapshotProbe")!.Value = "changed";
        Snapshot(document).Should().NotBe(before, "raw XML is included rather than ignored to avoid its parent graph");
        settings.Attribute("snapshotProbe")!.Value = "original";
        Snapshot(document).Should().Be(before);
        document.Preserved.OriginalSettings.Should().BeSameAs(settings);
    }

    [Theory]
    [InlineData(ProtectionMode.ReadOnly, false)]
    [InlineData(ProtectionMode.None, true)]
    [InlineData(ProtectionMode.TrackChangesOnly, false)]
    [InlineData(ProtectionMode.CommentsOnly, false)]
    [InlineData(ProtectionMode.FillingForms, false)]
    public Task ActualSelectionProtectionEventDisablesResolutionWithoutErasingTheRowOrNavigation(ProtectionMode mode, bool final) =>
        InWindow(async (window, temporary) =>
        {
            var editor = window.Editor; var document = editor.Document;
            var owner = Field<OpenDocumentFileSession>(window, "_documentSession");
            owner.Document.Should().BeSameAs(document); owner.IsDirty.Should().BeFalse();
            var (pane, list, selected) = OpenAndSelectProperties(window);
            var original = selected.Entry; var paragraph = original.Paragraph; var revision = paragraph.ParagraphFormatRevision;
            revision.Should().NotBeNull();
            var top = editor.CaretTop; var left = editor.CaretLeft;
            top.Should().BeGreaterThan(0); left.Should().BeGreaterThan(0);
            AssertAvailability(window, pane, list, allowed: true);

            // Real setter -> canonical notification -> visible-pane refresh. Never call pane.Refresh here.
            if (final) editor.SetMarkedAsFinal(true); else editor.SetProtection(mode);
            Layout(window);
            selected = Selected(list);
            RevisionList.IsSameTarget(selected.Entry, original).Should().BeTrue();
            selected.Entry.Paragraph.Should().BeSameAs(paragraph);
            editor.CaretTop.Should().BeApproximately(top, 0.01); editor.CaretLeft.Should().BeApproximately(left, 0.01);
            AssertAvailability(window, pane, list, allowed: false);
            ClickRibbon(window, "freew.next-change"); ClickRibbon(window, "freew.previous-change");
            RevisionList.IsSameTarget(Selected(list).Entry, original).Should().BeTrue();
            var source = Snapshot(document); var state = owner.Editing.GetCommittedState(); var dirty = owner.IsDirty;
            var changed = 0; Action changedHandler = () => changed++;
            editor.DocumentChanged += changedHandler;
            var receipts = new List<DocumentCommittedTransition>();
            using (owner.Editing.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception))
            {
                try
                {
                    // Execute the real registered commands directly, even though their controls are disabled.
                    // This is an execution-guard control, not a fictional click on a disabled button.
                    foreach (var id in ResolutionIds) Command(window, id).Execute(RibbonCommandContext.Empty);
                    editor.AcceptRevision(original).Should().BeFalse(); editor.RejectRevision(original).Should().BeFalse();
                    editor.AcceptAllRevisions().Should().BeFalse(); editor.RejectAllRevisions().Should().BeFalse();
                    AssertSnapshot(document, source); owner.Editing.GetCommittedState().Should().Be(state);
                    owner.IsDirty.Should().Be(dirty); changed.Should().Be(0); receipts.Should().BeEmpty();
                    paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
                }
                finally { editor.DocumentChanged -= changedHandler; }
            }

            if (final) editor.SetMarkedAsFinal(false); else editor.SetProtection(ProtectionMode.None);
            Layout(window);
            RevisionList.IsSameTarget(Selected(list).Entry, original).Should().BeTrue();
            AssertAvailability(window, pane, list, allowed: true);
            var beforeResolve = Snapshot(document);
            Click(window, Selected(list).GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Reject")));
            paragraph.ParagraphFormatRevision.Should().BeNull(); paragraph.StyleId.Should().Be("Normal");
            editor.CanUndo.Should().BeTrue(); editor.Undo(); Layout(window); AssertSnapshot(document, beforeResolve);
            paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
            editor.Redo(); Layout(window); paragraph.ParagraphFormatRevision.Should().BeNull();
            var copy = Path.Combine(temporary.Path, "after-unlock.docx");
            (await window.SaveCopyToPathAsync(copy)).Should().BeTrue();
            var saved = DocxReader.Read(copy); ((Paragraph)saved.Blocks[3]).StyleId.Should().Be("Normal");
            ((Paragraph)saved.Blocks[3]).ParagraphFormatRevision.Should().BeNull();
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task UnprotectedRealPaneResolutionRemainsAvailableWithTrackingOnOrOff(bool tracking) =>
        InWindow(async (window, temporary) =>
        {
            var editor = window.Editor; editor.Document.TrackRevisions.Should().Be(tracking);
            var (pane, list, row) = OpenAndSelectProperties(window); AssertAvailability(window, pane, list, allowed: true);
            var paragraph = row.Entry.Paragraph; var revision = paragraph.ParagraphFormatRevision;
            var pending = Snapshot(editor.Document);
            ClickRibbon(window, "freew.reject-this");
            paragraph.ParagraphFormatRevision.Should().BeNull(); paragraph.StyleId.Should().Be("Normal");
            editor.Undo(); Layout(window); AssertSnapshot(editor.Document, pending);
            paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
            editor.Redo(); Layout(window); paragraph.ParagraphFormatRevision.Should().BeNull();
            var path = Path.Combine(temporary.Path, "unprotected.docx");
            (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
            ((Paragraph)DocxReader.Read(path).Blocks[3]).ParagraphFormatRevision.Should().BeNull();
        }, tracking: tracking);

    [Fact]
    public Task ReadOnlySourceFileDoesNotBecomeAProtectedInMemoryReviewDocument() =>
        InWindow(async (window, temporary) =>
        {
            var owner = Field<OpenDocumentFileSession>(window, "_documentSession");
            owner.IsReadOnly.Should().BeTrue(); window.Editor.Document.Protection.Mode.Should().Be(ProtectionMode.None);
            window.Editor.Document.MarkedAsFinal.Should().BeFalse();
            var originalPath = Path.Combine(temporary.Path, "source.docx"); var sourceHash = Digest(File.ReadAllBytes(originalPath));
            var (pane, list, row) = OpenAndSelectProperties(window); AssertAvailability(window, pane, list, allowed: true);
            Click(window, row.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Accept")));
            row.Entry.Paragraph.ParagraphFormatRevision.Should().BeNull(); owner.IsDirty.Should().BeTrue();
            Command(window, "freew.save").Execute(RibbonCommandContext.Empty);
            var target = Path.Combine(temporary.Path, "saved-as.docx"); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (owner.CurrentPath != target && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); }
            owner.CurrentPath.Should().Be(target); owner.IsReadOnly.Should().BeFalse(); owner.IsDirty.Should().BeFalse();
            Digest(File.ReadAllBytes(originalPath)).Should().Be(sourceHash);
            ((Paragraph)DocxReader.Read(target).Blocks[3]).ParagraphFormatRevision.Should().BeNull();
        }, readOnlySource: true);

    private static (ReviewingPane Pane, ListBox List, ReviewingPane.RevisionItemView Row) OpenAndSelectProperties(MainWindow window)
    {
        SelectReviewTab(window); ClickRibbon(window, "freew.reviewing-pane");
        var pane = window.GetVisualDescendants().OfType<ReviewingPane>().Single(); pane.IsVisible.Should().BeTrue();
        var list = pane.GetVisualDescendants().OfType<ListBox>().Single(); list.Items.Should().HaveCount(3);
        var row = list.Items.OfType<ReviewingPane.RevisionItemView>().Single(item => item.Entry.Target == RevisionEntryTarget.ParagraphProperties);
        list.SelectedIndex = -1; Layout(window); list.SelectedItem = row; Layout(window);
        Selected(list).Entry.Paragraph.PlainText.Should().Be(Token); window.Editor.CurrentParagraphStyleId.Should().Be("Heading1");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor);
        return (pane, list, Selected(list));
    }
    private static ReviewingPane.RevisionItemView Selected(ListBox list) =>
        list.SelectedItem.Should().BeOfType<ReviewingPane.RevisionItemView>().Which;
    private static void AssertAvailability(MainWindow window, ReviewingPane pane, ListBox list, bool allowed)
    {
        window.Editor.CanResolveRevisions.Should().Be(allowed);
        var rowButtons = list.Items.OfType<ReviewingPane.RevisionItemView>()
            .SelectMany(row => row.GetVisualDescendants().OfType<Button>()).ToArray();
        rowButtons.Should().HaveCount(6, "all three pending roles must expose both native row actions");
        foreach (var button in rowButtons)
            button.IsEnabled.Should().Be(allowed);
        var presentation = ReviewingPanePresentationPlanner.For(ReviewingPanePresentationProfile.DetailedAvalonia);
        var bulkButtons = pane.GetVisualDescendants().OfType<Button>().Where(button =>
            Equals(button.Content, presentation.Actions.AcceptAll.Label) || Equals(button.Content, presentation.Actions.RejectAll.Label)).ToArray();
        bulkButtons.Should().HaveCount(2);
        foreach (var button in bulkButtons)
            button.IsEnabled.Should().Be(allowed);
        foreach (var id in ResolutionIds)
        {
            Command(window, id).Should().BeAssignableTo<IRibbonStatefulCommand>().Which.GetState().IsEnabled.Should().Be(allowed);
            window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, id) && button.IsVisible).IsEnabled.Should().Be(allowed);
        }
        foreach (var id in new[] { "freew.next-change", "freew.previous-change" })
            window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, id) && button.IsVisible).IsEnabled.Should().BeTrue();
    }
    private static IRibbonCommand Command(MainWindow window, string id)
    {
        var registry = Field<IRibbonCommandRegistry>(window, "_ribbonRegistry");
        registry.TryGet(id, out var command).Should().BeTrue(); return command!;
    }
    private static T Field<T>(object source, string name) =>
        (T)source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source)!;
    private static string Snapshot(TextDocument document) =>
        JsonSerializer.Serialize(new { Document = document, Body = document.Blocks.Cast<object>().ToArray() }, SnapshotJsonOptions);
    private sealed class SnapshotXElementConverter : JsonConverter<XElement>
    {
        public override XElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException("The source snapshot converter only writes XML values.");
        public override void Write(Utf8JsonWriter writer, XElement value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(SaveOptions.DisableFormatting));
    }
    private static void AssertSnapshot(TextDocument document, string expected)
    {
        var actual = Snapshot(document);
        string.Equals(actual, expected, StringComparison.Ordinal).Should().BeTrue("the complete source payload must match (SHA256 {0} → {1})",
            Digest(System.Text.Encoding.UTF8.GetBytes(expected)), Digest(System.Text.Encoding.UTF8.GetBytes(actual)));
    }
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static TextDocument CreateDocument(bool tracking)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.TrackRevisions = tracking; document.DoNotTrackFormatting = false;
        var run = new global::FreeW.Core.Model.Run("Run source", DocumentEmbeddedFontTests.Formatting() with { Bold = true });
        run.FormatRevision = new(DocumentEmbeddedFontTests.Formatting(), "Run source", "2026-01-01T00:00:00Z");
        document.Blocks.Add(new Paragraph { Runs = { run } });
        document.Blocks.Add(new Paragraph("Mark source") { MarkRevision = RevisionKind.Inserted,
            MarkRevisionAuthor = "Mark source", MarkRevisionDateXml = "2026-01-02T00:00:00Z" });
        document.Blocks.Add(new Paragraph("Continuation source"));
        var previous = ParagraphFormatting.Default;
        document.Blocks.Add(new Paragraph { StyleId = "Heading1", Formatting = previous with { SpaceAfterPt = 24, SpaceAfterIsSet = true },
            ParagraphFormatRevision = new(previous, "Properties source", "2026-01-03T00:00:00Z") { PreviousStyle = new("Normal") },
            Runs = { new global::FreeW.Core.Model.Run(Token, DocumentEmbeddedFontTests.Formatting()) } });
        document.Blocks.Add(new Paragraph("Other source")); return document;
    }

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
    private static Task InWindow(Func<MainWindow, TestTemporaryDirectory, Task> action, bool readOnlySource = false, bool tracking = true) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(NativeReviewResolutionProtectionTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(CreateDocument(tracking), path);
        if (readOnlySource) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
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
                pickDocumentSaveTargetAsync: _ => Task.FromResult<FreeWDocumentSavePickerResult?>(new(Path.Combine(temporary.Path, "saved-as.docx"))),
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, store, "review-policy-" + Guid.NewGuid().ToString("N"));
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
            if (readOnlySource) try { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
        return true;
    }, CancellationToken.None);
}
