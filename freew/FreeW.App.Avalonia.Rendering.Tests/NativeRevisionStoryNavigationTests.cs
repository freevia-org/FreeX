using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Ribbon;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Legacy run/mark rows exercise the actual native navigation route independently of
/// new paragraph-properties witnesses. Native selection dispatch is not a physical input claim.</summary>
public sealed class NativeRevisionStoryNavigationTests
{
    private const string Token = "TARGET_NAVIGATION";
    private const string Away = "AWAY_BODY";
    private const string TargetStyle = "NavigationTarget";
    private const string OtherStyle = "NavigationOther";
    private const int NoteId = 47;
    private const int OtherNoteId = 48;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body-run")]
    [InlineData("body-mark")]
    [InlineData("cell")]
    [InlineData("nested-cell")]
    [InlineData("header")]
    [InlineData("footer")]
    [InlineData("even-header")]
    [InlineData("even-footer")]
    [InlineData("first-header")]
    [InlineData("first-footer")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("footnote-cell")]
    [InlineData("endnote-cell")]
    [InlineData("body-shape")]
    [InlineData("header-shape")]
    public Task ActualReviewRowNavigatesItsSourceEditorAndParagraphWithoutEditing(string surface) =>
        InWindow(surface, window =>
        {
            var editor = window.Editor; var document = editor.Document;
            var target = Target(document, surface);
            AssertImportedTarget(document, surface);
            editor.IsSharedDocumentBindingCurrent.Should().BeTrue();
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            SelectReviewTab(window); ClickRibbon(window, "freew.reviewing-pane");
            var reviewing = window.GetVisualDescendants().OfType<ReviewingPane>().Single();
            reviewing.IsVisible.Should().BeTrue();
            var list = reviewing.GetVisualDescendants().OfType<ListBox>().Single();
            var row = list.Items.Should().ContainSingle().Which.Should().BeOfType<ReviewingPane.RevisionItemView>().Which;
            row.Entry.Paragraph.Should().BeSameAs(target);
            row.Entry.Target.Should().Be(surface == "body-mark" ? RevisionEntryTarget.ParagraphMark : RevisionEntryTarget.Run);
            row.Entry.Kind.Should().Be(RevisionEntryKind.Insertion);
            row.Entry.Author.Should().Be("Navigation reviewer");
            row.Entry.DateXml.Should().Be("2026-01-02T03:04:05Z");

            var notes = window.GetVisualDescendants().OfType<NotesPane>().Single();
            DocumentView intendedEditor = editor;
            (double Left, double Top)? expectedCaret = null;
            if (IsNote(surface))
            {
                // Establish the existing real target surface, then leave a DIFFERENT live note open.
                // Navigation must not use that current note or whichever editor happens to be focused.
                notes.ShowAndSelect(IsFootnote(surface), NoteId); Layout(window);
                intendedEditor = notes.CurrentEditor.Should().NotBeNull().And.BeOfType<DocumentView>().Which;
                intendedEditor.FindNext(Token).Should().BeTrue();
                intendedEditor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(target);
                Press(intendedEditor, Key.Left); Layout(window);
                expectedCaret = (intendedEditor.CaretLeft, intendedEditor.CaretTop);
                notes.ShowAndSelect(IsFootnote(surface), OtherNoteId); Layout(window);
                notes.CurrentEditor.Should().BeSameAs(intendedEditor);
                intendedEditor.FindNext("OTHER_NOTE").Should().BeTrue();
                intendedEditor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().NotBeSameAs(target);
            }
            else if (surface == "body-shape")
            {
                editor.SelectFloating(1, 1); editor.EnterSelectedShapeTextEditing().Should().BeTrue();
                Press(editor, Key.Home); Layout(window);
                editor.ShapeTextCaretInfo.Should().NotBeNull();
                editor.CurrentParagraphStyleId.Should().Be(TargetStyle);
                expectedCaret = (editor.CaretLeft, editor.CaretTop);
                editor.ExitShapeTextEditing(); editor.DeselectFloating();
            }
            else if (HeaderSlot(surface) is { } slot && surface != "header-shape")
            {
                editor.EditHeaderFooterSlot(slot); Layout(window);
                editor.HeaderFooterCaretInfo.Should().NotBeNull();
                editor.HeaderFooterCaretInfo!.Value.Slot.Should().Be(slot);
                editor.CurrentParagraphStyleId.Should().Be(TargetStyle);
                expectedCaret = (editor.CaretLeft, editor.CaretTop);
                editor.CloseHeaderFooterEditing();
            }
            else if (surface != "header-shape")
            {
                editor.FindNext(Token).Should().BeTrue();
                editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(target);
                Press(editor, Key.Left); Layout(window);
                editor.CurrentParagraphStyleId.Should().Be(TargetStyle);
                if (surface is "cell" or "nested-cell")
                    editor.CaretTableCell()!.Value.Table.Should().BeSameAs(TargetTable(document, surface));
                expectedCaret = (editor.CaretLeft, editor.CaretTop);
            }

            editor.FindNext(Away).Should().BeTrue();
            editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph
                .Should().BeSameAs(document.Blocks[2]);
            Press(editor, Key.Left); Layout(window);
            editor.CurrentParagraphStyleId.Should().Be(OtherStyle);
            editor.HeaderFooterCaretInfo.Should().BeNull(); editor.ShapeTextCaretInfo.Should().BeNull();
            var state = Snapshot(document);
            var sourceParagraphs = Paragraphs(document).ToArray();
            var sourceRuns = sourceParagraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
            // Existing production checkpoint query: no forged navigation witness or private caret injection.
            var invocation = editor.CaptureExternalMutationInvocation(); invocation.Should().NotBeNull();
            invocation!.IsCanonical.Should().BeTrue(); invocation.Session.Should().NotBeNull();
            invocation.Document.Should().BeSameAs(document);
            var changed = 0; editor.DocumentChanged += OnChanged;
            try
            {
                list.SelectedIndex = -1; Layout(window);
                var focusButton = row.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Accept"));
                focusButton.IsEffectivelyVisible.Should().BeTrue(); focusButton.Focus().Should().BeTrue();
                list.SelectedIndex.Should().Be(-1, "focusing the existing button must not already select or navigate the revision");
                list.SelectedItem = row; Layout(window);
                list.SelectedItem.Should().BeSameAs(row);
                row.Entry.Paragraph.Should().BeSameAs(target);

                // A cue, outer table caret or refusal is not successful source navigation.
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(intendedEditor);
                intendedEditor.IsEffectivelyVisible.Should().BeTrue();
                if (IsNote(surface))
                {
                    notes.CurrentEditor.Should().BeSameAs(intendedEditor);
                    intendedEditor.IsLiveNoteBindingCurrent.Should().BeTrue();
                    if (surface.EndsWith("-cell", StringComparison.Ordinal))
                        intendedEditor.CaretTableCell().Should().NotBeNull();
                }
                else if (surface == "header-shape")
                {
                    intendedEditor.HeaderFooterShapeCaretInfo.Should().NotBeNull();
                    var shapeCaret = intendedEditor.HeaderFooterShapeCaretInfo!.Value;
                    shapeCaret.ParagraphIndex.Should().Be(0);
                    shapeCaret.Slot.Should().Be(StoryHeaderFooterSlot.Header);
                    shapeCaret.SourceTarget.Shape.TextParagraphs[shapeCaret.ParagraphIndex].Should().BeSameAs(target);
                    intendedEditor.ShapeTextCaretInfo.Should().BeNull("HF navigation has its own physical source, never a fictional BODY address");
                    intendedEditor.TryGetHeaderFooterShapeRenderInstance(shapeCaret.SourceTarget, shapeCaret.PhysicalPageIndex, out var instance)
                        .Should().BeTrue();
                    var stop = instance.CaretStops.Last(item => item.ParagraphIndex == shapeCaret.ParagraphIndex
                        && item.RunIndex == shapeCaret.RunIndex && item.Offset == shapeCaret.Offset);
                    intendedEditor.CaretLeft.Should().BeApproximately(stop.Rect.X, 0.001);
                    intendedEditor.CaretTop.Should().BeApproximately(stop.Rect.Y, 0.001);
                }
                else if (surface == "body-shape")
                {
                    intendedEditor.ShapeTextCaretInfo.Should().NotBeNull();
                    intendedEditor.ShapeTextCaretInfo!.Value.TextParagraphIndex.Should().Be(0);
                }
                else if (HeaderSlot(surface) is { } targetSlot)
                {
                    editor.HeaderFooterCaretInfo.Should().NotBeNull();
                    editor.HeaderFooterCaretInfo!.Value.Slot.Should().Be(targetSlot);
                    editor.HeaderFooterCaretInfo.Value.SectionIndex.Should().Be(document.Sections.Count - 1);
                    editor.HeaderFooterCaretInfo.Value.ParaIdx.Should().Be(0);
                }
                else if (surface is "cell" or "nested-cell")
                {
                    editor.CaretTableCell().Should().NotBeNull();
                    editor.CaretTableCell()!.Value.Table.Should().BeSameAs(TargetTable(document, surface));
                }
                else
                {
                    editor.CellCaretInfo.Should().BeNull(); editor.HeaderFooterCaretInfo.Should().BeNull();
                    editor.ShapeTextCaretInfo.Should().BeNull();
                }
                intendedEditor.SelectedText.Should().BeEmpty();
                intendedEditor.CaretTop.Should().BeGreaterThan(0); intendedEditor.CaretLeft.Should().BeGreaterThan(0);
                if (expectedCaret is { } expected)
                {
                    intendedEditor.CaretTop.Should().BeApproximately(expected.Top, 0.01);
                    if (!IsNote(surface)) intendedEditor.CaretLeft.Should().BeApproximately(expected.Left, 0.01);
                }
                // Select in the navigation-created native context, then inspect its canonical source.
                // End includes any real note-label prefix without guessing a raw/display offset.
                Press(intendedEditor, IsNote(surface) ? Key.End : Key.Right, KeyModifiers.Shift); Layout(window);
                var ranges = intendedEditor.GetSelectionRichSnapshot().Ranges;
                ranges.Should().NotBeEmpty().And.OnlyContain(range => ReferenceEquals(range.Paragraph, target));
                intendedEditor.SelectedText.Should().Contain(IsNote(surface) ? Token : Token[..1]);
                Snapshot(document).Should().Be(state);
                Paragraphs(document).Should().Equal(sourceParagraphs);
                for (var index = 0; index < sourceParagraphs.Length; index++) sourceParagraphs[index].Runs.Should().Equal(sourceRuns[index]);
                editor.CaptureExternalMutationInvocation()!.State.Should().Be(invocation.State);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse(); changed.Should().Be(0);
                AssertImportedTarget(document, surface);
            }
            finally { editor.DocumentChanged -= OnChanged; }
            void OnChanged() => changed++;
            return Task.CompletedTask;
        });

