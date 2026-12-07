using FreeW.App.Presentation.Shell;
using BindingFlags = System.Reflection.BindingFlags;
using System.Runtime.CompilerServices;
using Avalonia.Input;
using FreeW.App.Presentation.Editing;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Actual native owner and gallery dispatch; no injected target or validation-host path.</summary>
public sealed class NativeNamedStyleTargetRoutingTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly string[] Surfaces = ["body", "cell", "header", "footer", "footnote", "endnote"];
    public static IEnumerable<object[]> Cases => Surfaces.SelectMany(surface =>
        new[] { "paragraph", "character", "linked" }.SelectMany(kind =>
            new[] { "direct", "ui" }.Select(route => new object[] { surface, kind, route })));

    [Theory]
    [MemberData(nameof(Cases))]
    public Task NamedStyleUsesTheNativeOwnerWithCanonicalUndoAndSavedStyleLinks(string surface, string kind, string route) =>
        VerifyRouting(surface, kind, route, ordered: false);

    public static IEnumerable<object[]> OrderedNoteCases => new[] { "footnote", "endnote" }.SelectMany(surface =>
        new[] { "paragraph", "character", "linked" }.SelectMany(kind =>
            new[] { "direct", "ui" }.Select(route => new object[] { surface, kind, route })));

    [Theory]
    [MemberData(nameof(OrderedNoteCases))]
    public Task OrderedNestedNoteCellUsesCanonicalStyleAndSharedHistory(string surface, string kind, string route) =>
        VerifyRouting(surface, kind, route, ordered: true);

    private Task VerifyRouting(string surface, string kind, string route, bool ordered) =>
        InWindow(async window =>
        {
            var document = window.Editor.Document; Layout(window);
            window.Editor.FindNext("BODY_TARGET").Should().BeTrue(); Focus(window, window.Editor);
            var target = Target(document, surface); var token = Token(surface);
            var editor = SelectOwner(window, surface); editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
            editor.SelectedText.Should().Be(token); editor.IsEditingLocked.Should().BeFalse();
            if (!ordered) editor.CanFormatParagraphSelection.Should().BeTrue();
            editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(target);
            if (surface is "footnote" or "endnote") window.Editor.SelectedText.Should().Be("BODY_TARGET");
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
            var before = Snapshot(document); var unrelated = Snapshot(document, token, kind);
            var requested = kind == "paragraph" ? "Quote" : kind == "character" ? "Strong" : "Heading1";
            var effective = kind == "linked" ? "Heading1Char" : requested;
            if (ordered)
            {
                // The native note style adapter uses its typed note owner, not the generic
                // body/header/footer paragraph-formatting capability. This is acquisition only;
                // the operation below still uses the real direct or gallery/dialog route.
                var admission = editor.CaptureNamedStyleTarget(); admission.Should().NotBeNull();
                editor.CanApplyNamedStyle(admission!, requested).Should().BeTrue();
            }
            Observe("before", window, editor, target, surface, kind, route);
            if (route == "direct") editor.ApplyNamedStyle(requested).Should().Be(requested);
            else ActivateStyleUi(window, requested, kind);
            Layout(window); target = Target(document, surface);
            Observe("after", window, editor, target, surface, kind, route);

            if (kind == "paragraph") target.StyleId.Should().Be(effective);
            else
            {
                target.StyleId.Should().Be("Original");
                AssertCharacterStyle(document, target, token, effective);
            }
            Snapshot(document, token, kind).Should().Be(unrelated,
                "stale body text, other stories, note marks, direct paragraph state and every unselected run remain authored as before");
            FocusWasRestoredToOwner(window, editor);
            window.Editor.CanUndo.Should().BeTrue(); window.Editor.CanRedo.Should().BeFalse();
            AssertPaint(editor, document, token, effective);
            var after = Snapshot(document);
            window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
            window.Editor.Redo(); Layout(window); Snapshot(document).Should().Be(after);
            window.Editor.CanRedo.Should().BeFalse(); AssertPaint(editor, document, token, effective);

            using var temporary = new TestTemporaryDirectory(nameof(NativeNamedStyleTargetRoutingTests));
            var path = Path.Combine(temporary.Path, "named-style.docx");
            (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
            Snapshot(document).Should().Be(after, "public Save Copy cannot rewrite the accepted source graph");
            window.Editor.CanUndo.Should().BeTrue(); window.Editor.CanRedo.Should().BeFalse();
            var reopened = DocxReader.Read(path);
            ParagraphStyleLinks(reopened).Should().Equal(ParagraphStyleLinks(document));
            AllParagraphs(reopened).Select(paragraph => paragraph.PlainText).Should()
                .Equal(AllParagraphs(document).Select(paragraph => paragraph.PlainText));
            var savedTarget = Target(reopened, surface);
            if (kind == "paragraph") savedTarget.StyleId.Should().Be(effective);
            else AssertCharacterStyle(reopened, savedTarget, token, effective);
            window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
        }, ordered);

    public static IEnumerable<object[]> NestedPreviewCases => new[] { "cell", "header", "footer", "footnote", "endnote" }
        .SelectMany(surface => new[] { "paragraph", "linked" }.Select(kind => new object[] { surface, kind }));

    [Theory]
    [MemberData(nameof(NestedPreviewCases))]
    public Task NativeHoverPaintCancelAndCommitKeepTheOriginalCanonicalOwner(string surface, string kind) =>
        InWindow(async window =>
        {
            var document = window.Editor.Document;
            window.Editor.FindNext("BODY_TARGET").Should().BeTrue();
            var editor = SelectOwner(window, surface); var token = Token(surface);
            editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
            var before = Snapshot(document);
            var styleId = kind == "paragraph" ? "Quote" : "Heading1";
            var effective = kind == "paragraph" ? "Quote" : "Heading1Char";
            var style = StyleSwatch(window, styleId);
            HoverStyle(window, style, enter: true); Layout(window);
            Snapshot(document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse();
            AssertPaint(editor, document, token, effective);
            HoverStyle(window, style, enter: false); Layout(window);
            Snapshot(document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse();
            AssertCanonicalPaintAndNoStyleColor(editor, document, token, effective);
            HoverStyle(window, style, enter: true); Layout(window);
            style.Focus().Should().BeTrue(); // expected focus transition must not recapture the body
            style.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
            if (kind == "paragraph") Target(document, surface).StyleId.Should().Be(effective);
            else AssertCharacterStyle(document, Target(document, surface), token, effective);
            FocusWasRestoredToOwner(window, editor);
            var accepted = Snapshot(document); accepted.Should().NotBe(before);
            window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
            window.Editor.Redo(); Layout(window); Snapshot(document).Should().Be(accepted);
            await Task.CompletedTask;
        });

    [Theory]
    [InlineData("footnote", false)]
    [InlineData("endnote", false)]
    [InlineData("footnote", true)]
    [InlineData("endnote", true)]
    public Task OrderedAndRootNoteStyleCaptureRefusesLockAndRetiredModal(string surface, bool ordered) =>
        InWindow(async window =>
        {
            var document = window.Editor.Document;
            window.Editor.FindNext("BODY_TARGET").Should().BeTrue();
            var editor = SelectOwner(window, surface); var token = Token(surface);
            editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
            var target = Target(document, surface); var intent = editor.CaptureNamedStyleTarget(); intent.Should().NotBeNull();
            var originalControl = target.BlockContentControl; var beforeLock = Snapshot(document);
            var originalRuns = target.Runs.ToArray(); var originalStyle = target.StyleId; var originalCatalog = document.Styles.ToArray();
            var locked = new BlockContentControl(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
            target.BlockContentControl = locked;
            try
            {
                // Ordered wrappers are frozen owners: this deliberately external replacement is
                // invalid-wrapper staleness, not a claim that the ordered graph remains valid.
                if (ordered)
                {
                    Action readRoots = () => _ = surface == "footnote"
                        ? document.Footnotes[47].OrderedBlocks : document.Endnotes[48].OrderedBlocks;
                    readRoots.Should().Throw<NoteStoryIntegrityException>();
                }
                editor.ApplyNamedStyle(intent!, "Quote").Should().BeNull();
                target.BlockContentControl.Should().BeSameAs(locked); target.StyleId.Should().Be(originalStyle);
                target.Runs.Should().Equal(originalRuns); window.Editor.CanUndo.Should().BeFalse();
                document.Styles.Keys.Should().Equal(originalCatalog.Select(pair => pair.Key));
                originalCatalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
            }
            finally { target.BlockContentControl = originalControl; }
            Snapshot(document).Should().Be(beforeLock, "restore only the fixture's external wrapper replacement before comparing the full valid graph");
            Focus(window, editor);
            var before = Snapshot(document);
            ActivateStyleUi(window, "Strong", "character", (dialog, apply) =>
            {
                var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
                pane.ShowAndSelect(surface != "footnote", surface == "footnote" ? 48 : 47); Layout(window);
                apply.IsEnabled.Should().BeFalse("the original modal style intent was retired");
            });
            Snapshot(document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse();
            document.Styles.ContainsKey("IntenseEmphasis").Should().BeFalse();
            editor.ApplyNamedStyle(intent!, "IntenseEmphasis").Should().BeNull(); Snapshot(document).Should().Be(before);
            await Task.CompletedTask;
        }, ordered);

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public Task RetiredHoverCannotCommitItsStyleToTheReplacementNote(string surface) => InWindow(async window =>
    {
        var document = window.Editor.Document; window.Editor.FindNext("BODY_TARGET").Should().BeTrue();
        var editor = SelectOwner(window, surface); editor.FindNext(Token(surface)).Should().BeTrue(); Focus(window, editor);
        var style = StyleSwatch(window, "Quote"); HoverStyle(window, style, enter: true); Layout(window);
        var before = Snapshot(document); window.Editor.CanUndo.Should().BeFalse();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(surface != "footnote", surface == "footnote" ? 48 : 47); Layout(window);
        var second = StyleSwatch(window, "Heading1");
        HoverStyle(window, second, enter: true); Layout(window);
        second.Focus().Should().BeTrue(); second.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        Snapshot(document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse();
        // Explicit cancellation is the boundary that admits a new gesture on the new live note.
        HoverStyle(window, second, enter: false); Layout(window);
        var replacement = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        var replacementSurface = surface == "footnote" ? "endnote" : "footnote";
        replacement.FindNext(Token(replacementSurface)).Should().BeTrue(); Focus(window, replacement);
        HoverStyle(window, style, enter: true); Layout(window);
        style.Focus().Should().BeTrue(); style.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        Target(document, replacementSurface).StyleId.Should().Be("Quote");
        Target(document, surface).StyleId.Should().Be("Original"); window.Editor.CanUndo.Should().BeTrue();
        window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
        await Task.CompletedTask;
    });

    [Theory]
    [InlineData("body", false, "paragraph")]
    [InlineData("body", false, "character")]
    [InlineData("footnote", false, "paragraph")]
    [InlineData("footnote", false, "character")]
    [InlineData("footnote", true, "paragraph")]
    [InlineData("footnote", true, "character")]
    public Task LazyBuiltInStyleDefinitionBelongsToCanonicalCatalogAndTheSameUndoGesture(string surface, bool ordered, string kind) =>
        InWindow(async window =>
        {
            var document = window.Editor.Document; var editor = SelectOwner(window, surface); var token = Token(surface);
            editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
            var id = kind == "paragraph" ? "IntenseQuote" : "IntenseEmphasis";
            document.Styles.ContainsKey(id).Should().BeFalse(); editor.Document.Styles.ContainsKey(id).Should().BeFalse();
            var before = Snapshot(document); var title = window.Title; var existing = document.Styles.ToArray();
            var fileOwner = (OpenDocumentFileSession)typeof(MainWindow).GetField("_documentSession", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var saved = fileOwner.Editing.GetCommittedState(); saved.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            saved.Identity.Should().NotBeNull(); saved.Identity.Should().Be(fileOwner.SavedIdentity); fileOwner.IsDirty.Should().BeFalse();
            editor.ApplyNamedStyle(id).Should().Be(id); Layout(window);
            document.Styles.ContainsKey(id).Should().BeTrue("the canonical file, not just its note projection, owns style resources");
            editor.Document.Styles.ContainsKey(id).Should().BeTrue();
            var acceptedState = fileOwner.Editing.GetCommittedState();
            acceptedState.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            acceptedState.Identity.Should().NotBe(saved.Identity); fileOwner.IsDirty.Should().BeTrue();
            var added = document.Styles[id]; var target = Target(document, surface);
            if (kind == "paragraph") target.StyleId.Should().Be(id);
            else target.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.StyleId == id);
            var paint = BodyTableGlyphPdfSaveTests.Capture(editor.Render, Color.Parse(added.Run.ColorHex!));
            paint.Text.Should().Contain(token);
            var after = Snapshot(document); window.Editor.CanUndo.Should().BeTrue();
            using var temporary = new TestTemporaryDirectory(nameof(LazyBuiltInStyleDefinitionBelongsToCanonicalCatalogAndTheSameUndoGesture));
            var path = Path.Combine(temporary.Path, "lazy-style.docx"); (await window.SaveCopyToPathAsync(path)).Should().BeTrue();
            var reopened = DocxReader.Read(path); reopened.Styles.ContainsKey(id).Should().BeTrue();
            reopened.Styles[id].Run.Should().Be(added.Run); reopened.Styles[id].BasedOnStyleId.Should().Be(added.BasedOnStyleId);
            if (kind == "paragraph") Target(reopened, surface).StyleId.Should().Be(id);
            else Target(reopened, surface).Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.StyleId == id);
            window.Editor.Undo(); Layout(window); Snapshot(document).Should().Be(before);
            document.Styles.ContainsKey(id).Should().BeFalse(); editor.Document.Styles.ContainsKey(id).Should().BeFalse();
            window.Title.Should().Be(title, "Undo restores the actual saved source, including its catalog");
            var undoneState = fileOwner.Editing.GetCommittedState();
            undoneState.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            undoneState.Identity.Should().Be(saved.Identity); fileOwner.IsDirty.Should().BeFalse();
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
            existing.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
            window.Editor.Redo(); Layout(window); Snapshot(document).Should().Be(after);
            document.Styles[id].Should().BeSameAs(added); window.Editor.CanRedo.Should().BeFalse();
            var redoneState = fileOwner.Editing.GetCommittedState();
            redoneState.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            redoneState.Identity.Should().Be(acceptedState.Identity); fileOwner.IsDirty.Should().BeTrue();
        }, ordered);

    public static IEnumerable<object[]> TrackedRefusalCases =>
        from ordered in new[] { false, true }
        from forced in new[] { false, true }
        from kind in new[] { "paragraph", "character" }
        select new object[] { ordered, forced, kind };

    [Theory]
    [MemberData(nameof(TrackedRefusalCases))]
    public Task TrackedNoteStyleLimitationNeverSeedsOrSilentlyAppliesAnUntrackedStyle(bool ordered, bool forced, string kind) =>
        InWindow(async window =>
        {
            var document = window.Editor.Document; var editor = SelectOwner(window, "footnote");
            editor.FindNext(Token("footnote")).Should().BeTrue(); Focus(window, editor);
            editor.TrackChangesEnabled.Should().BeTrue(); document.TrackRevisions.Should().Be(!forced);
            var before = Snapshot(document); var title = window.Title; var catalog = document.Styles.ToArray();
            var missing = kind == "paragraph" ? "IntenseQuote" : "Emphasis";
            document.Styles.ContainsKey(missing).Should().BeFalse();
            var intent = editor.CaptureNamedStyleTarget(); intent.Should().NotBeNull();
            editor.CanApplyNamedStyle(intent!, missing).Should().BeFalse();
            editor.ApplyNamedStyle(intent!, missing).Should().BeNull();
            var present = kind == "paragraph" ? "Quote" : "Strong";
            editor.ApplyNamedStyle(present).Should().BeNull();
            if (kind == "paragraph")
            {
                var swatch = StyleSwatch(window, present); HoverStyle(window, swatch, enter: true); Layout(window);
                AssertCanonicalPaintAndNoStyleColor(editor, document, Token("footnote"), present);
                swatch.Focus().Should().BeTrue(); swatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
                HoverStyle(window, swatch, enter: false);
            }
            else ActivateStyleUi(window, present, kind, (dialog, apply) =>
                apply.IsEnabled.Should().BeFalse("this bounded adapter has no tracked note-style representation"));
            Snapshot(document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse(); window.Title.Should().Be(title);
            document.Styles.Keys.Should().Equal(catalog.Select(pair => pair.Key));
            catalog.Should().OnlyContain(pair => ReferenceEquals(pair.Value, document.Styles[pair.Key]));
            Target(document, "footnote").StyleId.Should().Be("Original");
            await Task.CompletedTask;
        }, ordered, document =>
        {
            document.TrackRevisions = !forced;
            if (forced) document.Protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
        });

    [Theory]
    [InlineData("cell", "paragraph")]
    [InlineData("cell", "character")]
    [InlineData("header", "paragraph")]
    [InlineData("header", "character")]
    [InlineData("footnote", "paragraph")]
    [InlineData("footnote", "character")]
    public Task AcceptedNativeStyleHistoryDoesNotRetainTheRetiredProducer(string surface, string kind) =>
        Session.Dispatch<bool>(() =>
        {
            var document = CreateDocument(); using var open = new OpenDocumentEditingSession(document);
            using var peer = new DocumentView(); peer.AttachDocument(open); LayoutView(peer);
            var before = Snapshot(document);
            var accepted = ApplyStyleAndRetire(open, surface, kind);
            peer.CanUndo.Should().BeTrue(); peer.Undo(); Snapshot(document).Should().Be(before);
            peer.Redo(); Snapshot(document).Should().Be(accepted.After);
            Collect(accepted.Origin); accepted.Origin.IsAlive.Should().BeFalse(
                "accepted named-style history must retain source data, not transient native capture/factory callbacks");
            open.AttachedViewCount.Should().Be(1);
            peer.Undo(); Snapshot(document).Should().Be(before);
            GC.KeepAlive(peer); GC.KeepAlive(open); return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData("paragraph")]
    [InlineData("character")]
    public Task FinishedVisibleStyleGestureReleasesClosedOriginWindowAndPeerReplays(string kind) =>
        Session.Dispatch<bool>(() =>
        {
            using var temporary = new TestTemporaryDirectory("freew-native-style-window-retirement-");
            var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme);
            RetiredWindowStyle? accepted = null;
            try
            {
                accepted = ApplyVisibleStyleAndCloseOrigin(temporary.Path, kind);
                var peer = accepted.Peer; var document = peer.Editor.Document;
                peer.Editor.Undo(); Layout(peer); Snapshot(document).Should().Be(accepted.Before);
                peer.Editor.Redo(); Layout(peer); Snapshot(document).Should().Be(accepted.After);
                Collect(accepted.Origin); accepted.Origin.IsAlive.Should().BeFalse(
                    "a finished gallery/Manage Apply gesture must release the closed producer while its peer keeps the source/history");
                peer.Editor.Undo(); Layout(peer); Snapshot(document).Should().Be(accepted.Before);
                GC.KeepAlive(peer); return true;
            }
            finally { if (accepted is not null) { accepted.Peer.Close(); Pump(); accepted.Peer.IsVisible.Should().BeFalse(); } app.Styles.Remove(theme); }
        }, CancellationToken.None);

    private sealed record RetiredWindowStyle(WeakReference Origin, MainWindow Peer, string Before, string After);
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static RetiredWindowStyle ApplyVisibleStyleAndCloseOrigin(string directory, string kind)
    {
        var path = Path.Combine(directory, "source.docx"); DocxSnapshotCodec.Write(CreateDocument(), path);
        var source = new MainWindow([path], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
            promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
            loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(directory, "recent.json"))) { Width = 1920, Height = 1100 };
        MainWindow? peer = null;
        try
        {
            source.Show(); Layout(source); var document = source.Editor.Document;
            source.Editor.FindNext("BODY_TARGET").Should().BeTrue(); var editor = SelectOwner(source, "cell");
            editor.FindNext(Token("cell")).Should().BeTrue(); Focus(source, editor); var before = Snapshot(document);
            ActivateStyleUi(source, kind == "paragraph" ? "Quote" : "Strong", kind);
            var after = Snapshot(document); after.Should().NotBe(before);
            using (Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => { if (window is MainWindow candidate) peer = candidate; }))
                typeof(MainWindow).GetMethod("OpenNewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null);
            Pump(); peer.Should().NotBeNull(); peer!.Editor.Document.Should().BeSameAs(document);
            var weak = new WeakReference(source); source.Close(); Pump(); source.IsVisible.Should().BeFalse();
            return new(weak, peer, before, after);
        }
        catch
        {
            foreach (var dialog in source.OwnedWindows.ToArray()) dialog.Close();
            source.Close(); peer?.Close(); Pump(); throw;
        }
    }

    private sealed record RetiredStyle(WeakReference Origin, string After);
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static RetiredStyle ApplyStyleAndRetire(OpenDocumentEditingSession open, string surface, string kind)
    {
        var origin = new DocumentView();
        if (surface == "footnote") origin.AttachNoteDocument(new TextDocument(), open, 47, true, "1");
        else origin.AttachDocument(open);
        LayoutView(origin);
        if (surface == "cell") origin.PlaceCaretInCell(1, 0, 0, 0, 0);
        else if (surface == "header") origin.PlaceCaretInHeaderFooter(false, 0, 0);
        origin.FindNext(Token(surface)).Should().BeTrue();
        var style = kind == "paragraph" ? "Quote" : "Strong";
        origin.ApplyNamedStyle(style).Should().Be(style);
        var target = Target(open.Document, surface);
        if (kind == "paragraph") target.StyleId.Should().Be(style);
        else AssertCharacterStyle(open.Document, target, Token(surface), style);
        var result = new RetiredStyle(new WeakReference(origin), Snapshot(open.Document));
        origin.Dispose(); return result;
    }
    private static void LayoutView(DocumentView view)
    { view.ShowRuler = false; view.Measure(new Size(900, double.PositiveInfinity)); view.Arrange(new Rect(0, 0, 900, Math.Max(700, view.DesiredSize.Height))); Pump(); }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect(WeakReference reference)
    {
        for (var index = 0; index < 5 && reference.IsAlive; index++)
        { Pump(); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    }

    private static TextDocument CreateDocument(bool ordered = false)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting(); document.UseWordApplicationDefaultRunFormatting = false;
        var inherited = RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = null, ColorHex = null,
            LanguageTag = "en-GB", CharacterSpacingPt = 0.25 };
        Paragraph Literal(string token)
        {
            var paragraph = new Paragraph { StyleId = "Original", MarkFormatting = inherited };
            paragraph.Runs.Add(new Run(token, inherited)); return paragraph;
        }
        document.Styles["Original"] = new DocumentStyle { Id = "Original", Name = "Original", Run = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#212121" } };
        document.Styles["Quote"] = new DocumentStyle { Id = "Quote", Name = "Quote", Run = StyleFormatting("#702080", 24) };
        document.Styles["Strong"] = new DocumentStyle { Id = "Strong", Name = "Strong", Type = StyleType.Character, Run = StyleFormatting("#167A41", 20) };
        document.Styles["Heading1"] = new DocumentStyle { Id = "Heading1", Name = "Heading 1", LinkedStyleId = "Heading1Char", Run = StyleFormatting("#702080", 24) };
        document.Styles["Heading1Char"] = new DocumentStyle { Id = "Heading1Char", Name = "Heading 1 Char", Type = StyleType.Character, LinkedStyleId = "Heading1", Run = StyleFormatting("#285CA8", 22) };
        document.Styles["Marker"] = new DocumentStyle { Id = "Marker", Name = "Marker", Type = StyleType.Character,
            Run = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7, ColorHex = "#666666", VerticalAlign = VerticalAlign.Superscript } };
        document.Blocks.Add(Literal(Token("body")));
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Literal(Token("cell"))); document.Blocks.Add(table);
        var references = Literal("REFERENCES "); references.Runs.Add(Run.FootnoteReference(47)); references.Runs.Add(Run.EndnoteReference(48)); document.Blocks.Add(references);
        document.Header = new HeaderFooter { Paragraphs = { Literal(Token("header")) } };
        document.Footer = new HeaderFooter { Paragraphs = { Literal(Token("footer")) } };
        foreach (var footnote in new[] { true, false })
        {
            var paragraph = Literal(Token(footnote ? "footnote" : "endnote"));
            paragraph.Runs.Insert(0, new Run(string.Empty, document.Styles["Marker"].Run)
                { StyleId = "Marker", NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
            if (footnote) document.Footnotes[47] = new Footnote(47) { Content = { paragraph } };
            else document.Endnotes[48] = new Endnote(48) { Content = { paragraph } };
        }
        if (ordered)
        {
            foreach (var footnote in new[] { true, false })
            {
                var target = footnote ? document.Footnotes[47].Content[0] : document.Endnotes[48].Content[0];
                var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs.Clear();
                nested.Rows[0].Cells[0].Paragraphs.Add(target);
                var orderedTable = Table.Create(1, 1); var cell = orderedTable.Rows[0].Cells[0];
                cell.Paragraphs.Clear(); cell.Paragraphs.Add(Literal(footnote ? "FOOTNOTE_TAIL" : "ENDNOTE_TAIL"));
                cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0);
                if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [orderedTable]);
                else document.Endnotes[48] = Endnote.FromOrderedBlocks(48, [orderedTable]);
            }
        }
        return document;
    }
    private static RunFormatting StyleFormatting(string color, double points) =>
        DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = points, ColorHex = color };
    private static string Token(string surface) => surface.ToUpperInvariant() + "_TARGET";
    private static Paragraph Target(TextDocument d, string surface) => surface switch
    {
        "body" => (Paragraph)d.Blocks[0], "cell" => ((Table)d.Blocks[1]).Rows[0].Cells[0].Paragraphs[0],
        "header" => d.Header!.Paragraphs[0], "footer" => d.Footer!.Paragraphs[0],
        "footnote" => d.Footnotes[47].Content.Single(p => p.PlainText == Token(surface)),
        "endnote" => d.Endnotes[48].Content.Single(p => p.PlainText == Token(surface)),
        _ => throw new ArgumentOutOfRangeException(nameof(surface))
    };
    private static IEnumerable<Paragraph> AllParagraphs(TextDocument d) =>
        new[] { Target(d, "body"), Target(d, "cell"), (Paragraph)d.Blocks[2], Target(d, "header"), Target(d, "footer"), Target(d, "footnote"), Target(d, "endnote") };
    private static IEnumerable<string?> ParagraphStyleLinks(TextDocument d) => AllParagraphs(d).Select(p => p.StyleId);
    private static string Snapshot(TextDocument d, string? targetToken = null, string? kind = null)
    {
        var node = JsonSerializer.SerializeToNode(new { blocks = d.Blocks.Cast<object>().ToArray(), d.Header, d.Footer,
            footnotes = d.Footnotes.OrderBy(pair => pair.Key).ToArray(), endnotes = d.Endnotes.OrderBy(pair => pair.Key).ToArray(),
            d.DefaultRun, d.DefaultParagraph, d.Page, d.FootnoteNumbering, d.EndnoteNumbering,
            styles = d.Styles.OrderBy(pair => pair.Key).ToArray(),
            fonts = d.EmbeddedFonts.SelectMany(f => new[] { f.Regular, f.Bold }.Where(b => b is not null).Select(b => DocumentEmbeddedFontTests.Hash(b!))).ToArray() })!;
        if (targetToken is not null) Visit(node);
        return node.ToJsonString();
        void Visit(JsonNode? item)
        {
            if (item is JsonObject obj)
            {
                if (obj["Runs"] is JsonArray runs && string.Concat(runs.Select(r => r?["Text"]?.GetValue<string>())) == targetToken)
                {
                    if (kind == "paragraph") obj["StyleId"] = null;
                    else
                    {
                        // A formatting command may split a selected literal into several runs.
                        // Compare every UTF16 unit's OTHER metadata losslessly; retain every zero-width
                        // run/mark intact. Only StyleId and this fixture style's three changed axes
                        // are normalized; language, spacing, script, controls and other metadata stay exact.
                        var units = new JsonArray();
                        foreach (var run in runs.OfType<JsonObject>())
                        {
                            var text = run["Text"]?.GetValue<string>() ?? string.Empty;
                            if (text.Length == 0) { units.Add(run.DeepClone()); continue; }
                            foreach (var unit in text)
                            {
                                var unitNode = (JsonObject)run.DeepClone(); unitNode["Text"] = unit.ToString();
                                unitNode["StyleId"] = null;
                                if (unitNode["Formatting"] is JsonObject formatting)
                                    foreach (var axis in new[] { "Bold", "FontSizePt", "ColorHex" }) formatting[axis] = null;
                                units.Add(unitNode);
                            }
                        }
                        obj["Runs"] = units;
                    }
                }
                foreach (var child in obj.ToArray()) Visit(child.Value);
            }
            else if (item is JsonArray array) foreach (var child in array) Visit(child);
        }
    }
    private static void AssertCanonicalPaintAndNoStyleColor(DocumentView editor, TextDocument document, string token, string styleId)
    {
        // A negative color assertion must allow zero matching glyphs. First prove that the real
        // canonical text still paints, so an empty/failed render cannot satisfy the negative check.
        var canonical = BodyTableGlyphPdfSaveTests.Capture(editor.Render, Color.Parse(document.Styles["Original"].Run.ColorHex!));
        canonical.Text.Should().Contain(token);
        var color = Color.Parse(document.Styles[styleId].Run.ColorHex!);
        var owned = new Dictionary<GlyphRunDrawing, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is { } glyph && node.Foreground is ISolidColorBrush brush && brush.Color == color)
                owned[node] = glyph.Characters.Span.ToString();
        }))
        {
            using var context = drawing.Open(); editor.Render(context);
        }
        string Text(Drawing node) => node is DrawingGroup group ? string.Concat(group.Children.Select(Text))
            : node is GlyphRunDrawing glyph && owned.TryGetValue(glyph, out var text) ? text : string.Empty;
        Text(drawing).Should().NotContain(token, "canceled or refused style color must not paint the canonical token");
    }

    private static void AssertPaint(DocumentView editor, TextDocument document, string token, string styleId)
    {
        var format = document.Styles[styleId].Run;
        var paint = BodyTableGlyphPdfSaveTests.Capture(editor.Render, Color.Parse(format.ColorHex!));
        paint.Text.Should().Contain(token); paint.Runs.Should().OnlyContain(run =>
            Math.Abs(run.EmSizeDip - format.FontSizePt!.Value * 96 / 72) < 0.001
            && DocumentEmbeddedFontTests.Hash(run.FontBytes) == DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, true)));
    }
    private static DocumentView SelectOwner(MainWindow window, string surface)
    {
        var editor = window.Editor;
        if (surface == "cell") editor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else if (surface is "header" or "footer") editor.PlaceCaretInHeaderFooter(surface == "footer", 0, 0);
        else if (surface is "footnote" or "endnote")
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(surface == "footnote", surface == "footnote" ? 47 : 48); Layout(window);
            editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); editor.IsVisible.Should().BeTrue();
        }
        editor.ShowRuler = false;
        if (surface == "cell") editor.CellCaretInfo.Should().NotBeNull();
        if (surface is "header" or "footer") editor.HeaderFooterCaretInfo.Should().NotBeNull();
        return editor;
    }
    private static Button StyleSwatch(MainWindow window, string style)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "home")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(p => p.Name == "PART_ItemsPresenter").ApplyTemplate(); Layout(window);
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, "H").Should().BeTrue(); Layout(window);
        var name = style == "Heading1" ? "Heading 1" : "Quote";
        var button = window.GetVisualDescendants().OfType<Button>().Single(b =>
            b.Tag is null && AutomationProperties.GetName(b) == name && b.IsVisible);
        button.BringIntoView(); Layout(window); button.IsEnabled.Should().BeTrue();
        return button;
    }

    private static void HoverStyle(MainWindow window, Button button, bool enter)
    {
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
        point.Should().NotBeNull();
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        button.RaiseEvent(new PointerEventArgs(enter ? InputElement.PointerEnteredEvent : InputElement.PointerExitedEvent,
            button, pointer, window, point!.Value, 0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
        Pump();
    }

    private static void ActivateStyleUi(MainWindow window, string style, string kind,
        Action<ManageStylesDialog, Button>? beforeModalApply = null)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "home")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(p => p.Name == "PART_ItemsPresenter").ApplyTemplate(); Layout(window);
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, "H").Should().BeTrue(); Layout(window);
        if (kind != "character")
        {
            // MainWindow injects DocumentStylesGallery: real swatches have names, not canonical tags.
            var name = style == "Heading1" ? "Heading 1" : "Quote";
            var button = window.GetVisualDescendants().OfType<Button>().Single(b =>
                b.Tag is null && AutomationProperties.GetName(b) == name && b.IsVisible);
            button.BringIntoView(); Layout(window); button.IsEnabled.Should().BeTrue(); button.Focus().Should().BeTrue();
            var viewport = button.FindAncestorOfType<ScrollViewer>(); viewport.Should().NotBeNull();
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), viewport!);
            center.Should().NotBeNull(); new Rect(viewport!.Bounds.Size).Contains(center!.Value).Should().BeTrue();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); return;
        }

        // The shipping strip lists paragraph styles only. Strong is selected through its real
        // More -> Manage Styles -> Apply UI, not an invented character-gallery entry.
        var more = window.GetVisualDescendants().OfType<Button>().Single(b =>
            AutomationProperties.GetName(b) == FreeWUiTextCatalog.MoreStylesToolTip && b.IsVisible);
        var presenters = new List<MenuFlyoutPresenter>();
        using var observe = ItemsControl.ItemsSourceProperty.Changed.AddClassHandler<MenuFlyoutPresenter>((presenter, _) => presenters.Add(presenter));
        more.Focus().Should().BeTrue(); more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        var presenter = presenters.Distinct().Single(p => p.IsVisible && p.Items.OfType<MenuItem>()
            .Any(item => Equals(item.Header, "Manage Styles…")));
        TopLevel.GetTopLevel(presenter).Should().NotBeNull();
        var manage = presenter.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Manage Styles…"));
        manage.IsEnabled.Should().BeTrue(); manage.Focus().Should().BeTrue();
        try { manage.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
        finally { presenter.Close(); Layout(window); }
        var dialog = window.OwnedWindows.OfType<ManageStylesDialog>().Single();
        dialog.IsVisible.Should().BeTrue(); dialog.UpdateLayout(); Pump();
        var list = dialog.GetVisualDescendants().OfType<ListBox>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "ManageStylesListBox");
        var visibleChoice = list.Items.OfType<string>().Single(text => text == "Strong  (built-in)");
        list.IsVisible.Should().BeTrue(); list.IsEnabled.Should().BeTrue();
        list.SelectedItem = visibleChoice; Pump(); list.SelectedItem.Should().Be(visibleChoice);
        var apply = dialog.GetVisualDescendants().OfType<Button>().Single(control =>
            AutomationProperties.GetAutomationId(control) == "ManageStylesApplyButton");
        apply.IsVisible.Should().BeTrue();
        if (beforeModalApply is null) apply.IsEnabled.Should().BeTrue();
        beforeModalApply?.Invoke(dialog, apply);
        if (apply.IsEnabled) apply.Focus().Should().BeTrue();
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        if (beforeModalApply is not null)
        {
            dialog.IsVisible.Should().BeTrue("a refused style cannot announce applied success by closing as Apply");
            var close = dialog.GetVisualDescendants().OfType<Button>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "ManageStylesCloseButton");
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        }
        dialog.IsVisible.Should().BeFalse();
    }
    private static void AssertCharacterStyle(TextDocument document, Paragraph paragraph, string token, string styleId)
    {
        var literals = paragraph.Runs.Where(run => run.NoteReferenceMark is null && run.Text.Length > 0).ToArray();
        string.Concat(literals.Select(run => run.Text)).Should().Be(token, "no selected source character may be dropped or replaced");
        literals.Should().NotBeEmpty(); var expected = document.Styles[styleId].Run;
        foreach (var run in literals)
        {
            run.StyleId.Should().Be(styleId, "EVERY selected source character needs the live named-style link, regardless of run partition");
            var format = DocumentRunFormattingResolver.Resolve(document, paragraph, run);
            format.Bold.Should().Be(expected.Bold); format.FontSizePt.Should().Be(expected.FontSizePt);
            format.ColorHex.Should().Be(expected.ColorHex); format.FontFamily.Should().Be(expected.FontFamily);
        }
    }
    private void Observe(string stage, MainWindow window, DocumentView editor, Paragraph target, string surface, string kind, string route)
    {
        if (surface is not ("footnote" or "endnote") || kind == "paragraph") return;
        output.WriteLine(JsonSerializer.Serialize(new { stage, surface, kind, route,
            actualUiRoute = route == "direct" ? "direct editor" : kind == "character" ? "More/Manage Styles/Apply" : "named-style swatch",
            selectedText = editor.SelectedText, staleBodySelection = window.Editor.SelectedText,
            ranges = editor.GetSelectionRichSnapshot().Ranges.Select(range => new { range.StartOffset, range.EndOffset,
                canonicalTarget = ReferenceEquals(range.Paragraph, target), paragraphText = range.Paragraph.PlainText }).ToArray(),
            sourceRuns = target.Runs.Select(run => new { run.Text, run.StyleId, run.NoteReferenceMark, run.Formatting }).ToArray() }));
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); FocusWasRestoredToOwner(window, editor);
    }
    private static void FocusWasRestoredToOwner(MainWindow window, DocumentView editor) => window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Layout(MainWindow window) { window.UpdateLayout(); Pump(); window.UpdateLayout(); Pump(); }
    private static Task InWindow(Func<MainWindow, Task> action, bool ordered = false,
        Action<TextDocument>? prepare = null) => Session.Dispatch<bool>(async () =>
    {
        using var startup = new TestTemporaryDirectory("freew-native-named-style-startup-");
        var source = CreateDocument(ordered); prepare?.Invoke(source);
        var input = Path.Combine(startup.Path, "source.docx"); DocxSnapshotCodec.Write(source, input);
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme); MainWindow? window = null;
        try
        {
            window = new MainWindow([input], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(startup.Path, "recent.json"))) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); await action(window); return true;
        }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                while (window.IsVisible && DateTime.UtcNow < deadline) { Pump(); await Task.Delay(5); }
                window.IsVisible.Should().BeFalse();
            }
            app.Styles.Remove(theme);
        }
    }, CancellationToken.None);
}
