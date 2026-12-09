using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontFormattingTargetRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly RunFormatting Initial = DocumentEmbeddedFontTests.Formatting() with
    {
        TextEffects = new RunTextEffects { Glow = "<raw-glow keep='yes'/>", ContextualAlternates = "<raw-invalid/>" },
    };
    private static void EnableAlternates(DocumentView view) => view.ApplyTextEffectFormatting(format => format with
        { TextEffects = format.TextEffects.WithContextualAlternates(true) });
    private static bool? Alternates(RunFormatting format) => RunContextualAlternatesCodec.Read(format.TextEffects?.ContextualAlternates);

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("hf-cell")]
    [InlineData("hf-nested")]
    [InlineData("shape")]
    public Task CombinedPlanFormatsOnlyItsOwnerAndPreservesRawMetadataThroughOneUndo(string surface) => Run(() =>
    {
        using var fixture = Create(surface, selection: true);
        var view = fixture.View; var before = fixture.Current().Runs.Select(run => run.Formatting).ToArray();
        var outerBefore = fixture.Outer.Runs.Select(run => run.Formatting).ToArray();
        var changes = 0; view.DocumentChanged += () => changes++;
        view.SelectedText.Should().Be("target");
        var token = view.CaptureFontFormattingTarget(); var seed = view.GetSelectionFormatting().Run;
        view.TryExecuteFontFormatting(token, "Font", () =>
        {
            view.SetSelectionFontSize(20);
            view.ApplyAdvancedFontFormatting(seed with { CharacterSpacingPt = 1.5 }, seed);
            view.ToggleBold();
            EnableAlternates(view);
        }).Should().BeTrue();
        var selected = fixture.Current().Runs.Where(run => run.Text == "target").Single();
        selected.Formatting.FontSizePt.Should().Be(20); selected.Formatting.Bold.Should().BeTrue();
        selected.Formatting.CharacterSpacingPt.Should().Be(1.5);
        Alternates(selected.Formatting).Should().BeTrue(); selected.Formatting.TextEffects!.Glow.Should().Be(Initial.TextEffects!.Glow);
        selected.HyperlinkUrl.Should().Be("https://example.invalid/target"); selected.HyperlinkTooltip.Should().Be("kept");
        selected.StyleId.Should().Be("UnresolvedRunStyle");
        fixture.Current().Runs.Where(run => run.Text != "target").Select(run => run.Formatting)
            .Should().Equal(Enumerable.Repeat(Initial, before.Length - 1));
        if (surface != "body") fixture.Outer.Runs.Select(run => run.Formatting).Should().Equal(outerBefore);
        view.SelectedText.Should().Be("target"); changes.Should().Be(1);
        view.Undo(); fixture.Current().Runs.Select(run => run.Formatting).Should().Equal(before); view.CanUndo.Should().BeFalse();
        view.Redo(); Alternates(fixture.Current().Runs.Single(run => run.Text == "target").Formatting).Should().BeTrue();
        fixture.Story?.EnsureValidStructure();
    });

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("hf-nested")]
    [InlineData("shape")]
    public Task CollapsedPendingComposesAndIsReportedBeforeOnlyNewTextReceivesIt(string surface) => Run(() =>
    {
        using var fixture = Create(surface, selection: false); var view = fixture.View;
        var before = fixture.Current().PlainText;
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () =>
        {
            view.SetSelectionFontSize(20);
            EnableAlternates(view);
        }).Should().BeTrue();
        fixture.Current().PlainText.Should().Be(before);
        fixture.Current().Runs.Should().OnlyContain(run => run.Formatting == Initial);
        view.CanUndo.Should().BeFalse();
        var pending = view.GetSelectionFormatting().Run;
        pending.FontSizePt.Should().Be(20); Alternates(pending).Should().BeTrue();
        // A subsequent independent formatting step composes with the pending raw value.
        view.SetFontColor("#7632A4");
        view.GetSelectionFormatting().Run.FontSizePt.Should().Be(20);
        view.InsertText("X");
        fixture.Current().PlainText.Should().Be(before.Insert(fixture.Offset, "X"));
        var inserted = fixture.Current().Runs.Single(run => run.Text == "X");
        inserted.Formatting.FontSizePt.Should().Be(20); inserted.Formatting.ColorHex.Should().Be("#7632A4");
        Alternates(inserted.Formatting).Should().BeTrue();
        fixture.Current().Runs.Where(run => run.Text != "X").Should().OnlyContain(run => run.Formatting == Initial);
        view.Undo(); fixture.Current().PlainText.Should().Be(before); view.CanUndo.Should().BeFalse();
        view.Redo(); Alternates(fixture.Current().Runs.Single(run => run.Text == "X").Formatting).Should().BeTrue();
    });

    [Fact]
    public Task RectangularSelectionIncludesEmptyCellMarksWithoutTouchingStaleBodySelection() => Run(() =>
    {
        var doc = BaseDocument(); var body = Text("outer"); doc.Blocks.Add(body);
        var table = Table.Create(1, 2); table.Rows[0].Cells[0].Paragraphs.Clear();
        var empty = new Paragraph(); table.Rows[0].Cells[0].Paragraphs.Add(empty);
        var text = Text("target"); table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(text);
        doc.Blocks.Add(table);
        using var view = Layout(doc); view.SelectAllText(); view.SetCellBlockSelection(1, 0, 0, 0, 1);
        var token = view.CaptureFontFormattingTarget();
        view.TryExecuteFontFormatting(token, "Font", () => { view.SetSelectionFontSize(18); EnableAlternates(view); }).Should().BeTrue();
        empty.Runs.Should().BeEmpty(); empty.MarkFormatting!.FontSizePt.Should().Be(18);
        Alternates(empty.MarkFormatting).Should().BeTrue(); Alternates(text.Runs.Single().Formatting).Should().BeTrue();
        body.Runs.Single().Formatting.Should().Be(Initial);
        view.Undo(); empty.MarkFormatting.Should().BeNull(); text.Runs.Single().Formatting.Should().Be(Initial);
        view.CanUndo.Should().BeFalse(); view.Redo(); Alternates(empty.MarkFormatting!).Should().BeTrue();
    });

    [Fact]
    public Task SelectedBodyParagraphMarkIsAuthoredAndUndoneSeparatelyFromItsEmptyRuns() => Run(() =>
    {
        var doc = BaseDocument(); var empty = new Paragraph(); doc.Blocks.Add(empty); doc.Blocks.Add(Text("tail"));
        using var view = Layout(doc); view.SelectAllText();
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => EnableAlternates(view)).Should().BeTrue();
        empty.Runs.Should().BeEmpty(); Alternates(empty.MarkFormatting!).Should().BeTrue();
        view.Undo(); empty.MarkFormatting.Should().BeNull(); view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BodyToggleIncludesSelectedMarksAndLeavesTheFinalUnselectedMarkUntouched(bool selectedMarkBold) => Run(() =>
    {
        var doc = BaseDocument(); var first = Text("first"); var last = Text("last");
        var textFormat = Initial with { Bold = true };
        first.Runs[0].Formatting = textFormat; last.Runs[0].Formatting = textFormat;
        var selectedMark = Initial with { Bold = selectedMarkBold, FontSizePt = 19 };
        var finalMark = Initial with { Bold = !selectedMarkBold, FontSizePt = 27 };
        first.MarkFormatting = selectedMark; last.MarkFormatting = finalMark;
        doc.Blocks.Add(first); doc.Blocks.Add(last);
        using var view = Layout(doc); view.SelectAllText(); view.ToggleBold();
        var desired = !selectedMarkBold;
        var expectedOff = selectedMarkBold ? RunToggleOverrides.Bold : RunToggleOverrides.None;
        var expectedText = textFormat with { Bold = desired, ExplicitlyOff = expectedOff };
        var expectedMark = selectedMark with { Bold = desired, ExplicitlyOff = expectedOff };
        first.Runs.Single().Formatting.Should().Be(expectedText);
        last.Runs.Single().Formatting.Should().Be(expectedText);
        first.MarkFormatting.Should().Be(expectedMark);
        RunStyleCascade.Resolve(doc, first, first.Runs.Single()).Bold.Should().Be(desired);
        RunStyleCascade.Resolve(doc, last, last.Runs.Single()).Bold.Should().Be(desired);
        RunStyleCascade.Resolve(doc, first, new Run(string.Empty, first.MarkFormatting!)).Bold.Should().Be(desired);
        last.MarkFormatting.Should().BeSameAs(finalMark);
        view.Undo(); view.CanUndo.Should().BeFalse();
        first.Runs.Single().Formatting.Should().Be(textFormat);
        last.Runs.Single().Formatting.Should().Be(textFormat);
        first.MarkFormatting.Should().BeSameAs(selectedMark); last.MarkFormatting.Should().BeSameAs(finalMark);
        view.Redo(); first.MarkFormatting.Should().Be(expectedMark);
        first.Runs.Single().Formatting.Should().Be(expectedText); last.Runs.Single().Formatting.Should().Be(expectedText);
        RunStyleCascade.Resolve(doc, first, first.Runs.Single()).Bold.Should().Be(desired);
        RunStyleCascade.Resolve(doc, first, new Run(string.Empty, first.MarkFormatting!)).Bold.Should().Be(desired);
        last.MarkFormatting.Should().BeSameAs(finalMark);
    });

    [Fact]
    public Task BodyLiteralFormattingBesideAnAtomicFieldPreservesTheFieldAndUnselectedMetadata() => Run(() =>
    {
        var doc = BaseDocument(); var paragraph = Text("target");
        var field = new Run("23", Initial) { FieldKind = RunFieldKind.PageNumber };
        paragraph.Runs.Add(field); doc.Blocks.Add(paragraph);
        using var view = Layout(doc); view.FindNext("target").Should().BeTrue();
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => EnableAlternates(view)).Should().BeTrue();
        var kept = paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber);
        kept.Text.Should().Be("23"); kept.Formatting.Should().Be(Initial);
        Alternates(paragraph.Runs.Single(run => run.Text == "target").Formatting).Should().BeTrue();
        view.Undo(); paragraph.Runs.Should().Contain(field); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task StaleCapturedSelectionRefusesBeforeAnyPlanOrUndoGroupSideEffect() => Run(() =>
    {
        using var fixture = Create("body", selection: true); var view = fixture.View;
        var token = view.CaptureFontFormattingTarget(); view.InsertText("replacement");
        var called = false; var text = fixture.Current().PlainText;
        view.TryExecuteFontFormatting(token, "Font", () => { called = true; EnableAlternates(view); }).Should().BeFalse();
        called.Should().BeFalse(); fixture.Current().PlainText.Should().Be(text);
        fixture.Current().Runs.Should().OnlyContain(run => Alternates(run.Formatting) != true);
        view.Undo(); fixture.Current().PlainText.Should().Be("left target right"); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task ThrowingPlanRestoresBothAppliedSourceAndPreexistingOwnerPending() => Run(() =>
    {
        using var fixture = Create("cell", selection: false); var view = fixture.View;
        view.SetSelectionFontSize(18);
        Action apply = () => view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () =>
        { EnableAlternates(view); throw new InvalidOperationException("deliberate plan failure"); });
        apply.Should().Throw<InvalidOperationException>(); view.CanUndo.Should().BeFalse();
        view.GetSelectionFormatting().Run.FontSizePt.Should().Be(18);
        Alternates(view.GetSelectionFormatting().Run).Should().NotBeTrue();
        view.InsertText("X"); var inserted = fixture.Current().Runs.Single(run => run.Text == "X");
        inserted.Formatting.FontSizePt.Should().Be(18); Alternates(inserted.Formatting).Should().NotBeTrue();
    });

    [Fact]
    public Task ThrowingSelectedPlanRollsBackAlreadyAppliedCommandsWithoutHistory() => Run(() =>
    {
        using var fixture = Create("hf-nested", selection: true); var view = fixture.View;
        var source = fixture.Current(); var before = source.Runs.ToArray(); var changes = 0; view.DocumentChanged += () => changes++;
        Action apply = () => view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () =>
        { view.SetSelectionFontSize(20); EnableAlternates(view); throw new InvalidOperationException("deliberate plan failure"); });
        apply.Should().Throw<InvalidOperationException>(); source.Runs.Should().Equal(before);
        view.SelectedText.Should().Be("target"); view.CanUndo.Should().BeFalse(); changes.Should().Be(0);
        fixture.Story!.EnsureValidStructure();
    });

    [Fact]
    public Task LeavingAndReturningToCellCaretCannotReactivateOldPendingFormatting() => Run(() =>
    {
        using var fixture = Create("cell", selection: false); var view = fixture.View;
        EnableAlternates(view); view.PlaceCaretInCell(1, 0, 0, 0, 2); view.PlaceCaretInCell(1, 0, 0, 0, 1);
        view.InsertText("X"); fixture.Current().Runs.Should().OnlyContain(run => Alternates(run.Formatting) != true);
    });

    [Fact]
    public Task LockedRecognizedHeaderOwnerCannotFormatTheOuterBody() => Run(() =>
    {
        using var fixture = Create("hf-nested", selection: true, lockedHeader: true); var view = fixture.View;
        var called = false;
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => { called = true; EnableAlternates(view); }).Should().BeFalse();
        called.Should().BeFalse(); EnableAlternates(view);
        fixture.Current().Runs.Should().OnlyContain(run => run.Formatting == Initial);
        fixture.Outer.Runs.Single().Formatting.Should().Be(Initial); view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    [InlineData(HeaderFooterSlotKind.FirstHeader)]
    [InlineData(HeaderFooterSlotKind.FirstFooter)]
    [InlineData(HeaderFooterSlotKind.EvenHeader)]
    [InlineData(HeaderFooterSlotKind.EvenFooter)]
    public Task AllSixEditableStorySlotsKeepTheirOwnFormattingOwner(HeaderFooterSlotKind slot) => Run(() =>
    {
        var doc = BaseDocument(); doc.Blocks.Add(Text("outer"));
        doc.Page.DifferentFirstPage = true; doc.Page.DifferentOddEvenPages = true;
        var paragraph = Text("target"); var story = HeaderFooter.FromOrderedBlocks(new Block[] { TableWith(paragraph) });
        HeaderFooterDialogPlanner.SetSlot(doc.FinalSectionHeadersFooters, slot, story);
        using var view = Layout(doc); view.GoToHeaderFooterSlot(slot); view.SelectAllText();
        view.HeaderFooterCaretInfo!.Value.Slot.Should().Be(slot); view.SelectedText.Should().Be("target");
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () =>
        { view.SetSelectionFontSize(20); EnableAlternates(view); }).Should().BeTrue();
        paragraph.Runs.Single().Formatting.FontSizePt.Should().Be(20); Alternates(paragraph.Runs.Single().Formatting).Should().BeTrue();
        ((Paragraph)doc.Blocks[0]).Runs.Single().Formatting.Should().Be(Initial);
        story.Paragraphs.Single().Should().BeSameAs(paragraph); story.EnsureValidStructure();
        view.Undo(); paragraph.Runs.Single().Formatting.Should().Be(Initial); view.CanUndo.Should().BeFalse();
        view.Redo(); Alternates(paragraph.Runs.Single().Formatting).Should().BeTrue();
    });

    [Fact]
    public Task MixedShapeRunsRemainRawAcrossSequentialPlanStepsOnTheSameShape() => Run(() =>
    {
        var doc = BaseDocument(); var body = Text("outer"); doc.Blocks.Add(body);
        var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF") { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
        var paragraph = new Paragraph();
        var formats = new[] { Initial with { KerningMinSizePt = null }, Initial with { KerningMinSizePt = 0 }, Initial with { KerningMinSizePt = 12 } };
        for (var index = 0; index < formats.Length; index++) paragraph.Runs.Add(new Run(new string((char)('a' + index), 2), formats[index]));
        shape.TextParagraphs.Add(paragraph); body.Runs.Add(new Run(shape.PlainText) { Shape = shape });
        using var view = Layout(doc); view.SelectFloating(0, 1); view.EnterSelectedShapeTextEditing().Should().BeTrue(); view.SelectAllText();
        var seed = view.GetSelectionFormatting().Run;
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () =>
        {
            view.SetSelectionFontSize(20);
            view.ApplyAdvancedFontFormatting(seed with { CharacterSpacingPt = 1 }, seed);
            EnableAlternates(view);
        }).Should().BeTrue();
        shape.TextParagraphs.Single().Runs.Select(run => run.Formatting).Should().Equal(formats.Select(format => format with
        { FontSizePt = 20, CharacterSpacingPt = 1, TextEffects = format.TextEffects.WithContextualAlternates(true) }));
        view.SelectedText.Should().Be("aabbcc"); view.Undo();
        shape.TextParagraphs.Single().Runs.Select(run => run.Formatting).Should().Equal(formats); view.CanUndo.Should().BeFalse();
        view.Redo(); shape.TextParagraphs.Single().Runs.Should().OnlyContain(run => Alternates(run.Formatting) == true);
    });

    [Fact]
    public Task ReplacedPreservedOnlyStoryRefusesInsteadOfFallingThroughToBody() => Run(() =>
    {
        using var fixture = Create("header", selection: false); var view = fixture.View;
        var source = new HeaderFooterOriginalSource("word/header1.xml", "opaque control", new[]
        { new PreservedPart("word/header1.xml", System.Text.Encoding.UTF8.GetBytes("<hdr/>"), "application/xml") });
        view.Document.Header = HeaderFooter.FromPreservedSource(source);
        view.InvalidateAfterExternalMutation();
        var called = false;
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => { called = true; EnableAlternates(view); }).Should().BeFalse();
        called.Should().BeFalse(); EnableAlternates(view);
        fixture.Outer.Runs.Single().Formatting.Should().Be(Initial); view.Document.Header!.Paragraphs.Should().BeEmpty();
        view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task FailedOrderedTypingRestoresOwnerPendingUntilTheSourceIsEditableAgain() => Run(() =>
    {
        using var fixture = Create("hf-nested", selection: false); var view = fixture.View;
        view.SetSelectionFontSize(20); EnableAlternates(view);
        var table = (Table)fixture.Story!.OrderedBlocks!.Single();
        view.Document.Blocks.Add(table); // Deliberately invalid shared graph, not an ordinary editing fixture.
        Action type = () => view.InsertText("X"); type.Should().Throw<HeaderFooterIntegrityException>();
        view.Document.Blocks.Remove(table);
        fixture.Current().PlainText.Should().Be("left target right"); view.CanUndo.Should().BeFalse();
        view.GetSelectionFormatting().Run.FontSizePt.Should().Be(20);
        view.InsertText("X"); var inserted = fixture.Current().Runs.Single(run => run.Text == "X");
        inserted.Formatting.FontSizePt.Should().Be(20); Alternates(inserted.Formatting).Should().BeTrue();
    });

    [Fact]
    public Task LockedOuterShapeAnchorCannotBeBypassedByItsEditableInnerText() => Run(() =>
    {
        using var fixture = Create("shape", selection: true); var view = fixture.View;
        fixture.Outer.BlockContentControl = new(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var called = false;
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => { called = true; EnableAlternates(view); }).Should().BeFalse();
        called.Should().BeFalse(); EnableAlternates(view);
        fixture.Current().Runs.Single().Formatting.Should().Be(Initial); view.CanUndo.Should().BeFalse();
    });

    private sealed class Fixture(DocumentView view, Paragraph outer, Func<Paragraph> current, HeaderFooter? story, int offset) : IDisposable
    {
        internal DocumentView View => view;
        internal Paragraph Outer => outer;
        internal Func<Paragraph> Current => current;
        internal HeaderFooter? Story => story;
        internal int Offset => offset;
        public void Dispose() => view.Dispose();
    }

    private static Fixture Create(string surface, bool selection, bool lockedHeader = false)
    {
        var doc = BaseDocument(); var outer = Text("outer sentinel"); doc.Blocks.Add(outer);
        var paragraph = new Paragraph(); paragraph.Runs.Add(new Run("left ", Initial));
        paragraph.Runs.Add(new Run("target", Initial) { HyperlinkUrl = "https://example.invalid/target", HyperlinkTooltip = "kept", StyleId = "UnresolvedRunStyle" });
        paragraph.Runs.Add(new Run(" right", Initial));
        if (lockedHeader)
            paragraph.BlockContentControl = new(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        HeaderFooter? story = null; Shape? shape = null; var flat = 0; var offset = 1;
        if (surface == "body") { doc.Blocks.Clear(); doc.Blocks.Add(paragraph); outer = paragraph; offset = 0; }
        else if (surface == "cell") doc.Blocks.Add(TableWith(paragraph));
        else if (surface == "shape")
        {
            shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF") { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
            paragraph.Runs.RemoveAt(2); paragraph.Runs.RemoveAt(0);
            shape.TextParagraphs.Add(paragraph); outer.Runs.Add(new Run(shape.PlainText) { Shape = shape }); offset = 6;
        }
        else
        {
            if (surface == "header") story = new HeaderFooter { Paragraphs = { paragraph } };
            else if (surface == "hf-cell") story = HeaderFooter.FromOrderedBlocks(new Block[] { TableWith(paragraph) });
            else
            {
                var table = TableWith(Text("before")); var cell = table.Rows[0].Cells[0];
                cell.NestedTables.Add(TableWith(paragraph)); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after"));
                story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); flat = 1;
            }
            doc.Header = story;
        }
        var view = Layout(doc);
        if (surface == "cell") view.PlaceCaretInCell(1, 0, 0, 0, offset);
        else if (surface == "shape") { view.SelectFloating(0, 1); view.EnterSelectedShapeTextEditing().Should().BeTrue(); }
        else if (surface != "body") view.PlaceCaretInHeaderFooter(false, flat, offset);
        if (selection)
        {
            if (surface == "shape")
            {
                view.SelectAllText();
            }
            else view.FindNext("target").Should().BeTrue();
        }
        return new(view, outer, () => shape is null ? paragraph : shape.TextParagraphs[0], story, offset);
    }

    private static Table TableWith(Paragraph paragraph)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); return table;
    }
    private static Paragraph Text(string value) => new() { Runs = { new Run(value, Initial) } };
    private static TextDocument BaseDocument() { var doc = DocumentEmbeddedFontTests.Document(); doc.Blocks.Clear(); return doc; }
    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); return view;
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