    private static TextDocument CreateDocument(string surface)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.TrackRevisions = false;
        document.Styles[TargetStyle] = new DocumentStyle { Id = TargetStyle, Name = TargetStyle, Run = DocumentEmbeddedFontTests.Formatting() };
        document.Styles[OtherStyle] = new DocumentStyle { Id = OtherStyle, Name = OtherStyle, Run = DocumentEmbeddedFontTests.Formatting() };
        var target = Text(Token, target: true);
        if (surface == "body-mark")
        {
            target.MarkRevision = RevisionKind.Inserted; target.MarkRevisionAuthor = "Navigation reviewer";
            target.MarkRevisionDateXml = "2026-01-02T03:04:05Z";
        }
        else
        {
            var run = target.Runs.Single(); run.Revision = RevisionKind.Inserted;
            run.RevisionAuthor = "Navigation reviewer"; run.RevisionDateXml = "2026-01-02T03:04:05Z";
        }
        document.Blocks.Add(Text("BODY_DECOY"));
        if (surface is "body-run" or "body-mark") document.Blocks.Add(target);
        else if (surface is "cell" or "nested-cell")
        {
            var inner = TableFor(target);
            document.Blocks.Add(surface == "cell" ? inner : Wrap(inner));
        }
        else if (surface == "body-shape") document.Blocks.Add(ShapeHost(target));
        else document.Blocks.Add(Text("BODY_ANCHOR"));
        document.Blocks.Add(Text(Away));
        if (HeaderSlot(surface) is { } targetSlot)
        {
            document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
            ((Paragraph)document.Blocks[1]).Formatting = ParagraphFormatting.Default with { PageBreakBefore = true, PageBreakBeforeIsSet = true };
            ((Paragraph)document.Blocks[2]).Formatting = ParagraphFormatting.Default with { PageBreakBefore = true, PageBreakBeforeIsSet = true };
            foreach (var slot in Enum.GetValues<HeaderFooterSlotKind>())
                HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot,
                    new HeaderFooter { Paragraphs = { slot == targetSlot ? surface == "header-shape" ? ShapeHost(target) : target : Text("OTHER_" + slot) } });
        }
        if (IsNote(surface))
        {
            var footnote = IsFootnote(surface); var body = (Paragraph)document.Blocks[1];
            body.Runs.Add(footnote ? ModelRun.FootnoteReference(NoteId) : ModelRun.EndnoteReference(NoteId));
            body.Runs.Add(footnote ? ModelRun.FootnoteReference(OtherNoteId) : ModelRun.EndnoteReference(OtherNoteId));
            target.Runs.Insert(0, new ModelRun(string.Empty, DocumentEmbeddedFontTests.Formatting())
                { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
            var other = Text("OTHER_NOTE");
            other.Runs.Insert(0, new ModelRun(string.Empty, DocumentEmbeddedFontTests.Formatting())
                { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
            if (footnote)
            {
                document.Footnotes[NoteId] = surface.EndsWith("-cell", StringComparison.Ordinal)
                    ? Footnote.FromOrderedBlocks(NoteId, [Wrap(TableFor(target))]) : new Footnote(NoteId) { Content = { target } };
                document.Footnotes[OtherNoteId] = new Footnote(OtherNoteId) { Content = { other } };
            }
            else
            {
                document.Endnotes[NoteId] = surface.EndsWith("-cell", StringComparison.Ordinal)
                    ? Endnote.FromOrderedBlocks(NoteId, [Wrap(TableFor(target))]) : new Endnote(NoteId) { Content = { target } };
                document.Endnotes[OtherNoteId] = new Endnote(OtherNoteId) { Content = { other } };
            }
        }
        return document;
    }
    private static Paragraph Text(string value, bool target = false) => new()
    {
        StyleId = target ? TargetStyle : OtherStyle,
        Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting()) },
    };
    private static Table TableFor(Paragraph target)
    {
        var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 280;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([120, 160]);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Text("CELL_DECOY"));
        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(target);
        return table;
    }
    private static Table Wrap(Table nested)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 300;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(300);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text("OUTER_FINAL"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0);
        return table;
    }
    private static Paragraph ShapeHost(Paragraph target)
    {
        var shape = new Shape(ShapeKind.TextBox, 220, 48, "#FFFFFF")
            { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
        shape.TextParagraphs.Add(target); var host = Text("SHAPE_ANCHOR"); host.Runs.Add(ModelRun.FromShape(shape)); return host;
    }
    private static bool IsNote(string surface) => surface.StartsWith("footnote", StringComparison.Ordinal) || surface.StartsWith("endnote", StringComparison.Ordinal);
    private static bool IsFootnote(string surface) => surface.StartsWith("footnote", StringComparison.Ordinal);
    private static HeaderFooterSlotKind? HeaderSlot(string surface) => surface switch
    {
        "header" or "header-shape" => HeaderFooterSlotKind.Header, "footer" => HeaderFooterSlotKind.Footer,
        "even-header" => HeaderFooterSlotKind.EvenHeader, "even-footer" => HeaderFooterSlotKind.EvenFooter,
        "first-header" => HeaderFooterSlotKind.FirstHeader, "first-footer" => HeaderFooterSlotKind.FirstFooter, _ => null,
    };
    private static Table TargetTable(TextDocument document, string surface) => surface == "cell"
        ? (Table)document.Blocks[1] : ((Table)document.Blocks[1]).Rows[0].Cells[0].NestedTables.Single();
    private static Paragraph Target(TextDocument document, string surface)
    {
        if (surface is "body-run" or "body-mark") return (Paragraph)document.Blocks[1];
        if (surface is "cell" or "nested-cell") return TargetTable(document, surface).Rows[0].Cells[1].Paragraphs.Single();
        if (surface == "body-shape") return ((Paragraph)document.Blocks[1]).Runs.Single(run => run.Shape is not null).Shape!.TextParagraphs.Single();
        if (HeaderSlot(surface) is { } slot)
        {
            var paragraph = HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot)!.Paragraphs.Single();
            return surface == "header-shape" ? paragraph.Runs.Single(run => run.Shape is not null).Shape!.TextParagraphs.Single() : paragraph;
        }
        return (IsFootnote(surface) ? document.Footnotes[NoteId].Content : document.Endnotes[NoteId].Content)
            .Single(paragraph => paragraph.PlainText == Token);
    }
    private static void AssertImportedTarget(TextDocument document, string surface)
    {
        var target = Target(document, surface); target.PlainText.Should().Be(Token); target.StyleId.Should().Be(TargetStyle);
        var row = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        row.Paragraph.Should().BeSameAs(target);
        row.Target.Should().Be(surface == "body-mark" ? RevisionEntryTarget.ParagraphMark : RevisionEntryTarget.Run);
        row.Kind.Should().Be(RevisionEntryKind.Insertion);
        if (surface == "body-mark") row.Run.Should().BeNull();
        else row.Run.Should().BeSameAs(target.Runs.Single(run => run.Text == Token));
        if (HeaderSlot(surface) is not null)
        { document.Page.DifferentFirstPage.Should().BeTrue(); document.Page.DifferentOddEvenPages.Should().BeTrue(); }
        if (IsNote(surface))
        {
            var references = ((Paragraph)document.Blocks[1]).Runs;
            references.Should().Contain(run => IsFootnote(surface) ? run.FootnoteId == NoteId : run.EndnoteId == NoteId);
            references.Should().Contain(run => IsFootnote(surface) ? run.FootnoteId == OtherNoteId : run.EndnoteId == OtherNoteId);
        }
    }
    private static IEnumerable<Paragraph> Paragraphs(TextDocument document) =>
        document.Blocks.SelectMany(BlockParagraphs).Concat(DocumentStories.Enumerate(document).Select(story => story.Paragraph)).Distinct();
    private static IEnumerable<Paragraph> BlockParagraphs(Block block) => block switch
    {
        Paragraph paragraph => new[] { paragraph },
        Table table => table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs.Concat(cell.NestedTables.SelectMany(BlockParagraphs))),
        _ => throw new InvalidOperationException("The authored navigation fixture contains only paragraphs and tables."),
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Select(BlockState).ToArray(),
        stories = DocumentStories.Enumerate(document).Select(story => new { story.Kind, story.StoryNumber, story.Slot, state = ParagraphState(story.Paragraph) }).ToArray(),
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(), document.Page, document.Properties, document.TrackRevisions,
        font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, bold: false).ToArray()),
    });
    private static object BlockState(Block block) => block switch
    {
        Paragraph paragraph => ParagraphState(paragraph),
        Table table => new { table.AutoFit, table.PreferredWidthPt, columns = table.ColumnWidthsPt.ToArray(), rows = table.Rows.Select(row => new
        { row.GridBefore, row.GridAfter, cells = row.Cells.Select(cell => new { cell.GridSpan, paragraphs = cell.Paragraphs.Select(ParagraphState).ToArray(),
            nested = cell.NestedTables.Select(BlockState).ToArray(), offsets = cell.NestedTableParagraphOffsets.ToArray() }).ToArray() }).ToArray() },
        _ => throw new InvalidOperationException("Unexpected navigation fixture block."),
    };
    private static object ParagraphState(Paragraph paragraph) => new
    {
        paragraph.StyleId, paragraph.Formatting, paragraph.MarkFormatting, paragraph.MarkRevision, paragraph.MarkRevisionAuthor,
        paragraph.MarkRevisionDateXml, paragraph.ParagraphFormatRevision,
        runs = paragraph.Runs.Select(run => new { run.Text, run.StyleId, run.Formatting, run.Revision, run.RevisionAuthor,
            run.RevisionDateXml, run.FormatRevision, run.NoteReferenceMark, run.FootnoteId, run.EndnoteId,
            shape = run.Shape is { } shape ? new { shape.Kind, shape.WidthPt, shape.HeightPt, text = shape.TextParagraphs.Select(ParagraphState).ToArray() } : null }).ToArray(),
    };
    private static void Press(DocumentView editor, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
    private static void SelectReviewTab(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "review")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter").ApplyTemplate();
        Layout(window); tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "review")); Layout(window);
    }
    private static void ClickRibbon(MainWindow window, string command)
    {
        var button = window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, command) && item.IsVisible);
        button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
    }
    private static void Layout(MainWindow window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static Task InWindow(string surface, Func<MainWindow, Task> action) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(NativeRevisionStoryNavigationTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(CreateDocument(surface), path);
        using (var zip = ZipFile.OpenRead(path))
        {
            if (surface.EndsWith("-shape", StringComparison.Ordinal))
            {
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var parts = zip.Entries.Where(entry => surface == "body-shape" ? entry.FullName == "word/document.xml"
                    : entry.FullName.StartsWith("word/header", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal));
                parts.Select(entry => { using var part = entry.Open(); return XDocument.Load(part); })
                    .SelectMany(part => part.Descendants(w + "txbxContent")).SelectMany(box => box.Descendants(w + "ins"))
                    .Should().Contain(change => string.Concat(change.Descendants(w + "t").Select(text => text.Value)) == Token,
                        "the ordinary DOCX producer must preserve the tracked shape text before native import/navigation");
            }
            foreach (var name in new[] { "docProps/core.xml", "docProps/app.xml" })
                if (zip.GetEntry(name) is { } entry)
                {
                    using var stream = entry.Open();
                    XDocument.Load(stream).Descendants().Where(element => element.Name.LocalName is
                        "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                        .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value));
                }
        }
        // Reader/model/row admission is proved before navigation; a missing imported shape is a
        // separate producer/reader capability failure, not evidence that native placement worked.
        AssertImportedTarget(DocxReader.Read(path), surface);
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        var autosaves = new List<FreeWAutosaveSession>(); MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([path], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")),
                createAutosaveSession: ports =>
                {
                    var session = new FreeWAutosaveSession(ports, store, "review-navigation-" + Guid.NewGuid().ToString("N"));
                    autosaves.Add(session); return session;
                }) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); await action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try
                {
                    window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
                catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var session in autosaves) try { session.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
        return true;
    }, CancellationToken.None);
}
