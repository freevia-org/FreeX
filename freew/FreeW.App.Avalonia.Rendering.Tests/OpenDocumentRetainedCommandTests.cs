using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentRetainedCommandTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string Grapheme = "😀";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyHeaderFooterPendingFontDoesNotRequireOrMaterializeAnAuthoredStory(bool footer) => Run(() =>
    {
        var document = BaseDocument();
        using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); view.AttachDocument(open); Layout(view);
        view.PlaceCaretInHeaderFooter(footer);
        view.HeaderFooterCaretInfo.Should().NotBeNull();
        var before = open.GetCommittedState();

        view.SetSelectionFontSize(19);

        view.GetSelectionFormatting().Run.FontSizePt.Should().Be(19);
        if (footer) document.Footer.Should().BeNull(); else document.Header.Should().BeNull();
        view.CanUndo.Should().BeFalse(); open.GetCommittedState().Identity.Should().Be(before.Identity);
    });

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footnote")]
    public Task AcceptedGraphemeDeletionDoesNotRetainTheRetiredOriginWhileCanonicalHistoryRemains(string surface) => Run(() =>
    {
        var fixture = DeletionFixture(surface);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var before = Snapshot(fixture);
        var accepted = DeleteAndRetire(open, fixture, surface);
        fixture.Source.PlainText.Should().Be("AB"); peer.CanUndo.Should().BeTrue();

        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(accepted.After);
        Collect(accepted.Origin);
        accepted.Origin.IsAlive.Should().BeFalse("accepted source history must not retain its retired native producer");
        open.AttachedViewCount.Should().Be(1);
        peer.Undo(); Snapshot(fixture).Should().Be(before);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footnote")]
    public Task GraphemeDeletionReplayDoesNotReadTheRetargetedOriginsTrackingPolicy(string surface) => Run(() =>
    {
        var fixture = DeletionFixture(surface);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        using var origin = new DocumentView { RevisionAuthor = "Initial revision author" };
        Attach(origin, open, surface); PlaceDeletionCaret(origin, surface);
        var before = Snapshot(fixture);
        DeleteViaRoutedKey(origin); fixture.Source.PlainText.Should().Be("AB");
        var after = Snapshot(fixture);
        var unrelated = UnrelatedDocument();
        origin.LoadDocument(unrelated); Layout(origin); var unrelatedBefore = JsonSerializer.Serialize(unrelated);
        origin.TrackChangesEnabled.Should().BeTrue(); fixture.Document.TrackRevisions.Should().BeFalse();
        open.AttachedViewCount.Should().Be(1);

        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(after, "Redo must replay the accepted deletion, not the originating editor's new policy");
        JsonSerializer.Serialize(unrelated).Should().Be(unrelatedBefore);
    });

    [Theory]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    [InlineData("header", false)]
    [InlineData("header", true)]
    public Task AcceptedCharacterFormattingDoesNotRetainFontTargetAcquisitionCallbacks(string surface, bool includeMark) => Run(() =>
    {
        var fixture = FormattingFixture(surface, includeMark);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var before = Snapshot(fixture);
        var accepted = FormatAndRetire(open, fixture, surface, includeMark);

        peer.Undo(); Snapshot(fixture).Should().Be(before);
        peer.Redo(); Snapshot(fixture).Should().Be(accepted.After);
        Collect(accepted.Origin);
        accepted.Origin.IsAlive.Should().BeFalse("transient font target Read/Allowed delegates do not belong in accepted model history");
        open.AttachedViewCount.Should().Be(1);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [Theory]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    [InlineData("header", false)]
    [InlineData("header", true)]
    public Task FormattingHistoryResolvesItsCanonicalOwnerAfterTheOriginLoadsAnotherDocument(string surface, bool includeMark) => Run(() =>
    {
        var fixture = FormattingFixture(surface, includeMark);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        using var origin = new DocumentView(); Attach(origin, open, surface);
        var before = Snapshot(fixture);
        ApplyFormatting(origin, fixture, surface, includeMark);
        var after = Snapshot(fixture);
        var unrelated = UnrelatedDocument();
        origin.LoadDocument(unrelated); Layout(origin); var unrelatedBefore = JsonSerializer.Serialize(unrelated); open.AttachedViewCount.Should().Be(1);

        Action undo = peer.Undo;
        undo.Should().NotThrow("the original canonical paragraph remains owned even after its producer is retargeted");
        Snapshot(fixture).Should().Be(before);
        Action redo = peer.Redo; redo.Should().NotThrow();
        Snapshot(fixture).Should().Be(after);
        JsonSerializer.Serialize(unrelated).Should().Be(unrelatedBefore);
    });

    private sealed record Fixture(TextDocument Document, Paragraph Source, Paragraph? Tail = null);
    private sealed record Accepted(WeakReference Origin, string After);

    private static Fixture DeletionFixture(string surface)
    {
        var document = BaseDocument(); var source = new Paragraph("A" + Grapheme + "B");
        if (surface == "body") document.Blocks[0] = source;
        else if (surface == "cell") document.Blocks.Add(TableWith(source));
        else if (surface == "header") document.Header = HeaderFooter.FromOrderedBlocks([source]);
        else document.Footnotes[7] = new Footnote(7) { Content = { source } };
        return new(document, source);
    }

    private static Fixture FormattingFixture(string surface, bool includeMark)
    {
        var document = BaseDocument();
        var source = includeMark ? new Paragraph() : Text("TARGET");
        var tail = includeMark ? Text("TAIL") : null;
        Paragraph[] paragraphs = tail is null ? [source] : [source, tail];
        if (surface == "cell") document.Blocks.Add(TableWith(paragraphs));
        else document.Header = HeaderFooter.FromOrderedBlocks(paragraphs);
        return new(document, source, tail);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Accepted DeleteAndRetire(OpenDocumentEditingSession open, Fixture fixture, string surface)
    {
        var origin = new DocumentView { RevisionAuthor = "Initial revision author" };
        Attach(origin, open, surface); PlaceDeletionCaret(origin, surface); DeleteViaRoutedKey(origin);
        fixture.Source.PlainText.Should().Be("AB"); origin.CanUndo.Should().BeTrue();
        var accepted = new Accepted(new WeakReference(origin), Snapshot(fixture));
        origin.Dispose(); return accepted;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Accepted FormatAndRetire(OpenDocumentEditingSession open, Fixture fixture, string surface, bool includeMark)
    {
        var origin = new DocumentView(); Attach(origin, open, surface);
        ApplyFormatting(origin, fixture, surface, includeMark);
        var accepted = new Accepted(new WeakReference(origin), Snapshot(fixture));
        origin.Dispose(); return accepted;
    }

    private static void Attach(DocumentView origin, OpenDocumentEditingSession open, string surface)
    {
        if (surface == "footnote") origin.AttachNoteDocument(new TextDocument(), open, 7, true, "1");
        else origin.AttachDocument(open);
        Layout(origin); origin.CanUndo.Should().BeFalse(); origin.CanRedo.Should().BeFalse();
    }

    private static void PlaceDeletionCaret(DocumentView origin, string surface)
    {
        if (surface == "cell")
        {
            origin.PlaceCaretInCell(1, 0, 0, 0, 3);
            origin.CellCaretInfo.Should().NotBeNull(); origin.CellCaretInfo!.Value.Offset.Should().Be(3);
        }
        else if (surface == "header")
        {
            origin.PlaceCaretInHeaderFooter(false, 0, 3);
            origin.HeaderFooterCaretInfo.Should().NotBeNull(); origin.HeaderFooterCaretInfo!.Value.Offset.Should().Be(3);
        }
        else
        {
            origin.FindNext(Grapheme).Should().BeTrue(); origin.SelectedText.Should().Be(Grapheme);
            PressKey(origin, Key.Right); origin.SelectedText.Should().BeEmpty();
        }
    }

    private static void DeleteViaRoutedKey(DocumentView origin) => PressKey(origin, Key.Back);

    private static void PressKey(DocumentView origin, Key key)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.None };
        origin.RaiseEvent(args); args.Handled.Should().BeTrue();
    }

    private static void ApplyFormatting(DocumentView origin, Fixture fixture, string surface, bool includeMark)
    {
        if (surface == "cell")
        {
            if (includeMark) origin.SetCellBlockSelection(1, 0, 0, 0, 0);
            else { origin.PlaceCaretInCell(1, 0, 0, 0, 0); origin.FindNext("TARGET").Should().BeTrue(); }
        }
        else
        {
            origin.PlaceCaretInHeaderFooter(false);
            if (includeMark) origin.SelectAllText();
            else origin.FindNext("TARGET").Should().BeTrue();
        }
        if (!includeMark) origin.SelectedText.Should().Be("TARGET");
        origin.SetSelectionFontSize(19);
        if (includeMark)
        {
            fixture.Source.Runs.Should().BeEmpty(); fixture.Source.MarkFormatting!.FontSizePt.Should().Be(19);
            fixture.Tail!.Runs.Should().OnlyContain(run => run.Formatting.FontSizePt == 19);
        }
        else fixture.Source.Runs.Should().OnlyContain(run => run.Formatting.FontSizePt == 19);
        origin.CanUndo.Should().BeTrue();
    }

    private static Table TableWith(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table;
    }

    private static TextDocument BaseDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.TrackRevisions = false;
        document.Blocks.Clear(); document.Blocks.Add(new Paragraph("OUTER_SENTINEL")); return document;
    }

    private static TextDocument UnrelatedDocument()
    {
        var document = BaseDocument(); document.Blocks[0] = new Paragraph("UNRELATED");
        document.TrackRevisions = true; return document;
    }

    private static Paragraph Text(string value) => new() {
        Runs = { new Run(value, DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 11 }) } };
    private static string Snapshot(Fixture fixture) => JsonSerializer.Serialize(new[] { fixture.Source, fixture.Tail });
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect(WeakReference reference)
    {
        for (var attempt = 0; attempt < 8 && reference.IsAlive; attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    }
}
