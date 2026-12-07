using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentAsciiDeletionLifetimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string AcceptedAuthor = "Accepted author";
    private const string RetargetedAuthor = "Retargeted author";

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public Task AcceptedAsciiCellDeletionDoesNotRetainDisposedOrigin(bool tracked, bool backward) => Run(() =>
    {
        var fixture = CreateFixture(tracked);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var before = Snapshot(fixture);
        var accepted = DeleteAndDisposeOrigin(open, fixture, backward);
        peer.CanUndo.Should().BeTrue(); open.AttachedViewCount.Should().Be(1);

        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(accepted.After,
            "replay must preserve every accepted source run, formatting and revision author/date");
        var position = open.GetCommittedState();
        Collect(accepted.Origin);
        accepted.Origin.IsAlive.Should().BeFalse(
            "accepted plain ASCII cell deletion must not retain its retired native producer");
        Snapshot(fixture).Should().Be(accepted.After); open.GetCommittedState().Should().Be(position);
        peer.Undo(); Snapshot(fixture).Should().Be(before);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public Task AsciiCellDeletionRedoDoesNotReadRetargetedOriginPolicy(bool tracked, bool backward) => Run(() =>
    {
        var fixture = CreateFixture(tracked);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        using var origin = new DocumentView { RevisionAuthor = AcceptedAuthor };
        origin.AttachDocument(open); Layout(origin);
        var before = Snapshot(fixture);
        PlaceCaretAndDelete(origin, fixture, backward);
        var accepted = Snapshot(fixture);
        var unrelated = CreateFixture(!tracked).Document;
        origin.LoadDocument(unrelated); Layout(origin); origin.RevisionAuthor = RetargetedAuthor;
        origin.TrackChangesEnabled.Should().Be(!tracked);
        origin.RevisionAuthor.Should().Be(RetargetedAuthor);
        fixture.Document.TrackRevisions.Should().Be(tracked);
        var unrelatedBefore = JsonSerializer.Serialize(unrelated);
        open.AttachedViewCount.Should().Be(1);

        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(accepted,
            "Redo must replay the original deletion rather than consult the producer's new track/author/date policy");
        JsonSerializer.Serialize(unrelated).Should().Be(unrelatedBefore);
        GC.KeepAlive(open); GC.KeepAlive(peer); GC.KeepAlive(origin);
    });

    private sealed record Fixture(TextDocument Document, Paragraph Source);
    private sealed record Accepted(WeakReference Origin, string After);

    private static Fixture CreateFixture(bool tracked)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.TrackRevisions = tracked;
        document.Blocks.Add(new Paragraph("OUTER_SENTINEL"));
        var source = new Paragraph
        {
            Runs = { new Run("AB", DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 11 }) }
        };
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(source);
        document.Blocks.Add(table);
        return new(document, source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Accepted DeleteAndDisposeOrigin(OpenDocumentEditingSession open, Fixture fixture, bool backward)
    {
        var origin = new DocumentView { RevisionAuthor = AcceptedAuthor };
        origin.AttachDocument(open); Layout(origin);
        PlaceCaretAndDelete(origin, fixture, backward);
        var accepted = new Accepted(new WeakReference(origin), Snapshot(fixture));
        origin.Dispose(); return accepted;
    }

    private static void PlaceCaretAndDelete(DocumentView origin, Fixture fixture, bool backward)
    {
        // A single literal ASCII run has no bookmarks, atomics or CRLF: rich-display deletion
        // declines this ordinary cell, and the Unicode route requires a multi-code-unit range.
        fixture.Source.Runs.Should().ContainSingle();
        fixture.Source.Runs[0].Text.Should().Be("AB");
        origin.FindNext(backward ? "A" : "B").Should().BeTrue();
        origin.SelectedText.Should().Be(backward ? "A" : "B");
        PressKey(origin, backward ? Key.Right : Key.Left);
        origin.SelectedText.Should().BeEmpty();
        origin.CellCaretInfo.Should().NotBeNull();
        origin.CellCaretInfo!.Value.Offset.Should().Be(1);
        origin.CanUndo.Should().BeFalse();

        PressKey(origin, backward ? Key.Back : Key.Delete);

        origin.CanUndo.Should().BeTrue();
        var deleted = backward ? "A" : "B";
        if (fixture.Document.TrackRevisions)
        {
            fixture.Source.PlainText.Should().Be("AB");
            var marked = fixture.Source.Runs.Where(run => run.Revision == RevisionKind.Deleted).ToArray();
            string.Concat(marked.Select(run => run.Text)).Should().Be(deleted);
            marked.Should().OnlyContain(run => run.RevisionAuthor == AcceptedAuthor
                && !string.IsNullOrEmpty(run.RevisionDateXml));
            Snapshot(fixture).Should().Contain("\"RevisionAuthor\":\"" + AcceptedAuthor + "\"");
            foreach (var run in marked)
                Snapshot(fixture).Should().Contain("\"RevisionDateXml\":" + JsonSerializer.Serialize(run.RevisionDateXml));
            fixture.Source.Runs.Where(run => run.Revision != RevisionKind.Deleted)
                .Select(run => run.Text).Should().ContainSingle().Which.Should().Be(backward ? "B" : "A");
        }
        else
        {
            fixture.Source.PlainText.Should().Be(backward ? "B" : "A");
            fixture.Source.Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None
                && run.RevisionAuthor == null && run.RevisionDateXml == null);
        }
        ((Paragraph)fixture.Document.Blocks[0]).PlainText.Should().Be("OUTER_SENTINEL");
    }

    private static string Snapshot(Fixture fixture) => JsonSerializer.Serialize(new
    {
        CanonicalDocument = fixture.Document,
        // TextDocument.Blocks is interface-typed. Explicit concrete ownership makes every run's
        // formatting/revision/author/date participate, rather than only the block's PlainText.
        CellParagraph = fixture.Source
    });
    private static void PressKey(DocumentView view, Key key)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.None };
        view.RaiseEvent(args); args.Handled.Should().BeTrue();
    }
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect(WeakReference reference)
    {
        for (var attempt = 0; attempt < 8 && reference.IsAlive; attempt++)
        { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    }
}
