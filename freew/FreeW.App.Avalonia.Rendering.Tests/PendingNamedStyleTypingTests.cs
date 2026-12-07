using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class PendingNamedStyleTypingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public Task TwoSeparatelyRoutedInputsContinueTheAdmittedStyleWithOneLazySeed(bool note, bool existing) => Run(() =>
    {
        var source = Source(existing, out var body, out var noteParagraph); var paragraph = note ? noteParagraph : body;
        using var open = new OpenDocumentEditingSession(source); using var editor = Editor(open, note);
        var before = Snapshot(source); var saved = open.GetCommittedState(); var caret = editor.AutomationSnapshot();
        var receipts = new List<DocumentCommittedTransition>(); using var observe = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        Apply(editor); Snapshot(source).Should().Be(before); open.GetCommittedState().Should().Be(saved);
        editor.AutomationSnapshot().Should().BeEquivalentTo(caret); receipts.Should().BeEmpty(); editor.CanUndo.Should().BeFalse();
        Type(editor, "FIRST"); AssertStyle(source, paragraph, "FIRST"); var first = Snapshot(source); var definition = source.Styles["Strong"];
        Type(editor, "SECOND"); AssertStyle(source, paragraph, "SECOND"); paragraph.PlainText.Should().EndWith("FIRSTSECOND");
        var accepted = Snapshot(source); receipts.Should().HaveCount(2);
        source.Styles["Strong"].Should().BeSameAs(definition); if (note) body.PlainText.Should().Be("BODY_BASE");
        editor.Undo(); Snapshot(source).Should().Be(first); editor.Undo(); Snapshot(source).Should().Be(before);
        open.GetCommittedState().Identity.Should().Be(saved.Identity); editor.Redo(); editor.Redo(); Snapshot(source).Should().Be(accepted);
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task DirectItalicOverridesKeepThePendingStrongLinkAcrossBothChunks(bool note) => Run(() =>
    {
        var source = Source(false, out var body, out var noteParagraph); using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open, note); var paragraph = note ? noteParagraph : body; var before = Snapshot(source);
        Apply(editor); editor.ToggleItalic(); Snapshot(source).Should().Be(before); editor.CanUndo.Should().BeFalse();
        Type(editor, "FIRST"); Type(editor, "SECOND");
        foreach (var text in new[] { "FIRST", "SECOND" })
        {
            AssertStyle(source, paragraph, text);
            paragraph.Runs.Where(run => run.Text.Contains(text, StringComparison.Ordinal)).Should().OnlyContain(run => run.Formatting.Italic);
        }
        editor.Undo(); editor.Undo(); Snapshot(source).Should().Be(before);
    });

    [Theory]
    [InlineData(false, "caret")] [InlineData(true, "caret")]
    [InlineData(false, "document")] [InlineData(true, "document")]
    [InlineData(false, "catalog")] [InlineData(true, "catalog")]
    public Task NativeIntentRetiresOnCaretBindingOrEqualDataCatalogReplacement(bool note, string change) => Run(() =>
    {
        var source = Source(true, out var body, out var noteParagraph); using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open, note); Apply(editor); var initial = Snapshot(source);
        TextDocument targetDocument = source; Paragraph target = note ? noteParagraph : body;
        if (change == "caret") Press(editor, Key.Left);
        else if (change == "document")
        {
            targetDocument = Source(false, out target, out _); editor.LoadDocument(targetDocument); Layout(editor); Press(editor, Key.End);
        }
        else source.Styles["Strong"] = new DocumentStyle(source.Styles["Strong"]);
        Type(editor, "PLAIN");
        target.PlainText.Should().Contain("PLAIN");
        target.Runs.Where(run => run.Text.Contains("PLAIN", StringComparison.Ordinal)).Should().OnlyContain(run => run.StyleId != "Strong");
        if (change == "document") { Snapshot(source).Should().Be(initial); targetDocument.Styles.Should().NotContainKey("Strong"); }
    });

    [Theory]
    [InlineData(false, "catalog")] [InlineData(true, "catalog")]
    [InlineData(false, "binding")] [InlineData(true, "binding")]
    public Task ObserverReplacementAfterOwnPublicationCannotBeBlessedAsContinuation(bool note, string replacement) => Run(() =>
    {
        var source = Source(false, out var body, out var noteParagraph); using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open, note); Apply(editor); var fired = false;
        TextDocument? other = null; Paragraph? foreign = null;
        open.Changed += () =>
        {
            if (fired) return; fired = true;
            if (replacement == "catalog") source.Styles["Strong"] = new DocumentStyle(source.Styles["Strong"]);
            else { other = Source(false, out var paragraph, out _); foreign = paragraph; editor.LoadDocument(other); Layout(editor); Press(editor, Key.End); }
        };
        Type(editor, "FIRST"); fired.Should().BeTrue();
        var original = note ? noteParagraph : body; AssertStyle(source, original, "FIRST");
        editor.GetSelectionFormatting(); // ordinary getter must validate again after late observer writes
        Pending(editor).Should().BeNull(); AssertNoPendingInsertion(editor);
        var foreignDefinition = source.Styles["Strong"];
        var sourceCatalog = source.Styles.ToArray(); var activeCatalog = other?.Styles.ToArray();
        var target = foreign ?? original; var paragraphStyle = target.StyleId;
        var originalBeforeSecond = foreign is not null ? Snapshot(source) : null;
        if (!note && foreign is null)
            target.Runs.Last(run => run.Text.Length > 0).StyleId.Should().Be("Strong", "only a still-authored current source link justifies inherited Strong");
        Type(editor, "SECOND"); target.PlainText.Should().Contain("SECOND");
        if (foreign is not null)
            target.Runs.Where(run => run.Text.Contains("SECOND", StringComparison.Ordinal)).Should().OnlyContain(run => run.StyleId != "Strong");
        else if (!note) AssertStyle(source, target, "SECOND");
        target.StyleId.Should().Be(paragraphStyle); AssertNoPendingInsertion(editor);
        AssertCurrentCatalog(source, sourceCatalog);
        if (other is not null) AssertCurrentCatalog(other, activeCatalog!);
        if (originalBeforeSecond is not null) Snapshot(source).Should().Be(originalBeforeSecond);
        source.Styles["Strong"].Should().BeSameAs(foreignDefinition,
            "ordinary note input may inherit an existing source link, but must never reinstate the retired catalog intent");
        if (other is not null) { original.PlainText.Should().NotContain("SECOND"); other.Styles.Should().NotContainKey("Strong"); }
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task ForeignAcceptedEditRetiresButOwnFirstInputRetainsThePendingIntent(bool note) => Run(() =>
    {
        var source = Source(false, out var body, out var noteParagraph); using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open, note); using var peer = Editor(open, false); Apply(editor);
        Type(editor, "FIRST"); var paragraph = note ? noteParagraph : body; AssertStyle(source, paragraph, "FIRST");
        // A separately accepted catalog edit changes the original pending authority even when this
        // editor's caret remains untouched. It must not be re-acquired through the next getter.
        peer.ApplyNamedStyle("Heading1").Should().NotBeNull();
        Pending(editor).Should().BeNull(); AssertNoPendingInsertion(editor);
        var catalog = source.Styles.ToArray(); var paragraphStyle = paragraph.StyleId;
        var passive = note ? body : noteParagraph; var passiveBefore = JsonSerializer.Serialize(passive);
        if (!note) paragraph.Runs.Last(run => run.Text.Length > 0).StyleId.Should().Be("Strong",
            "the independent no-pending body control established inheritance only from this actual current source");
        Type(editor, "SECOND");
        if (!note) AssertStyle(source, paragraph, "SECOND");
        Pending(editor).Should().BeNull(); AssertNoPendingInsertion(editor);
        AssertCurrentCatalog(source, catalog); paragraph.StyleId.Should().Be(paragraphStyle);
        JsonSerializer.Serialize(passive).Should().Be(passiveBefore);
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task EmptyAndReadOnlyRefusedInputDoNotSeedCatalogOrHistory(bool note) => Run(() =>
    {
        var source = Source(false, out _, out _); using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open, note); Apply(editor); var before = Snapshot(source); var state = open.GetCommittedState();
        Type(editor, "", handled: false); Snapshot(source).Should().Be(before); open.GetCommittedState().Should().Be(state); editor.CanUndo.Should().BeFalse();
        source.MarkedAsFinal = true; Type(editor, "REFUSED"); Snapshot(source).Should().Be(before);
        source.Styles.Should().NotContainKey("Strong"); editor.CanUndo.Should().BeFalse();
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task AcceptedStyledInputHistoryDoesNotRetainTheRetiredNativeProducer(bool note) => Run(() =>
    {
        var source = Source(false, out var body, out var noteParagraph); using var open = new OpenDocumentEditingSession(source);
        using var peer = Editor(open, false); var before = Snapshot(source);
        var origin = InsertAndRetire(open, note); var accepted = Snapshot(source);
        AssertStyle(source, note ? noteParagraph : body, "FIRST");
        peer.Undo(); Snapshot(source).Should().Be(before); peer.Redo(); Snapshot(source).Should().Be(accepted);
        Collect(origin); origin.IsAlive.Should().BeFalse("history may retain source receipts, but no view, pending intent, or callback");
        open.AttachedViewCount.Should().Be(1); GC.KeepAlive(peer); GC.KeepAlive(open);
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task TrackedBodyTypingKeepsTheStyleAndEachAcceptedRevisionPayload(bool existing) => Run(() =>
    {
        var source = Source(existing, out var paragraph, out _); source.TrackRevisions = true;
        using var open = new OpenDocumentEditingSession(source); using var editor = Editor(open, false);
        using var peer = Editor(open, false); editor.RevisionAuthor = "First author";
        Apply(editor); var before = Snapshot(source);
        Type(editor, "FIRST"); editor.RevisionAuthor = "Second author"; Type(editor, "SECOND");
        AssertStyle(source, paragraph, "FIRST"); AssertStyle(source, paragraph, "SECOND");
        foreach (var (text, author) in new[] { ("FIRST", "First author"), ("SECOND", "Second author") })
        {
            var run = paragraph.Runs.Single(run => run.Text == text); run.Revision.Should().Be(RevisionKind.Inserted);
            run.RevisionAuthor.Should().Be(author); run.RevisionDateXml.Should().NotBeNullOrWhiteSpace();
        }
        var after = Snapshot(source); var unrelated = Source(false, out _, out _); editor.LoadDocument(unrelated); Layout(editor);
        peer.Undo(); peer.Undo(); Snapshot(source).Should().Be(before);
        peer.Redo(); peer.Redo(); Snapshot(source).Should().Be(after); unrelated.Styles.Should().NotContainKey("Strong");
    });

    [Theory] [InlineData(false)] [InlineData(true)]
    public Task FailedRealGestureRestoresPendingIntentAndRollsBackItsActualTextAndCatalog(bool note) => Run(() =>
    {
        var source = Source(false, out var body, out var noteParagraph); using var open = new OpenDocumentEditingSession(source);
        using var editor = Editor(open, note); Apply(editor); var pending = Pending(editor); pending.Should().NotBeNull();
        var before = Snapshot(source); var saved = open.GetCommittedState(); var caret = editor.AutomationSnapshot();
        var receipts = new List<DocumentCommittedTransition>(); using var observe = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        var sentinel = new InvalidOperationException("Controlled gesture rollback");
        var gesture = typeof(DocumentView).GetMethod("RunTextGesture", BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null, types: [typeof(string), typeof(Action)], modifiers: null)!;
        Action fail = () => gesture.Invoke(editor, ["Failed typed gesture", (Action)(() =>
        {
            Type(editor, "FIRST"); AssertStyle(source, note ? noteParagraph : body, "FIRST"); throw sentinel;
        })]);
        fail.Should().Throw<TargetInvocationException>().Which.InnerException.Should().BeSameAs(sentinel);
        Snapshot(source).Should().Be(before); open.GetCommittedState().Identity.Should().Be(saved.Identity);
        editor.CanUndo.Should().BeFalse(); receipts.Should().BeEmpty(); Pending(editor).Should().BeSameAs(pending);
        editor.AutomationSnapshot().Should().BeEquivalentTo(caret);
        Type(editor, "FIRST"); Type(editor, "SECOND"); AssertStyle(source, note ? noteParagraph : body, "SECOND");
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference InsertAndRetire(OpenDocumentEditingSession open, bool note)
    {
        var editor = Editor(open, note); Apply(editor); Type(editor, "FIRST");
        var reference = new WeakReference(editor); editor.Dispose(); return reference;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect(WeakReference reference)
    { for (var attempt = 0; attempt < 8 && reference.IsAlive; attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); } }
    private static void Apply(DocumentView editor)
    { var target = editor.CaptureNamedStyleTarget(); target.Should().NotBeNull(); editor.ApplyNamedStyle(target!, "Strong").Should().Be("Strong"); }
    private static void AssertStyle(TextDocument document, Paragraph paragraph, string text)
    {
        document.Styles.Should().ContainKey("Strong"); var runs = paragraph.Runs.Where(run => run.Text.Contains(text, StringComparison.Ordinal)).ToArray();
        runs.Should().NotBeEmpty().And.OnlyContain(run => run.StyleId == "Strong");
        foreach (var run in runs) DocumentRunFormattingResolver.Resolve(document, paragraph, run).Bold.Should().BeTrue();
    }
    private static TextDocument Source(bool existing, out Paragraph body, out Paragraph note)
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); source.Styles.Clear(); source.TrackRevisions = false;
        source.Blocks.Add(body = new Paragraph("BODY_BASE")); note = new Paragraph("NOTE_BASE");
        source.Footnotes[7] = new Footnote(7) { Content = { note } };
        source.Blocks.Add(new Paragraph { Runs = { new Run("References "), FreeW.Core.Model.Run.FootnoteReference(7) } });
        if (existing) source.Styles["Strong"] = BuiltInStyles.Find("Strong")!.Create();
        return source;
    }
    private static DocumentView Editor(OpenDocumentEditingSession open, bool note)
    {
        var editor = new DocumentView();
        if (note) editor.AttachNoteDocument(new TextDocument(), open, 7, true, "1"); else editor.AttachDocument(open);
        Layout(editor); editor.FindNext(note ? "NOTE_BASE" : "BODY_BASE").Should().BeTrue(); Press(editor, Key.End);
        editor.SelectedText.Should().BeEmpty(); return editor;
    }
    private static void AssertNoPendingInsertion(DocumentView editor)
    {
        foreach (var name in new[] { "_pendingNamedStyle", "_pendingFontFormatting", "_pendingRunFmt" })
            typeof(DocumentView).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)
                .Should().BeNull("retired insertion intent must not survive as either a named or a direct pending format");
    }
    private static void AssertCurrentCatalog(TextDocument document, KeyValuePair<string, DocumentStyle>[] before)
    {
        document.Styles.Should().HaveCount(before.Length);
        foreach (var pair in before)
        {
            document.Styles.TryGetValue(pair.Key, out var current).Should().BeTrue();
            current.Should().BeSameAs(pair.Value, "typing must preserve the exact current catalog owners rather than replay old intent");
        }
    }
    private static object? Pending(DocumentView editor) => typeof(DocumentView)
        .GetField("_pendingNamedStyle", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor);
    private static void Type(DocumentView editor, string text, bool handled = true)
    { var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text }; editor.RaiseEvent(input); input.Handled.Should().Be(handled); Layout(editor); }
    private static void Press(DocumentView editor, Key key)
    { var input = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }; editor.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(editor); }
    private static string Snapshot(TextDocument source) => JsonSerializer.Serialize(new { Blocks = source.Blocks.Cast<object>().ToArray(), source.Footnotes,
        Styles = source.Styles.OrderBy(pair => pair.Key).ToArray() });
    private static void Layout(DocumentView editor) { editor.Measure(new Size(816, 1200)); editor.Arrange(new Rect(0, 0, 816, 1200)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
