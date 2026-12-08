using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NativeStructuralRevisionProviderTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TrackedBodyRangeKeepsRetainedCommentsAndUsesOnlyExplicitRevisionMetadata(bool forced) => Run(() =>
    {
        using var fixture = new Fixture(forced); var view = fixture.View; Select(view, fixture.Sources);
        var before = Snapshot(fixture.Document); var beforeSources = JsonSerializer.Serialize(fixture.Sources);
        var state = fixture.Owner.GetCommittedState(); var reads = 0;
        using var provider = StructuralRevisionTestProviders.InstallDateProvider(view, () => { reads++; return StructuralRevisionTestProviders.DateXml; });
        var field = fixture.Sources[^1].Runs[^1]; var fieldPayload = JsonSerializer.Serialize(field);
        Type(view, "X\nY"); reads.Should().Be(1);
        fixture.Cell.Paragraphs.Should().HaveCount(4); var paragraphs = fixture.Cell.Paragraphs;
        paragraphs.Take(3).Select(paragraph => paragraph.MarkRevision).Should().Equal(RevisionKind.Inserted, RevisionKind.Deleted, RevisionKind.Deleted);
        paragraphs.Take(3).Should().OnlyContain(paragraph => paragraph.MarkRevisionAuthor == "Editor" && paragraph.MarkRevisionDateXml == StructuralRevisionTestProviders.DateXml);
        paragraphs[^1].MarkRevision.Should().Be(RevisionKind.None);
        var inserted = paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Inserted).ToArray();
        inserted.Select(run => run.Text).Should().Equal("X", "Y");
        inserted.Should().OnlyContain(run => run.CommentId == 7 && run.RevisionAuthor == "Editor" && run.RevisionDateXml == StructuralRevisionTestProviders.DateXml);
        paragraphs[2].Runs.Should().OnlyContain(run => run.CommentId == 99 && run.Text == "MIDDLE" && run.Revision == RevisionKind.Deleted);
        paragraphs[3].Runs.Single(run => run.Text == "RIGHT").CommentId.Should().Be(99);
        paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Deleted)
            .Should().OnlyContain(run => run.RevisionAuthor == "Editor" && run.RevisionDateXml == StructuralRevisionTestProviders.DateXml);
        JsonSerializer.Serialize(paragraphs[^1].Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber)).Should().Be(fieldPayload);
        JsonSerializer.Serialize(fixture.Sources).Should().Be(beforeSources); fixture.Document.Comments[7].Should().BeSameAs(fixture.RangeComment);
        fixture.Document.Comments[99].Should().BeSameAs(fixture.RetainedComment);
        view.SelectedText.Should().BeEmpty(); var caret = view.GetSelectionRichSnapshot().Ranges;
        caret.Should().BeEmpty(); var accepted = Snapshot(fixture.Document); var acceptedState = fixture.Owner.GetCommittedState();
        acceptedState.Identity.Should().NotBe(state.Identity); view.Undo(); SamePayload(before, fixture.Document);
        fixture.Cell.Paragraphs.Should().Equal(fixture.Sources); fixture.Owner.GetCommittedState().Identity.Should().Be(state.Identity);
        view.SelectedText.Should().Be("LEFT\nMIDDLE\nRIGHT"); view.Redo(); SamePayload(accepted, fixture.Document);
        fixture.Owner.GetCommittedState().Identity.Should().Be(acceptedState.Identity); reads.Should().Be(1, "history replays accepted data without reacquiring providers");
    });

    [Theory]
    [InlineData("binding")]
    [InlineData("selection")]
    [InlineData("tracking")]
    [InlineData("protection")]
    [InlineData("source")]
    public Task StructuralDateProviderCannotRetargetOrChangeTheAdmittedBodyRange(string change) => Run(() =>
    {
        using var fixture = new Fixture(false); var view = fixture.View; Select(view, fixture.Sources);
        var replacement = DocumentEmbeddedFontTests.Document(); replacement.Blocks.Clear(); replacement.Blocks.Add(new Paragraph("OTHER"));
        using var replacementOwner = new OpenDocumentEditingSession(replacement); var replacementBefore = Snapshot(replacement);
        var state = fixture.Owner.GetCommittedState(); var reads = 0; string? afterCallback = null;
        var changes = 0; var receipts = new List<DocumentCommittedTransition>(); fixture.Owner.Changed += () => changes++;
        using var observer = fixture.Owner.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        using var provider = StructuralRevisionTestProviders.InstallDateProvider(view, () =>
        {
            reads++;
            if (change == "binding") view.AttachDocument(replacementOwner);
            else if (change == "selection") Press(view, Key.Left);
            else if (change == "tracking") fixture.Document.TrackRevisions = false;
            else if (change == "protection") fixture.Document.Protection = new(ProtectionMode.ReadOnly);
            else fixture.Sources[1].Runs[0].Formatting = fixture.Sources[1].Runs[0].Formatting with { Italic = true };
            afterCallback = Snapshot(fixture.Document); return StructuralRevisionTestProviders.DateXml;
        });
        Press(view, Key.Enter); reads.Should().Be(1); afterCallback.Should().NotBeNull(); SamePayload(afterCallback!, fixture.Document);
        SamePayload(replacementBefore, replacement); fixture.Cell.Paragraphs.Should().Equal(fixture.Sources);
        fixture.Owner.GetCommittedState().Should().Be(state); changes.Should().Be(0); receipts.Should().BeEmpty(); view.CanUndo.Should().BeFalse();
    });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; } internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView View { get; } internal Window Window { get; } internal TableCell Cell { get; }
        internal Paragraph[] Sources { get; } internal Comment RangeComment { get; } = new(7, "Range annotation");
        internal Comment RetainedComment { get; } = new(99, "Retained annotation");
        internal Fixture(bool forced)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            Document.Comments[7] = RangeComment; Document.Comments[99] = RetainedComment;
            Sources = [Text("headLEFT", 7), Text("MIDDLE", 99), Text("RIGHTtail", 99)];
            Sources[^1].Runs.Add(new Run("source-cache", DocumentEmbeddedFontTests.Formatting()) { FieldKind = RunFieldKind.PageNumber });
            var child = TableOf(Sources); Cell = child.Rows[0].Cells[0]; var root = TableOf(new Paragraph("OUTERBEFORE"), new Paragraph("OUTERAFTER"));
            root.Rows[0].Cells[0].NestedTables.Add(child); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); Document.Blocks.Add(root);
            if (forced) Document.Protection = new(ProtectionMode.TrackChangesOnly); else Document.TrackRevisions = true;
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner); View.RevisionAuthor = "Editor";
            Window = new Window { Content = View, Width = 900, Height = 800 }; Window.Show(); Layout(View); View.Focus().Should().BeTrue();
        }
        public void Dispose() { Window.Close(); View.Dispose(); Owner.Dispose(); }
    }
    private static Paragraph Text(string text, int commentId) => new() { Runs = { new Run(text, DocumentEmbeddedFontTests.Formatting()) { CommentId = commentId } } };
    private static Table TableOf(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.AddRange(paragraphs); return table;
    }
    private static void Select(DocumentView view, Paragraph[] sources)
    {
        view.FindNext("LEFT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(sources[0]);
        Press(view, Key.Left); for (var index = 0; index < 4 + 1 + 6 + 1 + 5; index++) Press(view, Key.Right, KeyModifiers.Shift);
        view.SelectedText.Should().Be("LEFT\nMIDDLE\nRIGHT"); view.GetSelectionRichSnapshot().Ranges.Select(range => range.Paragraph).Should().Equal(sources);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new { blocks = document.Blocks.Cast<object>().ToArray(), document.Comments, document.TrackRevisions, document.Protection });
    private static void SamePayload(string expected, TextDocument document) => (Snapshot(document) == expected).Should().BeTrue("the complete source payload must remain exact");
    private static void Type(DocumentView view, string value)
    { var args = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = value }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(view); }
    private static void Press(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(view); }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); Dispatcher.UIThread.RunJobs(); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}

// Exercise the existing DocumentEditingSession constructor-provider seam; there is no new
// production test hook and no injected source target. Restore the instance delegate on exit.
internal static class StructuralRevisionTestProviders
{
    internal const string DateXml = "2026-02-03T04:05:06Z";
    internal static IDisposable InstallDateProvider(DocumentView view, Func<string?> provider)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var session = (DocumentEditingSession)typeof(DocumentView).GetField("_editingSession", flags)!.GetValue(view)!;
        var field = typeof(DocumentEditingSession).GetField("_revisionDateXml", flags)!;
        var original = field.GetValue(session); field.SetValue(session, provider);
        return new Restore(() => field.SetValue(session, original));
    }
    private sealed class Restore(Action action) : IDisposable { public void Dispose() => action(); }
}
