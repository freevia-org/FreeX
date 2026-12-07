using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentCellRangeDeletionLifetimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string AcceptedAuthor = "Accepted author";
    private const string RetargetedAuthor = "Retargeted author";

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task AcceptedCellRangeDeletionDoesNotRetainDisposedOrigin(bool rectangle, bool tracked) => Run(() =>
    {
        var fixture = CreateFixture(rectangle, tracked);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var before = Snapshot(fixture);
        var accepted = DeleteAndDisposeOrigin(open, fixture, rectangle);
        peer.CanUndo.Should().BeTrue(); open.AttachedViewCount.Should().Be(1);
        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(accepted.After);
        var position = open.GetCommittedState();

        Collect(accepted.Origin);

        accepted.Origin.IsAlive.Should().BeFalse(
            "accepted cell-range history must not retain its retired native producer");
        Snapshot(fixture).Should().Be(accepted.After); open.GetCommittedState().Should().Be(position);
        peer.Undo(); Snapshot(fixture).Should().Be(before);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task CellRangeDeletionRedoDoesNotReadRetargetedOriginPolicy(bool rectangle, bool tracked) => Run(() =>
    {
        var fixture = CreateFixture(rectangle, tracked);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        using var origin = new DocumentView { RevisionAuthor = AcceptedAuthor };
        origin.AttachDocument(open); Layout(origin);
        var before = Snapshot(fixture);
        SelectRangeAndDelete(origin, fixture, rectangle);
        var accepted = Snapshot(fixture);
        var unrelated = CreateFixture(rectangle, !tracked).Document;
        origin.LoadDocument(unrelated); Layout(origin); origin.RevisionAuthor = RetargetedAuthor;
        origin.TrackChangesEnabled.Should().Be(!tracked); origin.RevisionAuthor.Should().Be(RetargetedAuthor);
        fixture.Document.TrackRevisions.Should().Be(tracked);
        var unrelatedBefore = JsonSerializer.Serialize(unrelated);
        open.AttachedViewCount.Should().Be(1);

        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(accepted,
            "Redo must preserve the accepted source, formatting and revision author/date rather than read the retargeted producer");
        JsonSerializer.Serialize(unrelated).Should().Be(unrelatedBefore);
        GC.KeepAlive(open); GC.KeepAlive(peer); GC.KeepAlive(origin);
    });

    private sealed record Fixture(TextDocument Document, TableCell Cell);
    private sealed record Accepted(WeakReference Origin, string After);

    private static Fixture CreateFixture(bool rectangle, bool tracked)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.TrackRevisions = tracked;
        document.Blocks.Add(new Paragraph("OUTER_SENTINEL"));
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(180);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(Text("AB"));
        if (!rectangle) cell.Paragraphs.Add(Text("CD"));
        document.Blocks.Add(table); return new(document, cell);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Accepted DeleteAndDisposeOrigin(OpenDocumentEditingSession open, Fixture fixture, bool rectangle)
    {
        var origin = new DocumentView { RevisionAuthor = AcceptedAuthor };
        origin.AttachDocument(open); Layout(origin);
        SelectRangeAndDelete(origin, fixture, rectangle);
        var accepted = new Accepted(new WeakReference(origin), Snapshot(fixture));
        origin.Dispose(); return accepted;
    }

    private static void SelectRangeAndDelete(DocumentView origin, Fixture fixture, bool rectangle)
    {
        fixture.Cell.NestedTables.Should().BeEmpty();
        fixture.Cell.Paragraphs.Should().OnlyContain(p => p.BookmarkNames.Count == 0 && p.BookmarkBoundaries.Count == 0);
        if (rectangle)
        {
            origin.SetCellBlockSelection(1, 0, 0, 0, 0);
            origin.SelectedCellRange.Should().NotBeNull();
        }
        else
        {
            origin.PlaceCaretInCell(1, 0, 0, 0, 1);
            origin.CellCaretInfo!.Value.ParaIdx.Should().Be(0);
            origin.CellCaretInfo!.Value.Offset.Should().Be(1);
            // Select B, the paragraph boundary, then C through the normal keyboard address list.
            for (var index = 0; index < 3; index++) PressKey(origin, Key.Right, KeyModifiers.Shift);
            origin.SelectedCellRange.Should().BeNull();
            origin.CellCaretInfo.Should().NotBeNull();
            origin.CellCaretInfo!.Value.ParaIdx.Should().Be(1);
            origin.CellCaretInfo!.Value.Offset.Should().Be(1);
            origin.SelectedText.Should().Be("B\nC");
        }
        origin.CanUndo.Should().BeFalse();
        PressKey(origin, Key.Delete);
        origin.CanUndo.Should().BeTrue();
        if (fixture.Document.TrackRevisions)
        {
            fixture.Cell.Paragraphs.Select(p => p.PlainText).Should().Equal(rectangle ? new[] { "AB" } : new[] { "AB", "CD" });
            var marked = fixture.Cell.Paragraphs.SelectMany(p => p.Runs)
                .Where(run => run.Revision == RevisionKind.Deleted).ToArray();
            string.Concat(marked.Select(run => run.Text)).Should().Be(rectangle ? "AB" : "BC");
            marked.Should().OnlyContain(run => run.RevisionAuthor == AcceptedAuthor
                && !string.IsNullOrEmpty(run.RevisionDateXml));
            Snapshot(fixture).Should().Contain("\"RevisionAuthor\":\"" + AcceptedAuthor + "\"");
            foreach (var run in marked)
                Snapshot(fixture).Should().Contain("\"RevisionDateXml\":" + JsonSerializer.Serialize(run.RevisionDateXml));
        }
        else
        {
            fixture.Cell.Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be(rectangle ? "" : "AD");
            fixture.Cell.Paragraphs.SelectMany(p => p.Runs).Should().OnlyContain(run => run.Revision == RevisionKind.None
                && run.RevisionAuthor == null && run.RevisionDateXml == null);
        }
        ((Paragraph)fixture.Document.Blocks[0]).PlainText.Should().Be("OUTER_SENTINEL");
    }

    private static Paragraph Text(string value) => new()
    {
        Runs = { new Run(value, DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 11 }) }
    };
    private static string Snapshot(Fixture fixture) => JsonSerializer.Serialize(new
    {
        // Preserve the full canonical source witness without duplicating embedded font bytes in
        // assertion messages; the concrete cell separately exposes all run/revision metadata.
        CanonicalSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fixture.Document)))),
        Cell = fixture.Cell
    });
    private static void PressKey(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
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
