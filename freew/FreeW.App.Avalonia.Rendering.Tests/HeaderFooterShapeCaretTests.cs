using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelGroup = FreeW.Core.Model.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapeCaretTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("direct")]
    [InlineData("group")]
    [InlineData("rotated")]
    [InlineData("ordered")]
    public Task TypedPlacementUsesTheActualQuadAndFormattingOwnerWithoutModelOrHistoryWrites(string kind) => Run(() =>
    {
        using var fixture = new Fixture(kind); var view = fixture.View;
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var changes = 0;
        fixture.Owner.Changed += () => changes++;
        var instance = fixture.Instance();
        view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 2).Should().BeTrue(); Layout(view);
        view.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var info = view.HeaderFooterShapeCaretInfo!.Value;
        info.SourceTarget.Shape.Should().BeSameAs(fixture.Shape); info.PhysicalPageIndex.Should().Be(0); info.ParagraphOffset.Should().Be(2);
        view.ShapeTextCaretInfo.Should().BeNull("HF never publishes a fictional BODY drawing address"); view.HeaderFooterCaretInfo.Should().BeNull();
        view.CurrentParagraphStyleId.Should().Be("HF_TARGET"); view.GetCaretFormatting().Run.FontSizePt.Should().Be(14);
        var stop = fixture.Instance().CaretStops.Last(stop => stop.ParagraphIndex == info.ParagraphIndex && stop.RunIndex == info.RunIndex && stop.Offset == info.Offset);
        var caret = PaintCaret(view);
        EqualRect(caret.Bounds, stop.Rect); view.CaretLeft.Should().BeApproximately(stop.Rect.X, 0.001); view.CaretTop.Should().BeApproximately(stop.Rect.Y, 0.001);
        var middle = Center(stop.Quad); caret.Contains(middle).Should().BeTrue();
        if (kind is "group" or "rotated")
        {
            var nearCorner = new Point(stop.Rect.Left + 0.01, stop.Rect.Top + 0.01);
            caret.Contains(nearCorner).Should().BeFalse("the actual painted caret is the thin transformed quad, not its wide AABB");
        }
        SamePayload(before, fixture.Document); fixture.Owner.GetCommittedState().Should().Be(state); changes.Should().Be(0);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task FullyClippedTableCaretPlacementRefusesWithoutChangingSourceOrExistingCaret() => Run(() =>
    {
        using var fixture = new Fixture("ordered-clipped"); var view = fixture.View; var instance = fixture.Instance();
        var stop = instance.CaretStops.First(item => item.ParagraphIndex == 0 && item.RunIndex == 0 && item.Offset == 2);
        stop.Rect.Intersects(instance.Clip).Should().BeFalse("the authored short row must genuinely clip this floating textbox caret");
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var caret = PaintCaret(view).Bounds;
        var info = view.HeaderFooterShapeCaretInfo; var changes = 0; fixture.Owner.Changed += () => changes++;
        view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 2).Should().BeFalse(); Layout(view);
        view.HeaderFooterShapeCaretInfo.Should().Be(info); view.ShapeTextCaretInfo.Should().BeNull();
        EqualRect(PaintCaret(view).Bounds, caret); SamePayload(before, fixture.Document);
        fixture.Owner.GetCommittedState().Should().Be(state); changes.Should().Be(0); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task TrueEmptyFramePointerThenInputKeepsTheTypedBlockedDomainAndNeverEditsBody() => Run(() =>
    {
        using var fixture = new Fixture("empty"); var view = fixture.View; var instance = fixture.Instance();
        fixture.Shape.TextParagraphs.Should().BeEmpty("this is a truly empty textbox, not an empty authored paragraph");
        var frame = PaintedGeometry(view, Color.Parse("#A7D96D")).Should().ContainSingle().Which;
        var point = instance.Bounds.Center; frame.Contains(point).Should().BeTrue("the pointer must reach an actually visible native frame");
        var windowPoint = view.TranslatePoint(point, fixture.Window); windowPoint.Should().NotBeNull();
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var body = BodyText(fixture.Document);
        var changes = 0; var receipts = new List<DocumentCommittedTransition>(); fixture.Owner.Changed += () => changes++;
        using var observer = fixture.Owner.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        fixture.Window.MouseDown(windowPoint!.Value, MouseButton.Left); fixture.Window.MouseUp(windowPoint.Value, MouseButton.Left);
        view.HeaderFooterShapeCaretInfo.Should().BeNull("virtual empty caret creation remains an explicit follow-through");
        view.ShapeTextCaretInfo.Should().BeNull(); view.HasUnsupportedRichDisplaySelection().Should().BeTrue();
        view.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
        Type(view, "BLOCKED"); Press(view, Key.Back); Press(view, Key.Delete); Press(view, Key.Enter);
        fixture.Shape.TextParagraphs.Should().BeEmpty(); BodyText(fixture.Document).Should().Be(body); SamePayload(before, fixture.Document);
        fixture.Owner.GetCommittedState().Should().Be(state); changes.Should().Be(0); receipts.Should().BeEmpty();
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("direct")]
    [InlineData("group")]
    [InlineData("wrapped")]
    public Task RealPointerRouteUsesThePaintedStopIncludingWrappedVisualAffinity(string kind) => Run(() =>
    {
        using var fixture = new Fixture(kind); var view = fixture.View; var instance = fixture.Instance();
        var candidates = instance.CaretStops.Where(stop => stop.Offset > 0).ToArray(); candidates.Should().NotBeEmpty();
        DocumentView.HeaderFooterShapeCaretStop[] stops;
        if (kind == "wrapped")
        {
            stops = instance.CaretStops.GroupBy(stop => (stop.ParagraphIndex, stop.RunIndex, stop.Offset))
                .Where(group => group.Count() > 1).Select(group => group.ToArray()).FirstOrDefault()!;
            stops.Should().NotBeNull().And.HaveCountGreaterThan(1, "the fixture must reach a real wrapped boundary with two visual caret occurrences");
        }
        else stops = [candidates[1]];
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState();
        foreach (var stop in stops)
        {
            var point = view.TranslatePoint(Center(stop.Quad), fixture.Window); point.Should().NotBeNull();
            fixture.Window.MouseDown(point!.Value, MouseButton.Left); fixture.Window.MouseUp(point.Value, MouseButton.Left); Layout(view);
            view.HeaderFooterShapeCaretInfo.Should().NotBeNull(); var info = view.HeaderFooterShapeCaretInfo!.Value;
            info.SourceTarget.Shape.Should().BeSameAs(fixture.Shape); info.Offset.Should().Be(stop.Offset); info.RunIndex.Should().Be(stop.RunIndex);
            EqualRect(PaintCaret(view).Bounds, stop.Rect); view.ShapeTextCaretInfo.Should().BeNull();
        }
        SamePayload(before, fixture.Document); fixture.Owner.GetCommittedState().Should().Be(state); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task WrappedHomeEndStayOnTheActualLineOfTheSecondParagraph() => Run(() =>
    {
        using var fixture = new Fixture("multi-wrapped"); var view = fixture.View;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 1, 7).Should().BeTrue(); Layout(view);
        var line = PaintCaret(view).Bounds; Press(view, Key.End);
        view.HeaderFooterShapeCaretInfo!.Value.ParagraphIndex.Should().Be(1);
        view.HeaderFooterShapeCaretInfo!.Value.ParagraphOffset.Should().BeGreaterThan(7).And.BeLessThan(fixture.Shape.TextParagraphs[1].PlainText.Length);
        PaintCaret(view).Bounds.Y.Should().BeApproximately(line.Y, 0.001);
        Press(view, Key.Home); Caret(view, 1, 7); EqualRect(PaintCaret(view).Bounds, line);
        view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData("direct")]
    [InlineData("group")]
    public Task RoutedBasicEditsRestoreTypedCaretAndSavedIdentityAcrossUndoRedoAndFreshDocxRead(string kind) => Run(() =>
    {
        using var fixture = new Fixture(kind); var view = fixture.View;
        var body = BodyText(fixture.Document); var before = fixture.Owner.GetCommittedState();
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 3).Should().BeTrue();
        Type(view, "X"); ShapeText(fixture.Shape).Should().Be("TARXGET"); Caret(view, 0, 4);
        Press(view, Key.Back); ShapeText(fixture.Shape).Should().Be("TARGET"); Caret(view, 0, 3);
        Press(view, Key.Delete); ShapeText(fixture.Shape).Should().Be("TARET"); Caret(view, 0, 3);
        Press(view, Key.Enter); fixture.Shape.TextParagraphs.Select(paragraph => paragraph.PlainText).Should().Equal("TAR", "ET"); Caret(view, 1, 0);
        var accepted = fixture.Owner.GetCommittedState(); accepted.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        view.Undo(); ShapeText(fixture.Shape).Should().Be("TARET"); Caret(view, 0, 3);
        view.Undo(); ShapeText(fixture.Shape).Should().Be("TARGET"); Caret(view, 0, 3);
        view.Undo(); ShapeText(fixture.Shape).Should().Be("TARXGET"); Caret(view, 0, 4);
        view.Undo(); ShapeText(fixture.Shape).Should().Be("TARGET"); Caret(view, 0, 3);
        fixture.Owner.GetCommittedState().Availability.Should().Be(before.Availability); fixture.Owner.GetCommittedState().Identity.Should().Be(before.Identity);
        for (var index = 0; index < 4; index++) view.Redo(); Caret(view, 1, 0);
        fixture.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity); fixture.Owner.GetCommittedState().ChangeSequence.Should().BeGreaterThan(accepted.ChangeSequence);
        BodyText(fixture.Document).Should().Be(body); view.Document.Should().BeSameAs(fixture.Owner.Document);
        var beforeSave = Snapshot(fixture.Document); var saveState = fixture.Owner.GetCommittedState();
        using var stream = new MemoryStream(); DocxWriter.Write(view.Document, stream); stream.Position = 0;
        var reopened = DocxReader.Read(stream); var savedAnchor = reopened.FinalSectionHeadersFooters.Header!.Paragraphs.Single();
        var drawing = savedAnchor.Runs.Single(run => run.Shape is not null || run.DrawingGroup is not null);
        var savedShape = drawing.Shape ?? (Shape)drawing.DrawingGroup!.Children[1];
        savedShape.TextParagraphs.Select(paragraph => paragraph.PlainText).Should().Equal("TAR", "ET");
        BodyText(reopened).Should().Be(body); SamePayload(beforeSave, fixture.Document); fixture.Owner.GetCommittedState().Should().Be(saveState);
    });

    [Theory]
    [InlineData(3, "AéZ", 1)]
    [InlineData(5, "A😀Z", 3)]
    public Task BackspaceDeletesOneWholeUnicodeTextElement(int offset, string expected, int caret) => Run(() =>
    {
        using var fixture = new Fixture("direct", text: "A😀éZ"); var view = fixture.View; var body = BodyText(fixture.Document);
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, offset).Should().BeTrue(); Press(view, Key.Back);
        ShapeText(fixture.Shape).Should().Be(expected); Caret(view, 0, caret); BodyText(fixture.Document).Should().Be(body);
        view.Undo(); ShapeText(fixture.Shape).Should().Be("A😀éZ"); Caret(view, 0, offset); view.Redo(); ShapeText(fixture.Shape).Should().Be(expected);
    });

    [Fact]
    public Task PartialAtomicFieldDeletionIsConsumedWithoutTouchingTheFieldOrBody() => Run(() =>
    {
        using var fixture = new Fixture("field"); var view = fixture.View;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 5).Should().BeTrue();
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState();
        Press(view, Key.Back); SamePayload(before, fixture.Document); fixture.Owner.GetCommittedState().Should().Be(state);
        fixture.Shape.TextParagraphs[0].Runs[1].FieldKind.Should().Be(RunFieldKind.Date); fixture.Shape.TextParagraphs[0].Runs[1].Text.Should().Be("DATE");
        view.CanUndo.Should().BeFalse(); view.ShapeTextCaretInfo.Should().BeNull();
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 0).Should().BeTrue(); Type(view, "X");
        fixture.Shape.TextParagraphs[0].Runs.Should().ContainSingle(run => run.FieldKind == RunFieldKind.Date && run.Text == "DATE");
        view.Undo(); SamePayload(before, fixture.Document); fixture.Owner.GetCommittedState().Identity.Should().Be(state.Identity);
    });

    [Theory]
    [InlineData("readonly")]
    [InlineData("final")]
    [InlineData("anchor-lock")]
    public Task ProtectedShapeRemainsViewableButAllBasicInputIsConsumedWithoutWrites(string protection) => Run(() =>
    {
        using var fixture = new Fixture("direct", protection); var view = fixture.View;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 2).Should().BeTrue(); Layout(view);
        PaintCaret(view).Bounds.Width.Should().BeGreaterThan(0);
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var info = view.HeaderFooterShapeCaretInfo;
        var changes = 0; var receipts = new List<DocumentCommittedTransition>(); fixture.Owner.Changed += () => changes++;
        using var observer = fixture.Owner.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        Type(view, "BLOCKED"); Press(view, Key.Back); Press(view, Key.Delete); Press(view, Key.Enter);
        SamePayload(before, fixture.Document); fixture.Owner.GetCommittedState().Should().Be(state); view.HeaderFooterShapeCaretInfo.Should().Be(info);
        changes.Should().Be(0); receipts.Should().BeEmpty(); view.CanUndo.Should().BeFalse(); view.ShapeTextCaretInfo.Should().BeNull();
    });

    [Theory]
    [InlineData("anchor")]
    [InlineData("paragraph")]
    [InlineData("lease")]
    public Task StaleSourceOrRetiredAttachmentNeverFallsThroughToBody(string damage) => Run(() =>
    {
        using var fixture = new Fixture("direct"); var view = fixture.View;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 2).Should().BeTrue();
        if (damage == "anchor") fixture.Anchor.Runs[^1] = ModelRun.FromShape(fixture.Shape);
        if (damage == "paragraph") fixture.Shape.TextParagraphs[0] = Text("FOREIGN", "HF_TARGET");
        if (damage == "lease") fixture.Owner.Dispose();
        // Deliberate raw fixture replacements prove refusal, not committed dirty-state attestation.
        var before = Snapshot(fixture.Document);
        DocumentCommittedStateSnapshot? state = damage == "lease" ? null : fixture.Owner.GetCommittedState();
        Type(view, "BLOCKED"); Press(view, Key.Back); Press(view, Key.Delete); Press(view, Key.Enter);
        SamePayload(before, fixture.Document); if (state is { } current) fixture.Owner.GetCommittedState().Should().Be(current);
        view.ShapeTextCaretInfo.Should().BeNull();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AcceptedHistoryDoesNotRetainTheRetiredOriginAndPeerCanUndoRedo(bool split) => Run(() =>
    {
        var document = CreateDocument("direct", null, "TARGET", out var shape, out _);
        using var owner = new OpenDocumentEditingSession(document); using var peer = new DocumentView(); peer.AttachDocument(owner);
        var before = owner.GetCommittedState(); var weak = EditAndRetire(owner, split);
        for (var count = 0; count < 8 && weak.IsAlive; count++) { Dispatcher.UIThread.RunJobs(); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        weak.IsAlive.Should().BeFalse("accepted source commands and pure caret data cannot retain the originating renderer");
        ShapeText(shape).Should().Be(split ? "TAR\nGET" : "TARXGET");
        peer.Undo(); ShapeText(shape).Should().Be("TARGET"); owner.GetCommittedState().Identity.Should().Be(before.Identity);
        peer.HeaderFooterShapeCaretInfo.Should().BeNull("the peer does not inherit another view's caret"); peer.ShapeTextCaretInfo.Should().BeNull();
        peer.Redo(); ShapeText(shape).Should().Be(split ? "TAR\nGET" : "TARXGET");
    });

    [Fact]
    public Task ReentrantPlacementObserverCannotLeaveCaretOnAReplacementBinding() => Run(() =>
    {
        using var fixture = new Fixture("direct"); var view = fixture.View; var target = fixture.Instance().SourceTarget;
        var replacement = CreateDocument("direct", null, "OTHER", out _, out _); using var owner = new OpenDocumentEditingSession(replacement);
        var reached = false; void Replace() { if (reached) return; reached = true; view.AttachDocument(owner); }
        view.CaretMoved += Replace;
        try { view.PlaceCaretInHeaderFooterShape(target, 0, 0, 1).Should().BeFalse(); } finally { view.CaretMoved -= Replace; }
        reached.Should().BeTrue(); view.Document.Should().BeSameAs(replacement); view.HeaderFooterShapeCaretInfo.Should().BeNull(); view.ShapeTextCaretInfo.Should().BeNull();
        ShapeText(fixture.Shape).Should().Be("TARGET"); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task PublicClipboardRoutesUseTheTextboxAndUnsupportedDocumentRoutesDoNotUseHiddenBodySelection() => Run(() =>
    {
        using var fixture = new Fixture("direct"); var view = fixture.View;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 1).Should().BeTrue(); Press(view, Key.Right, KeyModifiers.Shift);
        view.SelectedText.Should().Be("A"); view.GetSelectionRichSnapshot().Document.Should().BeSameAs(fixture.Owner.Document);
        var selectedSource = view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        selectedSource.Paragraph.Should().BeSameAs(fixture.Shape.TextParagraphs[0]);
        selectedSource.StartOffset.Should().Be(1); selectedSource.EndOffset.Should().Be(2);
        view.TryGetDisplaySelectionProjection(out _, out _).Should().BeFalse();
        view.HasUnsupportedRichDisplaySelection().Should().BeTrue(); view.IsDisplaySelectionDeletionBlocked().Should().BeTrue();
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var body = BodyText(fixture.Document);
        foreach (var route in new[] { "delete", "plain", "merge" })
        {
            var accepted = route == "delete" ? view.TryDeleteSelection()
                : route == "plain" ? view.PastePlainText("PASTE") : view.PasteMergeFormatting("PASTE");
            accepted.Should().BeTrue(route);
            ShapeText(fixture.Shape).Should().Be(route == "delete" ? "TRGET" : "TPASTERGET");
            BodyText(fixture.Document).Should().Be(body);
            fixture.Owner.GetCommittedState().Identity.Should().NotBe(state.Identity); view.CanUndo.Should().BeTrue();
            view.Undo(); Layout(view); SamePayload(before, fixture.Document);
            fixture.Owner.GetCommittedState().Identity.Should().Be(state.Identity);
            view.SelectedText.Should().Be("A"); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        }
        view.SelectAllText(); view.SelectedText.Should().Be("TARGET"); SamePayload(before, fixture.Document);
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 1).Should().BeTrue(); Press(view, Key.Right, KeyModifiers.Shift);
        var unsupportedState = fixture.Owner.GetCommittedState();
        var incoming = DocumentEmbeddedFontTests.Document(); incoming.Blocks.Clear(); incoming.Blocks.Add(Table.Create(1, 1));
        view.PasteKeepSourceFormatting(incoming).Should().BeFalse(); view.InsertDocument(incoming);
        view.CanOpenFontDialogForCurrentTextTarget().Should().BeTrue(); view.CaptureNamedStyleTarget().Should().BeNull();
        // Selected character formatting is now admitted separately; unsupported rich insertion,
        // named styles and paragraph changes must still leave this exact HF source untouched.
        view.CanFormatParagraphSelection.Should().BeFalse(); view.SetAlignment(FreeW.Core.Model.TextAlignment.Center);
        SamePayload(before, fixture.Document); fixture.Owner.GetCommittedState().Should().Be(unsupportedState); view.SelectedText.Should().Be("A"); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NativeLiteralTypingUsesTrackedInsertionAndWithdrawingOwnTextKeepsTheOriginal(bool forced) => Run(() =>
    {
        using var fixture = new Fixture("direct", forced ? "track-only" : "tracking"); var view = fixture.View; view.RevisionAuthor = "Editor";
        using var dateProvider = StructuralRevisionTestProviders.InstallDateProvider(view, () => StructuralRevisionTestProviders.DateXml);
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 3).Should().BeTrue(); Type(view, "X");
        var insertion = fixture.Shape.TextParagraphs[0].Runs.Should().ContainSingle(run => run.Text == "X" && run.Revision == RevisionKind.Inserted).Which;
        insertion.RevisionAuthor.Should().Be("Editor"); insertion.RevisionDateXml.Should().Be(StructuralRevisionTestProviders.DateXml);
        ShapeText(fixture.Shape).Should().Be("TARXGET"); Press(view, Key.Back); ShapeText(fixture.Shape).Should().Be("TARGET");
        fixture.Shape.TextParagraphs[0].Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
        view.Undo(); ShapeText(fixture.Shape).Should().Be("TARXGET"); view.Redo(); ShapeText(fixture.Shape).Should().Be("TARGET");
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 3).Should().BeTrue(); Press(view, Key.Delete);
        var deleted = fixture.Shape.TextParagraphs[0].Runs.Should().ContainSingle(run => run.Revision == RevisionKind.Deleted && run.Text == "G").Which;
        deleted.RevisionAuthor.Should().Be("Editor"); deleted.RevisionDateXml.Should().Be(StructuralRevisionTestProviders.DateXml);
        ShapeText(fixture.Shape).Should().Be("TARGET"); Caret(view, 0, 4);
        view.Undo(); fixture.Shape.TextParagraphs[0].Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None); view.Redo();
        var beforeSplit = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState();
        var originalParagraph = fixture.Shape.TextParagraphs[0]; var originalBody = BodyText(fixture.Document); Press(view, Key.Enter);
        ShapeText(fixture.Shape).Should().Be("TARG\nET"); fixture.Shape.TextParagraphs.Should().HaveCount(2);
        var mark = fixture.Shape.TextParagraphs[0]; mark.MarkRevision.Should().Be(RevisionKind.Inserted);
        mark.MarkRevisionAuthor.Should().Be("Editor"); mark.MarkRevisionDateXml.Should().Be(StructuralRevisionTestProviders.DateXml);
        fixture.Shape.TextParagraphs[1].MarkRevision.Should().Be(RevisionKind.None); Caret(view, 1, 0);
        BodyText(fixture.Document).Should().Be(originalBody); var accepted = Snapshot(fixture.Document); var acceptedState = fixture.Owner.GetCommittedState();
        acceptedState.Identity.Should().NotBe(state.Identity); view.Undo(); SamePayload(beforeSplit, fixture.Document);
        fixture.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(originalParagraph);
        fixture.Owner.GetCommittedState().Identity.Should().Be(state.Identity); Caret(view, 0, 4);
        view.Redo(); SamePayload(accepted, fixture.Document); fixture.Owner.GetCommittedState().Identity.Should().Be(acceptedState.Identity); Caret(view, 1, 0);
    });

    [Theory]
    [InlineData("binding")]
    [InlineData("selection")]
    [InlineData("tracking")]
    [InlineData("protection")]
    [InlineData("source")]
    public Task StructuralDateProviderCannotRetargetOrChangeTheAdmittedHfEdit(string change) => Run(() =>
    {
        using var fixture = new Fixture("direct", "tracking"); var view = fixture.View; view.RevisionAuthor = "Editor";
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 3).Should().BeTrue();
        var original = fixture.Shape.TextParagraphs[0]; var originalRun = original.Runs[0];
        var replacement = CreateDocument("direct", null, "OTHER", out _, out _); using var replacementOwner = new OpenDocumentEditingSession(replacement);
        var replacementBefore = Snapshot(replacement); var state = fixture.Owner.GetCommittedState(); var reads = 0; string? afterCallback = null;
        var changes = 0; var receipts = new List<DocumentCommittedTransition>(); fixture.Owner.Changed += () => changes++;
        using var observer = fixture.Owner.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        using var provider = StructuralRevisionTestProviders.InstallDateProvider(view, () =>
        {
            reads++;
            if (change == "binding") view.AttachDocument(replacementOwner);
            else if (change == "selection") Press(view, Key.Left);
            else if (change == "tracking") fixture.Document.TrackRevisions = false;
            else if (change == "protection") fixture.Document.Protection = new(ProtectionMode.ReadOnly);
            else originalRun.Formatting = originalRun.Formatting with { Italic = true };
            afterCallback = Snapshot(fixture.Document); return StructuralRevisionTestProviders.DateXml;
        });
        Press(view, Key.Enter); reads.Should().Be(1); afterCallback.Should().NotBeNull(); SamePayload(afterCallback!, fixture.Document);
        SamePayload(replacementBefore, replacement); fixture.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(original);
        original.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
        fixture.Owner.GetCommittedState().Should().Be(state); changes.Should().Be(0); receipts.Should().BeEmpty();
        view.CanUndo.Should().BeFalse(); view.ShapeTextCaretInfo.Should().BeNull();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BehindDocumentDrawingDoesNotStealBodyClicksUntilExplicitHfActivation(bool grouped) => Run(() =>
    {
        using var fixture = new Fixture(grouped ? "behind-group" : "behind"); var view = fixture.View;
        view.FindNext("AWAY").Should().BeTrue(); Press(view, Key.Left); Layout(view);
        var bodyPoint = new Point(view.CaretLeft + 1, view.CaretTop + 4);
        fixture.Instance().Bounds.Contains(bodyPoint).Should().BeTrue("the fixture must really overlap BODY text");
        var windowPoint = view.TranslatePoint(bodyPoint, fixture.Window); windowPoint.Should().NotBeNull();
        fixture.Window.MouseDown(windowPoint!.Value, MouseButton.Left); fixture.Window.MouseUp(windowPoint.Value, MouseButton.Left);
        view.HeaderFooterShapeCaretInfo.Should().BeNull(); view.CurrentParagraphStyleId.Should().Be("BODY_STYLE");
        view.PlaceCaretInHeaderFooterShape(fixture.Instance().SourceTarget, 0, 0, 0).Should().BeTrue();
        fixture.Window.MouseDown(windowPoint.Value, MouseButton.Left); fixture.Window.MouseUp(windowPoint.Value, MouseButton.Left);
        view.HeaderFooterShapeCaretInfo.Should().NotBeNull(); view.HeaderFooterShapeCaretInfo!.Value.SourceTarget.Shape.Should().BeSameAs(fixture.Shape);
        view.CanUndo.Should().BeFalse();
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference EditAndRetire(OpenDocumentEditingSession owner, bool split)
    {
        var view = new DocumentView(); view.AttachDocument(owner); var window = new Window { Content = view, Width = 900, Height = 800 };
        window.Show(); Layout(view); view.Focus(); var instance = view.HeaderFooterShapeRenderInstances.Single(item => item.SourceTarget.Shape.Kind == ShapeKind.TextBox);
        view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 3).Should().BeTrue(); if (split) Press(view, Key.Enter); else Type(view, "X");
        var weak = new WeakReference(view); window.Content = null; window.Close(); view.Dispose(); return weak;
    }

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; } internal Shape Shape { get; } internal Paragraph Anchor { get; }
        internal OpenDocumentEditingSession Owner { get; } internal DocumentView View { get; } internal Window Window { get; }
        internal Fixture(string kind, string? protection = null, string text = "TARGET")
        {
            Document = CreateDocument(kind, protection, text, out var shape, out var anchor); Shape = shape; Anchor = anchor;
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner);
            Window = new Window { Content = View, Width = 900, Height = 800 }; Window.Show(); Layout(View); View.Focus().Should().BeTrue();
            View.FindNext("AWAY").Should().BeTrue(); Press(View, Key.Left); Layout(View);
        }
        internal DocumentView.HeaderFooterShapeRenderInstance Instance() { Layout(View); return View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, Shape)); }
        public void Dispose() { Window.Close(); View.Dispose(); Owner.Dispose(); }
    }

    private static TextDocument CreateDocument(string kind, string? protection, string text, out Shape shape, out Paragraph anchor)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.Styles["HF_TARGET"] = new DocumentStyle { Id = "HF_TARGET", Name = "HF target", Run = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 14 } };
        document.Styles["BODY_STYLE"] = new DocumentStyle { Id = "BODY_STYLE", Name = "Body", Run = DocumentEmbeddedFontTests.Formatting() };
        document.Blocks.Add(Text("BODY", "BODY_STYLE")); document.Blocks.Add(Text("AWAY", "BODY_STYLE")); document.Blocks.Add(Text("END", "BODY_STYLE"));
        var target = Text(kind.EndsWith("wrapped", StringComparison.Ordinal) ? "ALPHA BETA GAMMA DELTA" : text, "HF_TARGET");
        if (kind == "field") { target.Runs.Clear(); target.Runs.Add(new("A")); target.Runs.Add(new("DATE") { FieldKind = RunFieldKind.Date }); target.Runs.Add(new("B")); }
        shape = new Shape(ShapeKind.TextBox, kind.EndsWith("wrapped", StringComparison.Ordinal) ? 60 : 220, kind.EndsWith("wrapped", StringComparison.Ordinal) ? 220 : 90, "#A7D96D")
        { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, HorizontalOffsetPt = 15, VerticalOffsetPt = 25 }, RotationAngle = kind == "rotated" ? 27 : 0 };
        if (kind != "empty") shape.TextParagraphs.Add(target);
        if (kind == "multi-wrapped") shape.TextParagraphs.Add(Text("SECOND PARA WRAPPED END", "HF_TARGET"));
        anchor = Text("HF_ANCHOR", "Normal");
        ModelGroup? group = null;
        if (kind is "group" or "behind-group")
        {
            group = new ModelGroup { WidthPt = 280, HeightPt = 120, RotationAngle = kind == "group" ? 19 : 0,
                FlipH = kind == "group", Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, HorizontalOffsetPt = 15, VerticalOffsetPt = 25 } };
            group.Children.Add(new Shape(ShapeKind.Rectangle, 10, 10, "#FFFFFF")); group.Children.Add(shape);
            group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((kind == "behind-group" ? 0 : 10, 5)); anchor.Runs.Add(ModelRun.FromDrawingGroup(group));
        }
        else anchor.Runs.Add(ModelRun.FromShape(shape));
        if (kind is "behind" or "behind-group")
        {
            var placement = new FloatingPlacement { Wrapping = ImageWrapping.Behind, VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = document.Page.MarginTopPt, HorizontalAnchor = HorizontalAnchor.Margin };
            if (group is not null) group.Placement = placement; else shape.Placement = placement;
        }
        HeaderFooter story;
        if (kind is "ordered" or "ordered-clipped")
        {
            var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 360; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
            if (kind == "ordered") { table.Rows[0].HeightPt = 160; table.Rows[0].HeightRule = TableRowHeightRule.AtLeast; }
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(anchor); story = HeaderFooter.FromOrderedBlocks([table]);
        }
        else story = new HeaderFooter { Paragraphs = { anchor } };
        document.FinalSectionHeadersFooters.Header = story;
        if (protection == "readonly") document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
        if (protection == "final") document.MarkedAsFinal = true;
        if (protection == "anchor-lock") anchor.Runs[^1].Control = new FreeW.Core.Model.ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        if (protection == "tracking") document.TrackRevisions = true;
        if (protection == "track-only") document.Protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
        HeaderFooter.ValidateOrderedDocumentOwnership(document); return document;
    }
    private static Paragraph Text(string value, string style) => new() { StyleId = style, Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting() with { FontSizePt = style == "HF_TARGET" ? 14 : 12 }) } };
    private static string ShapeText(Shape shape) => string.Join("\n", shape.TextParagraphs.Select(paragraph => paragraph.PlainText));
    private static string BodyText(TextDocument document) => string.Join("\n", document.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText));
    private static void Caret(DocumentView view, int paragraph, int offset) { Layout(view); view.HeaderFooterShapeCaretInfo.Should().NotBeNull(); view.HeaderFooterShapeCaretInfo!.Value.ParagraphIndex.Should().Be(paragraph); view.HeaderFooterShapeCaretInfo!.Value.ParagraphOffset.Should().Be(offset); view.ShapeTextCaretInfo.Should().BeNull(); }
    private static void Type(DocumentView view, string value) { var args = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = value }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(view); }
    private static void Press(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None) { var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(view); }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static Point Center(DocumentView.HeaderFooterShapeQuad quad) => new((quad.TopLeft.X + quad.TopRight.X + quad.BottomRight.X + quad.BottomLeft.X) / 4, (quad.TopLeft.Y + quad.TopRight.Y + quad.BottomRight.Y + quad.BottomLeft.Y) / 4);
    private sealed record PaintClip(Geometry Shape, Matrix Transform);
    private sealed record CaretPaint(Geometry Shape, Matrix Transform, IReadOnlyList<PaintClip> Clips)
    {
        internal Rect Bounds
        {
            get
            {
                var bounds = Shape.Bounds.TransformToAABB(Transform);
                foreach (var clip in Clips) bounds = bounds.Intersect(clip.Shape.Bounds.TransformToAABB(clip.Transform));
                return bounds;
            }
        }
        internal bool Contains(Point point) => Shape.FillContains(point.Transform(Transform.Invert()))
            && Clips.All(clip => clip.Shape.FillContains(point.Transform(clip.Transform.Invert())));
    }
    private static CaretPaint PaintCaret(DocumentView view) => PaintedGeometry(view, Colors.Black)
        .Should().ContainSingle("one visible exact native caret must paint through its real clips").Which;
    private static CaretPaint[] PaintedGeometry(DocumentView view, Color color)
    { var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context); return GeometryPaints(group, Matrix.Identity, color, []).ToArray(); }
    private static IEnumerable<CaretPaint> GeometryPaints(DrawingGroup group, Matrix parent, Color color, IReadOnlyList<PaintClip> parents)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        IReadOnlyList<PaintClip> clips = group.ClipGeometry is { } clip ? [.. parents, new PaintClip(clip, transform)] : parents;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var caret in GeometryPaints(nested, transform, color, clips)) yield return caret;
            else if (child is GeometryDrawing { Geometry: { } geometry, Brush: ISolidColorBrush brush } painted && brush.Color == color
                && (color != Colors.Black || painted.Pen is null))
            {
                var paint = new CaretPaint(geometry, transform, clips.ToArray());
                if (paint.Bounds.Width > 0 && paint.Bounds.Height > 0) yield return paint;
            }
    }
    private static void EqualRect(Rect actual, Rect expected) { actual.X.Should().BeApproximately(expected.X, 0.001); actual.Y.Should().BeApproximately(expected.Y, 0.001); actual.Width.Should().BeApproximately(expected.Width, 0.001); actual.Height.Should().BeApproximately(expected.Height, 0.001); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new { body = document.Blocks.Cast<Paragraph>().ToArray(), header = document.FinalSectionHeadersFooters.Header,
        document.Styles, document.DefaultRun, document.DefaultParagraph, document.Page, document.Properties, document.TrackRevisions, document.Protection, document.MarkedAsFinal,
        font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)) }, new JsonSerializerOptions { IncludeFields = true });
    private static void SamePayload(string before, TextDocument document) { var after = Snapshot(document); string.Equals(before, after, StringComparison.Ordinal).Should().BeTrue("before {0}, after {1}", DocumentEmbeddedFontTests.Hash(System.Text.Encoding.UTF8.GetBytes(before)), DocumentEmbeddedFontTests.Hash(System.Text.Encoding.UTF8.GetBytes(after))); }
}
