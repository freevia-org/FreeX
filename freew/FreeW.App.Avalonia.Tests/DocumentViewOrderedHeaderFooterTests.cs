using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Ribbon;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewOrderedHeaderFooterTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    public static IEnumerable<object[]> Slots => Enum.GetValues<HeaderFooterSlotKind>().Select(slot => new object[] { slot });
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 12, ColorHex = "#7632A4" };

    [Theory]
    [MemberData(nameof(Slots))]
    public Task MixedCanonicalRootsPaintAndExportEachTableAndNestedCellInSourceOrder(HeaderFooterSlotKind slot) => OnUi(() =>
    {
        var story = Mixed(); var roots = story.OrderedBlocks!.ToArray(); var aliases = story.Paragraphs.ToArray(); var (view, _) = View(story, slot);
        view.HeaderFooterCaretInfo.Should().BeNull();
        var items = view.HeaderFooterItemsFull; var expected = new[] { "lead", "before", "nested", "after", "second", "tail" };
        items.Select(item => item.Text).Should().Equal(expected);
        for (var index = 1; index < items.Count; index++) items[index].Y.Should().BeGreaterThan(items[index - 1].Y);
        items[2].X.Should().BeGreaterThan(items[1].X, "the nested table uses its actual parent-cell geometry");
        var colors = new[] { Color.Parse("#943634"), Color.Parse("#26734D"), Color.Parse("#3264AA") };
        var paint = Paint(view).ToArray();
        foreach (var color in colors) paint.Where(item => item.Drawing is GeometryDrawing g && g.Brush is ISolidColorBrush b && b.Color == color).Should().NotBeEmpty();
        var pdf = view.BuildPdfContent(); var ops = Flatten(pdf.Pages.SelectMany(page => page.Ops)).ToArray();
        foreach (var color in new[] { new PdfColor(148, 54, 52), new PdfColor(38, 115, 77), new PdfColor(50, 100, 170) }) ops.OfType<PdfFillRect>().Should().Contain(fill => fill.Color == color);
        foreach (var text in expected) ops.OfType<PdfText>().Should().Contain(item => item.Text == text);
        using var saved = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, saved).Backend.Should().Be(PdfExportBackend.Skia); saved.Length.Should().BeGreaterThan(100);
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(aliases); view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SoleTableWithAuthoredTrailingBlankHasItsOwnCaretWithoutSyntheticRuns(bool footer) => OnUi(() =>
    {
        var table = TableWithText("cell", "#943634"); var blank = new Paragraph { MarkFormatting = Format with { FontSizePt = 27 } };
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { table, blank }); var (view, _) = View(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
        view.PlaceCaretInHeaderFooter(footer, 1, 0); var blankCaret = view.HfCaretRectForTest; blankCaret.Should().NotBeNull();
        view.PlaceCaretInHeaderFooter(footer, 0, 0); var cellCaret = view.HfCaretRectForTest!.Value;
        blankCaret!.Value.Y.Should().BeGreaterThan(cellCaret.Y); blankCaret.Value.Height.Should().BeGreaterThan(cellCaret.Height); blank.Runs.Should().BeEmpty(); story.OrderedBlocks!.Last().Should().BeSameAs(blank); view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [MemberData(nameof(Slots))]
    public Task NestedCellHitTypesIntoTheOriginalOwnerAndUndoesWithoutReplacingIt(HeaderFooterSlotKind slot) => OnUi(() =>
    {
        var outer = TableWithText("before", "#943634"); var cell = outer.Rows[0].Cells[0]; var nested = TableWithText("nested", "#3264AA"); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after"));
        var paragraph = nested.Rows[0].Cells[0].Paragraphs[0]; paragraph.Runs[0].HyperlinkAnchor = "Target"; paragraph.BookmarkNames.Add("Source"); var run = paragraph.Runs[0];
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { outer }); var aliases = story.Paragraphs.ToArray(); var (view, _) = View(story, slot);
        var item = view.HeaderFooterItemsFull.Should().ContainSingle(item => item.Text == "nested").Which;
        view.HitTestHeaderFooterForTest(new Point(item.X + 1, item.Y + 3)).Should().BeTrue(); view.HeaderFooterCaretInfo!.Value.ParaIdx.Should().Be(1);
        view.InsertText("X"); paragraph.PlainText.Should().Contain("X"); cell.Paragraphs[0].PlainText.Should().Be("before"); story.Paragraphs.Should().Equal(aliases); story.EnsureValidStructure();
        view.Undo(); paragraph.Runs.Should().Equal(run); paragraph.BookmarkNames.Should().Equal("Source"); paragraph.Runs[0].HyperlinkAnchor.Should().Be("Target"); view.Redo(); paragraph.PlainText.Should().Contain("X"); story.EnsureValidStructure();
    });

    [Theory]
    [MemberData(nameof(Slots))]
    public Task CrossOwnerSelectionDeleteUsesOneCanonicalBatchAndPreservesEmptyRoots(HeaderFooterSlotKind slot) => OnUi(() =>
    {
        var story = Mixed(); var roots = story.OrderedBlocks!.ToArray(); var aliases = story.Paragraphs.ToArray(); story.Paragraphs[0].BookmarkNames.Add("Lead"); var (view, _) = View(story, slot);
        view.EditHeaderFooterSlot(slot); view.SimulateKeyForTest(Key.Right); view.SimulateKeyForTest(Key.End, control: true, shift: true); view.SelectedText.Should().Contain("nested");
        view.DeleteForwardForTest(); story.EnsureValidStructure(); story.Paragraphs[0].PlainText.Should().Be("l"); story.OrderedBlocks!.OfType<Table>().Should().Equal(roots.OfType<Table>()); story.OrderedBlocks.Should().Contain(roots[2]);
        story.Paragraphs.Should().NotContain(paragraph => paragraph.PlainText.Contains("nested")); view.Undo(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(aliases); view.CanUndo.Should().BeFalse(); view.Redo(); story.EnsureValidStructure();
    });

    [Theory]
    [MemberData(nameof(Slots))]
    public Task ZeroRootsOpenAndCancelStayEmptyThenTypingIsOneUndoableMaterialization(HeaderFooterSlotKind slot) => OnUi(() =>
    {
        var original = HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()); var (view, doc) = View(original, slot); view.EditHeaderFooterSlot(slot);
        original.EnsureValidStructure(); original.OrderedBlocks.Should().BeEmpty(); original.Paragraphs.Should().BeEmpty(); view.CanUndo.Should().BeFalse(); view.ExitHeaderFooterCaret();
        view.EditHeaderFooterSlot(slot); view.InsertText("X"); var current = HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot)!; current.EnsureValidStructure(); current.HasOrderedBlocks.Should().BeTrue(); current.Paragraphs.Single().PlainText.Should().Be("X");
        view.Undo(); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot).Should().BeSameAs(original); original.OrderedBlocks.Should().BeEmpty(); view.CanUndo.Should().BeFalse(); view.Redo(); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot)!.EnsureValidStructure();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EnterInNestedRichParagraphPreservesCanonicalWrapperAndBookmarkOwners(bool footer) => OnUi(() =>
    {
        var wrapper = new BlockContentControl(BlockContentControlKind.RichText, Tag: "Source"); var custom = new BlockCustomXml("urn:source", "item");
        var outer = TableWithText("before", "#943634"); var nested = TableWithText("ABCD", "#3264AA"); var paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
        paragraph.StyleId = "HeaderStyle"; paragraph.MarkFormatting = Format with { Italic = true }; paragraph.BlockContentControl = footer ? null : wrapper; paragraph.BlockCustomXml = footer ? custom : null; paragraph.BookmarkNames.Add("Legacy");
        paragraph.Runs.Clear(); paragraph.Runs.AddRange(new[] { new Run("A", Format), new Run("BC", Format), new Run("D", Format) });
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("Pair", BookmarkBoundaryKind.Start, 1, "Range")); paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("Pair", BookmarkBoundaryKind.End, 2, "Range"));
        outer.Rows[0].Cells[0].NestedTables.Add(nested); outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); outer.Rows[0].Cells[0].Paragraphs.Add(Text("after"));
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { outer }); var aliases = story.Paragraphs.ToArray(); var (view, _) = View(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
        view.PlaceCaretInHeaderFooter(footer, 1, 2); view.InsertParagraphBreakForTest(); story.EnsureValidStructure(); var split = nested.Rows[0].Cells[0].Paragraphs;
        split.Select(p => p.PlainText).Should().Equal("AB", "CD"); split.Should().AllSatisfy(p => { p.BlockContentControl.Should().BeSameAs(paragraph.BlockContentControl); p.BlockCustomXml.Should().BeSameAs(paragraph.BlockCustomXml); p.StyleId.Should().Be("HeaderStyle"); p.MarkFormatting.Should().Be(paragraph.MarkFormatting); });
        split[0].BookmarkBoundaries.Should().ContainSingle(b => b.Kind == BookmarkBoundaryKind.Start); split[1].BookmarkBoundaries.Should().ContainSingle(b => b.Kind == BookmarkBoundaryKind.End);
        view.Undo(); story.Paragraphs.Should().Equal(aliases); nested.Rows[0].Cells[0].Paragraphs.Should().Equal(paragraph); view.Redo(); story.EnsureValidStructure();
    });

    [Fact]
    public Task CaretFollowsItsSourceThroughSameOwnerSiblingReorder() => OnUi(() =>
    {
        var first = Text("first"); var second = Text("second"); var story = HeaderFooter.FromOrderedBlocks(new Block[] { first, second }); var (view, _) = View(story, HeaderFooterSlotKind.Header);
        view.PlaceCaretInHeaderFooter(false, 1, 1); story.PrepareSplice(story.RootRange(0, 2), new Block[] { second, first }).Apply(); view.InsertText("X");
        second.PlainText.Should().Be("sXecond"); first.PlainText.Should().Be("first"); view.HeaderFooterCaretInfo!.Value.ParaIdx.Should().Be(0); story.EnsureValidStructure();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RewrappedSourceCannotBeEditedThroughItsOldCaret(bool custom) => OnUi(() =>
    {
        var p = Text("source"); if (custom) p.BlockCustomXml = new("item", "urn:source"); else p.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "group");
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { p }); var (view, _) = View(story, HeaderFooterSlotKind.Header); view.PlaceCaretInHeaderFooter(false, 0, 1);
        story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply(); if (custom) p.BlockCustomXml = new("item", "urn:source"); else p.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "group"); story.PrepareSplice(story.RootRange(0, 0), new Block[] { p }).Apply();
        Action type = () => view.InsertText("X"); type.Should().Throw<HeaderFooterIntegrityException>(); p.PlainText.Should().Be("source"); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task ReplacingTheSlotCannotRetargetAnExistingSourceCaret() => OnUi(() =>
    {
        var original = HeaderFooter.FromOrderedBlocks(new Block[] { Text("old") }); var (view, doc) = View(original, HeaderFooterSlotKind.Header); view.PlaceCaretInHeaderFooter(false, 0, 1); var replacement = HeaderFooter.FromOrderedBlocks(new Block[] { Text("new") }); doc.Header = replacement;
        Action type = () => view.InsertText("X"); type.Should().Throw<HeaderFooterIntegrityException>(); replacement.PlainText.Should().Be("new"); original.PlainText.Should().Be("old"); view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SharedTableRunTypingIsRejectedBeforeAnySourceRunsChange(bool body) => OnUi(() =>
    {
        var table = TableWithText("source", "#943634"); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var (view, doc) = View(story, HeaderFooterSlotKind.Header); view.PlaceCaretInHeaderFooter(false, 0, 1); var run = story.Paragraphs[0].Runs[0];
        if (body) doc.Blocks.Add(table); else doc.Footer = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        Action type = () => view.InsertText("X"); type.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("CrossStoryOwnership"); story.Paragraphs[0].Runs.Should().Equal(run); run.Text.Should().Be("source"); view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RunHistoryRefusesLaterSharedAttachmentWithoutMovingTheSourceCaret(bool redo) => OnUi(() =>
    {
        var table = TableWithText("source", "#943634"); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var (view, doc) = View(story, HeaderFooterSlotKind.Header); view.PlaceCaretInHeaderFooter(false, 0, 1); view.InsertText("X"); if (redo) view.Undo();
        var before = story.Paragraphs[0].Runs.ToArray(); var caret = view.HeaderFooterCaretInfo; var text = story.PlainText; doc.Footer = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        var error = Record.Exception(() => { if (redo) view.Redo(); else view.Undo(); }); story.Paragraphs[0].Runs.Should().Equal(before); story.PlainText.Should().Be(text); view.HeaderFooterCaretInfo.Should().Be(caret); error.Should().BeOfType<HeaderFooterIntegrityException>().Which.Reason.Should().Be("CrossStoryOwnership");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NestedExactRowClipsOriginalChildSurfaceRatherThanChangingItsGeometry(bool footer) => OnUi(() =>
    {
        var outer = TableWithText("after", "#943634"); outer.Rows[0].HeightRule = TableRowHeightRule.Exact; outer.Rows[0].HeightPt = 20;
        var nested = TableWithText("nested", "#3264AA"); nested.Rows[0].HeightRule = TableRowHeightRule.Exact; nested.Rows[0].HeightPt = 60; outer.Rows[0].Cells[0].NestedTables.Add(nested); outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { outer }); var (view, _) = View(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
        var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray(); var fill = Flatten(ops).OfType<PdfFillRect>().Should().ContainSingle(op => op.Color == new PdfColor(50, 100, 170)).Which; fill.Height.Should().BeApproximately(60, 0.01);
        ops.OfType<PdfClipGroup>().Should().Contain(group => group.Height <= 20.01 && group.Ops.OfType<PdfFillRect>().Any(op => op.Color == new PdfColor(50, 100, 170))); nested.Rows[0].HeightPt.Should().Be(60); story.EnsureValidStructure();
    });

    [Fact]
    public Task LegacyCustomFlatOrderStillHitsItsActualTableCell() => OnUi(() =>
    {
        var table = Table.Create(1, 2); var left = table.Rows[0].Cells[0].Paragraphs[0]; left.Runs.Add(new Run("left", Format)); var right = table.Rows[0].Cells[1].Paragraphs[0]; right.Runs.Add(new Run("right", Format)); var story = new HeaderFooter { Table = table }; story.Paragraphs.AddRange(new[] { right, left });
        var (view, _) = View(story, HeaderFooterSlotKind.Header); var item = view.HeaderFooterItemsFull.Single(item => item.Text == "left"); view.HitTestHeaderFooterForTest(new Point(item.X + 1, item.Y + 3)).Should().BeTrue(); view.HeaderFooterCaretInfo!.Value.ParaIdx.Should().Be(1); view.InsertText("X"); left.PlainText.Should().Contain("X"); right.PlainText.Should().Be("right"); story.Paragraphs.Should().Equal(right, left); view.Undo(); left.PlainText.Should().Be("left"); story.HasOrderedBlocks.Should().BeFalse();
    });

    [Theory]
    [MemberData(nameof(Slots))]
    public Task LinkedOrderedContentEditsItsEarlierOwnerThenExplicitUnlinkClonesIndependently(HeaderFooterSlotKind slot) => OnUi(() =>
    {
        var story = Mixed(); var roots = story.OrderedBlocks!.ToArray(); var doc = TextDocument.CreateEmpty(); doc.Blocks.Clear(); doc.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) }); doc.Blocks.Add(new Paragraph("second"));
        foreach (var section in doc.Sections) { section.Page.DifferentFirstPage = true; section.Page.DifferentOddEvenPages = true; } HeaderFooterDialogPlanner.SetSlot(doc.Sections[0].HeadersFooters, slot, story);
        var view = new DocumentView(); view.LoadDocument(doc); view.MoveCaretToBlockForTest(1, 0); view.EditHeaderFooterSlot(slot); view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious.Should().BeTrue(); view.InsertText("X"); story.Paragraphs[0].PlainText.Should().Be("Xlead"); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot).Should().BeNull(); view.Undo(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs[0].PlainText.Should().Be("lead");
        view.ToggleHeaderFooterLinkToPrevious(); var own = HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot)!; own.Should().NotBeSameAs(story); own.HasOrderedBlocks.Should().BeTrue(); own.OrderedBlocks.Should().HaveCount(roots.Length); own.EnsureValidStructure(); view.InsertText("Y"); story.Paragraphs[0].PlainText.Should().Be("lead"); view.Undo(); view.Undo(); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot).Should().BeNull(); story.OrderedBlocks.Should().Equal(roots);
    });

    [Fact]
    public Task SameOrderedStoryAcrossSlotsKeepsNormalGestureHistoryAndCaret() => OnUi(() =>
    {
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { Text("source") }); var (view, doc) = View(story, HeaderFooterSlotKind.Header); view.PlaceCaretInHeaderFooter(false, 0, 1); view.InsertText("X"); doc.Footer = story;
        view.Undo(); story.PlainText.Should().Be("source"); view.HeaderFooterCaretInfo!.Value.Offset.Should().Be(1); view.Redo(); story.PlainText.Should().Be("sXource"); view.HeaderFooterCaretInfo!.Value.Offset.Should().Be(2); doc.Header.Should().BeSameAs(doc.Footer); story.EnsureValidStructure();
    });

    [Theory]
    [InlineData(false, "type")]
    [InlineData(false, "enter")]
    [InlineData(false, "delete")]
    [InlineData(true, "type")]
    [InlineData(true, "enter")]
    [InlineData(true, "delete")]
    public Task AncestorTableContentLocksRefuseEditsThroughTheActualNestedOwnerPath(bool nestedOwner, string edit) => OnUi(() =>
    {
        var outer = TableWithText("before", "#943634"); var nested = TableWithText("nested", "#3264AA"); var cell = outer.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after"));
        (nestedOwner ? nested : outer).BlockContentControl = new(BlockContentControlKind.RichText, Tag: "Locked", LockMode: ContentControlLockMode.ContentLocked);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { Text("lead"), outer, Text("tail") }); var aliases = story.Paragraphs.ToArray(); var index = nestedOwner ? 2 : 1; var paragraph = aliases[index]; var text = paragraph.PlainText; var (view, _) = View(story, HeaderFooterSlotKind.Header); view.PlaceCaretInHeaderFooter(false, index, 1);
        if (edit == "delete") { view.SimulateKeyForTest(Key.Right, shift: true); view.SimulateKeyForTest(Key.Right, shift: true); } var caret = view.HeaderFooterCaretInfo;
        if (edit == "type") view.InsertText("X"); else if (edit == "enter") view.InsertParagraphBreakForTest(); else view.DeleteForwardForTest();
        story.Paragraphs.Should().Equal(aliases); paragraph.PlainText.Should().Be(text); view.HeaderFooterCaretInfo.Should().Be(caret); view.CanUndo.Should().BeFalse(); story.EnsureValidStructure();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AncestorControlOnlyLockKeepsExistingEditableContentPolicy(bool nestedOwner) => OnUi(() =>
    {
        var outer = TableWithText("before", "#943634"); var nested = TableWithText("nested", "#3264AA"); var cell = outer.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after")); (nestedOwner ? nested : outer).BlockContentControl = new(BlockContentControlKind.RichText, Tag: "Locked", LockMode: ContentControlLockMode.ControlLocked);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { outer }); var (view, _) = View(story, HeaderFooterSlotKind.Header); var index = nestedOwner ? 1 : 0; var paragraph = story.Paragraphs[index]; var text = paragraph.PlainText; view.PlaceCaretInHeaderFooter(false, index, 1); view.InsertText("X"); paragraph.PlainText.Should().Contain("X"); view.Undo(); paragraph.PlainText.Should().Be(text); story.EnsureValidStructure();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OrderedFormattedFindRefusesLockedAncestorContent(bool nestedOwner) => OnUi(() =>
    {
        var outer = TableWithText("before", "#943634"); var nested = TableWithText("see cat here", "#3264AA"); var cell = outer.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after")); (nestedOwner ? nested : outer).BlockContentControl = new(BlockContentControlKind.RichText, Tag: "Locked", LockMode: ContentControlLockMode.ContentLocked);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { Text("lead"), outer, Text("tail") }); var aliases = story.Paragraphs.ToArray(); var (view, _) = View(story, HeaderFooterSlotKind.Header); view.FindNext("cat").Should().BeTrue(); view.ReplaceNext(new FindReplaceReplaceRequest("cat", "tiger", new FindReplaceSearchOptions(), ReplaceFormat: new FindFormat { Bold = true }));
        story.Paragraphs.Should().Equal(aliases); aliases[2].PlainText.Should().Be("see cat here"); aliases[2].Runs.Should().OnlyContain(run => !run.Formatting.Bold); view.CanUndo.Should().BeFalse(); story.EnsureValidStructure();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OrderedFormattedFindRefusesSharedTableBeforeWriting(bool body) => OnUi(() =>
    {
        var table = TableWithText("see cat here", "#943634"); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var p = story.Paragraphs[0]; var (view, doc) = View(story, HeaderFooterSlotKind.Header); view.FindNext("cat").Should().BeTrue(); var before = p.Runs.ToArray();
        if (body) doc.Blocks.Add(table); else doc.Footer = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        var error = Record.Exception(() => view.ReplaceNext(new FindReplaceReplaceRequest("cat", "tiger", new FindReplaceSearchOptions(), ReplaceFormat: new FindFormat { Bold = true })));
        p.Runs.Should().Equal(before); p.PlainText.Should().Be("see cat here"); view.CanUndo.Should().BeFalse(); error.Should().BeOfType<HeaderFooterIntegrityException>().Which.Reason.Should().Be("CrossStoryOwnership");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OrderedFormattedFindKeepsEditableNestedSourceAliasesAndMetadata(bool footer) => OnUi(() =>
    {
        var outer = TableWithText("before", "#943634"); var nested = TableWithText("see cat here", "#3264AA"); var cell = outer.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after")); outer.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "Editable", LockMode: ContentControlLockMode.ControlLocked);
        var p = nested.Rows[0].Cells[0].Paragraphs[0]; p.BookmarkNames.Add("Source"); p.Runs.Add(Run.ComplexFieldRun(" DATE ", string.Empty)); var story = HeaderFooter.FromOrderedBlocks(new Block[] { Text("lead"), outer, Text("tail") }); var roots = story.OrderedBlocks!.ToArray(); var aliases = story.Paragraphs.ToArray(); var (view, _) = View(story, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
        view.FindNext("cat").Should().BeTrue(); view.ReplaceNext(new FindReplaceReplaceRequest("cat", "tiger", new FindReplaceSearchOptions(), ReplaceFormat: new FindFormat { Bold = true })); p.PlainText.Should().Be("see tiger here"); p.Runs.Should().Contain(run => run.Text == "tiger" && run.Formatting.Bold); p.Runs.Should().ContainSingle(run => run.ComplexField != null); p.BookmarkNames.Should().Equal("Source"); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(aliases); story.EnsureValidStructure(); view.Undo(); p.PlainText.Should().Be("see cat here"); story.Paragraphs.Should().Equal(aliases);
    });

    [Fact]
    public Task OrderedFormatOnlyFindKeepsControlOnlyLockedInlineContentEditable() => OnUi(() =>
    {
        var p = new Paragraph(); var run = Run.PlainTextControl("cat", tag: "Source"); run.Control = run.Control! with { LockMode = ContentControlLockMode.ControlLocked }; p.Runs.Add(run); var story = HeaderFooter.FromOrderedBlocks(new Block[] { p }); var (view, _) = View(story, HeaderFooterSlotKind.Header);
        view.FindNext("cat").Should().BeTrue(); view.ReplaceNext(new FindReplaceReplaceRequest("cat", string.Empty, new FindReplaceSearchOptions(), ReplaceFormat: new FindFormat { Bold = true })); p.PlainText.Should().Be("cat"); p.Runs.Should().Contain(r => r.Formatting.Bold && ReferenceEquals(r.Control, run.Control)); story.EnsureValidStructure();
    });

    private static HeaderFooter Mixed()
    {
        var outer = TableWithText("before", "#943634"); var cell = outer.Rows[0].Cells[0]; var nested = TableWithText("nested", "#3264AA"); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); cell.Paragraphs.Add(Text("after"));
        return HeaderFooter.FromOrderedBlocks(new Block[] { Text("lead"), outer, new Paragraph { MarkFormatting = Format with { FontSizePt = 24 } }, TableWithText("second", "#26734D"), Text("tail") });
    }
    private static Paragraph Text(string text) { var p = new Paragraph(); p.Runs.Add(new Run(text, Format)); return p; }
    private static Table TableWithText(string text, string fill)
    { var table = Table.Create(1, 1); table.DefaultCellMargins = new(3, 6, 3, 6); var cell = table.Rows[0].Cells[0]; cell.ShadingColorHex = fill; cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text(text)); return table; }
    private static (DocumentView View, TextDocument Document) View(HeaderFooter story, HeaderFooterSlotKind slot)
    {
        var doc = TextDocument.CreateEmpty(); doc.Page.WidthPt = 360; doc.Page.HeightPt = 600; doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 180; doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36; doc.Page.HeaderDistancePt = doc.Page.FooterDistancePt = 18;
        doc.Page.DifferentFirstPage = slot is HeaderFooterSlotKind.FirstHeader or HeaderFooterSlotKind.FirstFooter; doc.Page.DifferentOddEvenPages = slot is HeaderFooterSlotKind.EvenHeader or HeaderFooterSlotKind.EvenFooter;
        if (doc.Page.DifferentOddEvenPages) { doc.Blocks.Clear(); var p = new Paragraph(); p.Runs.Add(Run.PageBreak()); doc.Blocks.Add(p); doc.Blocks.Add(new Paragraph()); }
        HeaderFooterDialogPlanner.SetSlot(doc.FinalSectionHeadersFooters, slot, story); var view = new DocumentView(); view.LoadDocument(doc); view.Measure(new Size(816, 4000)); view.Arrange(new Rect(0, 0, 816, 4000)); return (view, doc);
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    { foreach (var op in ops) { if (op is PdfClipGroup clip) foreach (var child in Flatten(clip.Ops)) yield return child; else if (op is PdfOpacityGroup opacity) foreach (var child in Flatten(opacity.Ops)) yield return child; else yield return op; } }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Paint(DocumentView view)
    { var group = new DrawingGroup(); using (var c = group.Open()) view.Render(c); return FlattenDrawing(group, Matrix.Identity).ToArray(); }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> FlattenDrawing(DrawingGroup group, Matrix parent)
    { var transform = (group.Transform?.Value ?? Matrix.Identity) * parent; foreach (var child in group.Children) if (child is DrawingGroup nested) foreach (var item in FlattenDrawing(nested, transform)) yield return item; else yield return (child, transform); }
    private static Task OnUi(Action action) => Session.Dispatch(action, CancellationToken.None);
}
