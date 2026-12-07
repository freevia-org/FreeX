using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NativeHeaderFooterRevisionNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task OrderedHeaderCellPathUsesTheExactPhysicalLeafAndRenderedParagraph(bool nested, bool readOnly) => Run(() =>
    {
        var fixture = Create(footer: false, sharedStore: false);
        var leaf = Table.Create(1, 2); leaf.AutoFit = AutoFitMode.Fixed; leaf.PreferredWidthPt = 280;
        leaf.ColumnWidthsPt.Clear(); leaf.ColumnWidthsPt.AddRange([70, 70, 140]); leaf.Rows[0].Cells[0].GridSpan = 2;
        leaf.Rows[0].Cells[0].Paragraphs.Clear(); leaf.Rows[0].Cells[0].Paragraphs.Add(Text("CELL_DECOY"));
        leaf.Rows[0].Cells[1].Paragraphs.Clear(); leaf.Rows[0].Cells[1].Paragraphs.Add(Text("CELL_FIRST"));
        leaf.Rows[0].Cells[1].Paragraphs.Add(fixture.Target);
        var root = leaf;
        if (nested)
        {
            root = Table.Create(1, 1); root.AutoFit = AutoFitMode.Fixed; root.PreferredWidthPt = 300;
            root.ColumnWidthsPt.Clear(); root.ColumnWidthsPt.Add(300);
            var cell = root.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text("OUTER_FINAL"));
            cell.NestedTables.Add(leaf); cell.NestedTableParagraphOffsets.Add(0);
        }
        var story = HeaderFooter.FromOrderedBlocks([Text("HF_LEAD"), root, Text("HF_TAIL")]);
        fixture.Section.HeadersFooters.Header = story;
        story.EnsureValidStructure(); HeaderFooter.ValidateOrderedDocumentOwnership(fixture.Document);
        if (readOnly) fixture.Document.Protection = new(ProtectionMode.ReadOnly);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var editor = new DocumentView(); editor.AttachDocument(open);
        InWindow(editor, window =>
        {
            editor.PageCount.Should().BeGreaterThanOrEqualTo(2);
            var entry = editor.Revisions.Should().ContainSingle(item => item.Target == RevisionEntryTarget.ParagraphProperties).Which;
            entry.Paragraph.Should().BeSameAs(fixture.Target);
            var packet = RevisionList.ResolveNavigationTarget(fixture.Document, entry);
            packet.Should().NotBeNull(); packet!.IsCurrent(fixture.Document).Should().BeTrue();
            packet.HeaderFooter!.Story.Should().BeSameAs(story); packet.HeaderFooter.Section.Should().BeSameAs(fixture.Section);
            packet.TablePath.Should().HaveCount(nested ? 2 : 1);
            packet.TablePath[^1].Table.Should().BeSameAs(leaf);
            packet.TablePath[^1].CellIndex.Should().Be(1); packet.TablePath[^1].LogicalColumn.Should().Be(2);
            packet.ParagraphIndex.Should().Be(1); packet.HeaderFooter.DisplayParagraphIndex.Should().BeGreaterThan(1);
            story.Paragraphs[packet.HeaderFooter.DisplayParagraphIndex].Should().BeSameAs(fixture.Target);
            editor.FindNext("FINAL_AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
            var awayTop = editor.CaretTop; var before = Snapshot(fixture.Document); var checkpoint = open.GetCommittedState();
            var sourceParagraphs = story.Paragraphs.ToArray(); var sourceCells = leaf.Rows[0].Cells.ToArray();
            var sourceRuns = fixture.Target.Runs.ToArray(); var revision = fixture.Target.ParagraphFormatRevision;
            var changed = 0; editor.DocumentChanged += OnChanged;
            try
            {
                editor.NavigateToRevision(entry); Layout(window);
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
                editor.HeaderFooterCaretInfo.Should().NotBeNull();
                var caret = editor.HeaderFooterCaretInfo!.Value;
                caret.SectionIndex.Should().Be(0); caret.Slot.Should().Be(HeaderFooterSlotKind.Header);
                caret.ParaIdx.Should().Be(packet.HeaderFooter.DisplayParagraphIndex); caret.Offset.Should().Be(0);
                editor.CellCaretInfo.Should().BeNull("an HF cell must not be a fabricated BODY cell caret");
                editor.SelectedText.Should().BeEmpty(); editor.CaretLeft.Should().BeGreaterThan(0);
                editor.CaretTop.Should().BeGreaterThan(0).And.BeLessThan(awayTop);
                Press(editor, Key.Right, KeyModifiers.Shift); Layout(window);
                editor.SelectedText.Should().Be("H");
                editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(fixture.Target);
                Snapshot(fixture.Document).Should().Be(before); story.Paragraphs.Should().Equal(sourceParagraphs);
                leaf.Rows[0].Cells.Should().Equal(sourceCells); fixture.Target.Runs.Should().Equal(sourceRuns);
                fixture.Target.ParagraphFormatRevision.Should().BeSameAs(revision);
                fixture.Section.HeadersFooters.Header.Should().BeSameAs(story);
                open.GetCommittedState().Should().Be(checkpoint); changed.Should().Be(0);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            }
            finally { editor.DocumentChanged -= OnChanged; }
            void OnChanged() => changed++;
        });
    });

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public Task AuthoredNonfinalAttachmentHasItsOwnRenderedCaretAndCanonicalSelection(bool footer, bool sharedStore, bool readOnly) => Run(() =>
    {
        var fixture = Create(footer, sharedStore);
        if (readOnly) fixture.Document.Protection = new(ProtectionMode.ReadOnly);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var editor = new DocumentView(); editor.AttachDocument(open);
        InWindow(editor, window =>
        {
            editor.PageCount.Should().BeGreaterThanOrEqualTo(2, "the authored nonfinal attachment must have a real first-page band");
            var entry = editor.Revisions.Should().ContainSingle(item => item.Target == RevisionEntryTarget.ParagraphProperties).Which;
            entry.Paragraph.Should().BeSameAs(fixture.Target);
            var packet = RevisionList.ResolveNavigationTarget(fixture.Document, entry);
            packet.Should().NotBeNull(); packet!.IsCurrent(fixture.Document).Should().BeTrue();
            packet.HeaderFooter.Should().NotBeNull();
            packet.HeaderFooter!.SectionIndex.Should().Be(0);
            packet.HeaderFooter.Section.Should().BeSameAs(fixture.Section);
            packet.HeaderFooter.Store.Should().BeSameAs(fixture.Section.HeadersFooters);
            packet.HeaderFooter.Story.Should().BeSameAs(fixture.Story);
            packet.HeaderFooter.DisplayParagraphIndex.Should().Be(1);
            packet.HeaderFooter.Slot.Should().Be(footer ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header);
            fixture.Story.IsReadOnly.Should().BeFalse("document protection is distinct from an opaque source-preserved header part");
            if (sharedStore) fixture.Section.HeadersFooters.Should().BeSameAs(fixture.Document.FinalSectionHeadersFooters);

            editor.FindNext("FINAL_AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
            var awayTop = editor.CaretTop; var before = Snapshot(fixture.Document); var checkpoint = open.GetCommittedState();
            var blocks = fixture.Document.Blocks.ToArray(); var runs = fixture.Target.Runs.ToArray();
            var revision = fixture.Target.ParagraphFormatRevision; var changed = 0;
            editor.DocumentChanged += OnChanged;
            try
            {
                editor.NavigateToRevision(entry); Layout(window);
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
                editor.HeaderFooterCaretInfo.Should().NotBeNull();
                var caret = editor.HeaderFooterCaretInfo!.Value;
                caret.SectionIndex.Should().Be(0, "a shared final store must not retarget the original authored section");
                caret.Slot.Should().Be(footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header);
                caret.IsFooter.Should().Be(footer); caret.ParaIdx.Should().Be(1); caret.Offset.Should().Be(0);
                editor.CellCaretInfo.Should().BeNull(); editor.ShapeTextCaretInfo.Should().BeNull();
                editor.SelectedText.Should().BeEmpty();
                editor.CaretLeft.Should().BeGreaterThan(0); editor.CaretTop.Should().BeGreaterThan(0).And.BeLessThan(awayTop,
                    "the native caret must render on the nonfinal first-page band rather than the final body's fallback caret");
                Press(editor, Key.Right, KeyModifiers.Shift); Layout(window);
                editor.SelectedText.Should().Be("H");
                editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(fixture.Target);
                Snapshot(fixture.Document).Should().Be(before); fixture.Document.Blocks.Should().Equal(blocks);
                fixture.Target.Runs.Should().Equal(runs); fixture.Target.ParagraphFormatRevision.Should().BeSameAs(revision);
                ((Paragraph)fixture.Document.Blocks[0]).SectionBreak.Should().BeSameAs(fixture.Section);
                HeaderFooterDialogPlanner.GetSlot(fixture.Section.HeadersFooters, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header)
                    .Should().BeSameAs(fixture.Story);
                open.GetCommittedState().Should().Be(checkpoint); changed.Should().Be(0);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            }
            finally { editor.DocumentChanged -= OnChanged; }
            void OnChanged() => changed++;
        });
    });

    [Theory]
    [InlineData("section")]
    [InlineData("store")]
    [InlineData("story")]
    [InlineData("attachment")]
    [InlineData("rebind")]
    public Task StaleAuthoredAttachmentCannotNavigateIntoTheCurrentNativeSource(string change) => Run(() =>
    {
        var fixture = Create(footer: false, sharedStore: true);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var other = new OpenDocumentEditingSession(OtherDocument());
        using var editor = new DocumentView(); editor.AttachDocument(open);
        InWindow(editor, window =>
        {
            var entry = editor.Revisions.Should().ContainSingle(item => item.Target == RevisionEntryTarget.ParagraphProperties).Which;
            var packet = RevisionList.ResolveNavigationTarget(fixture.Document, entry);
            packet.Should().NotBeNull(); packet!.HeaderFooter!.Section.Should().BeSameAs(fixture.Section);
            editor.FindNext("FINAL_AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
            switch (change)
            {
                case "section":
                    ((Paragraph)fixture.Document.Blocks[0]).SectionBreak = new Section(fixture.Section.Page, fixture.Section.BreakKind)
                        { HeadersFooters = fixture.Section.HeadersFooters };
                    break;
                case "store": fixture.Section.HeadersFooters = new SectionHeadersFooters { Header = fixture.Story }; break;
                case "story":
                    fixture.Section.HeadersFooters.Header = HeaderFooter.FromOrderedBlocks(fixture.Story.OrderedBlocks!.ToArray());
                    break;
                case "attachment": fixture.Document.FinalSectionHeadersFooters.EvenHeader = fixture.Story; break;
                case "rebind":
                    editor.AttachDocument(other);
                    editor.FindNext("FINAL_AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
                    break;
            }
            var document = editor.Document; var currentSession = change == "rebind" ? other : open;
            var before = Snapshot(fixture.Document); var currentBefore = Snapshot(document);
            var checkpoint = currentSession.GetCommittedState(); var originalCheckpoint = open.GetCommittedState();
            var caret = (editor.CaretLeft, editor.CaretTop); var focus = window.FocusManager!.GetFocusedElement();
            var currentSection = ((Paragraph)fixture.Document.Blocks[0]).SectionBreak;
            var store = currentSection!.HeadersFooters; var finalStore = fixture.Document.FinalSectionHeadersFooters;
            var revision = fixture.Target.ParagraphFormatRevision; var runs = fixture.Target.Runs.ToArray();
            var scroll = 0; var changed = 0; editor.ScrollToCaretRequested += OnScroll; editor.DocumentChanged += OnChanged;
            try
            {
                editor.NavigateToRevision(entry); Layout(window);
                editor.Document.Should().BeSameAs(document); editor.HeaderFooterCaretInfo.Should().BeNull();
                editor.CellCaretInfo.Should().BeNull(); editor.ShapeTextCaretInfo.Should().BeNull();
                editor.SelectedText.Should().BeEmpty(); (editor.CaretLeft, editor.CaretTop).Should().Be(caret);
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(focus); scroll.Should().Be(0); changed.Should().Be(0);
                Snapshot(fixture.Document).Should().Be(before); Snapshot(document).Should().Be(currentBefore);
                ((Paragraph)fixture.Document.Blocks[0]).SectionBreak.Should().BeSameAs(currentSection);
                currentSection.HeadersFooters.Should().BeSameAs(store); fixture.Document.FinalSectionHeadersFooters.Should().BeSameAs(finalStore);
                fixture.Target.ParagraphFormatRevision.Should().BeSameAs(revision); fixture.Target.Runs.Should().Equal(runs);
                currentSession.GetCommittedState().Should().Be(checkpoint); open.GetCommittedState().Should().Be(originalCheckpoint);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            }
            finally { editor.ScrollToCaretRequested -= OnScroll; editor.DocumentChanged -= OnChanged; }
            void OnScroll() => scroll++;
            void OnChanged() => changed++;
        });
    });

    private sealed record Fixture(TextDocument Document, Paragraph Target, HeaderFooter Story, Section Section);
    private static Fixture Create(bool footer, bool sharedStore)
    {
        var document = OtherDocument();
        var previous = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        var target = Text("HF_TARGET"); target.Formatting = previous with { SpaceAfterPt = 18 };
        target.ParagraphFormatRevision = new(previous, "Navigation reviewer", "2026-01-02T03:04:05Z") { PreviousStyle = new(null) };
        var story = HeaderFooter.FromOrderedBlocks([Text("HF_DECOY"), target]);
        var store = sharedStore ? document.FinalSectionHeadersFooters : new SectionHeadersFooters();
        HeaderFooterDialogPlanner.SetSlot(store, footer ? HeaderFooterSlotKind.Footer : HeaderFooterSlotKind.Header, story);
        var section = new Section(new PageSettings(), SectionBreakKind.NextPage) { HeadersFooters = store };
        ((Paragraph)document.Blocks[0]).SectionBreak = section;
        document.Sections.Should().HaveCount(2); document.Sections[0].Should().BeSameAs(section);
        story.EnsureValidStructure(); HeaderFooter.ValidateOrderedDocumentOwnership(document);
        return new(document, target, story, section);
    }
    private static TextDocument OtherDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.TrackRevisions = false; document.Blocks.Clear();
        document.Blocks.Add(Text("NONFINAL_BODY")); document.Blocks.Add(Text("FINAL_AWAY")); return document;
    }
    private static Paragraph Text(string value) => new() { Runs = { new Run(value, DocumentEmbeddedFontTests.Formatting()) } };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.TrackRevisions, document.Protection, document.Page,
        blocks = document.Blocks.Cast<Paragraph>().Select(ParagraphState).ToArray(),
        sections = document.Sections.Select(section => new { section.Page, section.BreakKind,
            slots = Enum.GetValues<HeaderFooterSlotKind>().Select(slot => HeaderFooterDialogPlanner.GetSlot(section.HeadersFooters, slot) is { } story
                ? new { slot, story.IsReadOnly, paragraphs = story.Paragraphs.Select(ParagraphState).ToArray(),
                    roots = story.OrderedBlocks?.Select(HeaderBlockState).ToArray() } : null).ToArray() }).ToArray(),
    });
    private static object HeaderBlockState(Block block) => block switch
    {
        Paragraph paragraph => ParagraphState(paragraph),
        Table table => new { table.AutoFit, table.PreferredWidthPt, widths = table.ColumnWidthsPt.ToArray(),
            rows = table.Rows.Select(row => new { row.GridBefore, row.GridAfter,
                cells = row.Cells.Select(cell => new { cell.GridSpan, paragraphs = cell.Paragraphs.Select(ParagraphState).ToArray(),
                    nested = cell.NestedTables.Select(HeaderBlockState).ToArray(), offsets = cell.NestedTableParagraphOffsets.ToArray() }).ToArray() }).ToArray() },
        _ => throw new InvalidOperationException("Unexpected header navigation fixture block."),
    };
    private static object ParagraphState(Paragraph paragraph) => new
    {
        paragraph.StyleId, paragraph.Formatting, paragraph.ParagraphFormatRevision, paragraph.MarkFormatting,
        paragraph.MarkRevision, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml,
        runs = paragraph.Runs.Select(run => new { run.Text, run.StyleId, run.Formatting, run.Revision,
            run.RevisionAuthor, run.RevisionDateXml, run.FormatRevision }).ToArray(),
    };
    private static void Press(DocumentView editor, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
    private static void Layout(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static void InWindow(DocumentView editor, Action<Window> action)
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme);
        var window = new Window { Content = editor, Width = 900, Height = 2300 };
        try { window.Show(); Layout(window); action(window); }
        finally { window.Close(); app.Styles.Remove(theme); }
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
