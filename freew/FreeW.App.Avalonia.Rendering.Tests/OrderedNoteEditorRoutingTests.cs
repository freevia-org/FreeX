using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNoteEditorRoutingTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RootLiteralTypingUsesTheCanonicalParagraphAndOwnerHistory(bool footnote) => InWindow(window =>
    {
        var f = Create(footnote, false); var editor = Open(window, f); var beforeBody = f.Document.Blocks[0];
        var bodyText = ((Paragraph)beforeBody).PlainText;
        editor.FindNext("EDIT_TOKEN").Should().BeTrue(); Focus(window, editor); editor.InsertText("typed"); Pump();
        f.Paragraph.PlainText.Should().Be("cached-sourcetyped"); AssertRaw(f); editor.Document.Blocks[0].Should().BeSameAs(f.Paragraph);
        f.Document.Blocks[0].Should().BeSameAs(beforeBody); ((Paragraph)beforeBody).PlainText.Should().Be(bodyText);
        window.Editor.Undo(); Pump(); f.Paragraph.PlainText.Should().Be("cached-sourceEDIT_TOKEN");
        window.Editor.Redo(); Pump(); f.Paragraph.PlainText.Should().Be("cached-sourcetyped"); AssertRaw(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TableFirstLiteralTypingKeepsTheActualTableAndCellParagraphOwners(bool footnote) => InWindow(window =>
    {
        var f = Create(footnote, true); var editor = Open(window, f);
        editor.Document.Blocks[0].Should().BeSameAs(f.Table); editor.FindNext("EDIT_TOKEN").Should().BeTrue(); Focus(window, editor);
        editor.CellCaretInfo.Should().NotBeNull(); editor.InsertText("typed cell"); Pump();
        f.Cell!.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        f.Paragraph.PlainText.Should().Be("cached-sourcetyped cell"); AssertRaw(f);
        window.Editor.Undo(); Pump(); f.Paragraph.PlainText.Should().Be("cached-sourceEDIT_TOKEN");
        window.Editor.Redo(); Pump(); f.Paragraph.PlainText.Should().Be("cached-sourcetyped cell");
        editor.Document.Blocks[0].Should().BeSameAs(f.Table); AssertRaw(f);
    });

    [Theory]
    [InlineData(ContentControlLockMode.ContentLocked, false)]
    [InlineData(ContentControlLockMode.ControlLocked, true)]
    public Task ActualCollapsedCaretUsesAnEmptyControlsOwnLockAndTypingPrototype(ContentControlLockMode mode, bool allowed) => InWindow(window =>
    {
        var f = Create(true, false); f.Paragraph.Runs.RemoveRange(1, 2);
        var control = new FreeW.Core.Model.ContentControl(ContentControlKind.RichText, LockMode: mode);
        var empty = new Run("", f.Paragraph.MarkFormatting) { Control = control }; f.Paragraph.Runs.Add(empty);
        var editor = Open(window, f); Focus(window, editor); editor.SelectedText.Should().BeEmpty();
        editor.InsertText("typed"); Pump();
        f.Paragraph.PlainText.Should().Be(allowed ? "typed" : "");
        if (allowed)
        {
            f.Paragraph.Runs.Single(run => run.Text.Length > 0).Control.Should().BeSameAs(control);
            window.Editor.Undo(); Pump(); f.Paragraph.Runs.Last().Control.Should().BeSameAs(control); f.Paragraph.PlainText.Should().BeEmpty();
            window.Editor.Redo(); Pump(); f.Paragraph.PlainText.Should().Be("typed");
        }
        else { window.Editor.CanUndo.Should().BeFalse(); f.Paragraph.Runs.Last().Should().BeSameAs(empty); }
        f.Paragraph.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
    });

    [Fact]
    public Task RoutedEnterAndBackspaceInOneCellPreserveTheParagraphAndContentEditableEnvelope() => InWindow(window =>
    {
        var f = Create(true, true); var editor = Open(window, f); editor.FindNext("EDIT_TOKEN").Should().BeTrue(); Focus(window, editor);
        Press(window, Key.Right, PhysicalKey.ArrowRight); Press(window, Key.Enter, PhysicalKey.Enter);
        f.Cell!.Paragraphs.Should().HaveCount(2); f.Cell.Paragraphs[0].Should().BeSameAs(f.Paragraph);
        f.Cell.Paragraphs[1].BlockContentControl.Should().BeSameAs(f.Paragraph.BlockContentControl);
        Press(window, Key.Back, PhysicalKey.Backspace); f.Cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        AssertRaw(f); window.Editor.Undo(); Pump(); f.Cell.Paragraphs.Should().HaveCount(2);
        window.Editor.Undo(); Pump(); f.Cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        window.Editor.Redo(); window.Editor.Redo(); Pump(); f.Cell.Paragraphs.Should().ContainSingle(); AssertRaw(f);
    });

    [Fact]
    public Task PlainMultilinePasteIsOneOwnerGestureAndRetainsAtomicCachedSource() => InWindow(window =>
    {
        var f = Create(false, false); var editor = Open(window, f); editor.FindNext("EDIT_TOKEN").Should().BeTrue(); Focus(window, editor);
        editor.PastePlainText("first\nsecond").Should().BeTrue(); Pump();
        var roots = f.Document.Endnotes[47].OrderedBlocks!; roots[0].Should().BeSameAs(f.Paragraph);
        ((Paragraph)roots[0]).PlainText.Should().Be("cached-sourcefirst"); ((Paragraph)roots[1]).PlainText.Should().Be("second");
        AssertRaw(f); window.Editor.Undo(); Pump(); f.Paragraph.PlainText.Should().Be("cached-sourceEDIT_TOKEN");
        f.Document.Endnotes[47].OrderedBlocks!.Should().HaveCount(2);
        window.Editor.Redo(); Pump(); ((Paragraph)f.Document.Endnotes[47].OrderedBlocks![1]).PlainText.Should().Be("second"); AssertRaw(f);
    });

    [Theory]
    [InlineData(true, "literal")]
    [InlineData(false, "literal")]
    [InlineData(true, "empty-control")]
    [InlineData(false, "empty-control")]
    [InlineData(true, "atomic-field")]
    [InlineData(false, "atomic-field")]
    public Task FreshTableNoteStartsTextEntryAfterItsLeadingReferenceWithoutSearchOrNavigation(bool footnote, string following) => InWindow(window =>
    {
        var f = Create(footnote, true); var leading = f.Paragraph.Runs[0];
        f.Paragraph.Runs.RemoveRange(1, f.Paragraph.Runs.Count - 1);
        var control = following == "empty-control"
            ? new FreeW.Core.Model.ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ControlLocked) : null;
        if (following == "atomic-field")
            f.Paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        f.Paragraph.Runs.Add(new Run(following == "empty-control" ? "" : "literal", DocumentEmbeddedFontTests.Formatting()) { Control = control });
        var body = f.Document.Blocks[0]; var bodyText = ((Paragraph)body).PlainText;
        var beforeText = f.Paragraph.PlainText; var markFormatting = leading.Formatting;
        var kind = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote;
        var options = footnote ? f.Document.FootnoteNumbering : f.Document.EndnoteNumbering;
        var sequence = DocumentNoteRegionPlanner.ComputeSequenceById(f.Document, footnote);
        var displayMark = DocumentNoteRegionPlanner.ComputeDisplayNumber(sequence[47], options);
        displayMark.Should().NotBeNullOrEmpty();
        var editor = Open(window, f); Focus(window, editor);
        // Observe the actual freshly opened collapsed cell caret. Do not select by FindNext,
        // place a synthetic caret, or navigate to manufacture the desired boundary.
        editor.SelectedText.Should().BeEmpty();
        editor.CellCaretInfo.Should().Be((0, 0, 0, 0, displayMark.Length));
        window.Editor.CanUndo.Should().BeFalse();
        editor.InsertText("X"); Pump();
        AssertSource("X" + beforeText);
        if (control is not null)
            f.Paragraph.Runs.Single(run => run.Text == "X").Control.Should().BeSameAs(control);
        window.Editor.Undo(); Pump(); AssertSource(beforeText);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        window.Editor.Redo(); Pump(); AssertSource("X" + beforeText);

        void AssertSource(string expected)
        {
            f.Cell!.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
            f.Paragraph.PlainText.Should().Be(expected);
            f.Paragraph.Runs[0].NoteReferenceMark.Should().Be(kind);
            f.Paragraph.Runs[0].Text.Should().BeEmpty(); f.Paragraph.Runs[0].Formatting.Should().Be(markFormatting);
            f.Paragraph.Runs.Count(run => run.NoteReferenceMark is not null).Should().Be(1);
            if (following == "atomic-field")
                f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");
            f.Document.Blocks[0].Should().BeSameAs(body); ((Paragraph)body).PlainText.Should().Be(bodyText);
            (footnote ? f.Document.Footnotes[47].OrderedBlocks! : f.Document.Endnotes[47].OrderedBlocks!)[0].Should().BeSameAs(f.Table);
        }
    });

    private sealed record Fixture(TextDocument Document, Paragraph Paragraph, Table Table, TableCell? Cell, bool Footnote);
    private static Fixture Create(bool footnote, bool cell)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var body = new Paragraph("BODY");
        body.Runs.Add(footnote ? Run.FootnoteReference(47) : Run.EndnoteReference(47)); document.Blocks.Add(body);
        (footnote ? document.FootnoteNumbering : document.EndnoteNumbering).StartAt = 23;
        var p = new Paragraph { MarkFormatting = DocumentEmbeddedFontTests.Formatting(),
            BlockContentControl = new(BlockContentControlKind.Group, Tag: "editable-envelope", LockMode: ContentControlLockMode.ControlLocked) };
        p.Runs.Add(new Run("", DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript })
            { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        p.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }); p.Runs.Add(new Run("EDIT_TOKEN", DocumentEmbeddedFontTests.Formatting()));
        var table = Table.Create(1, 1); TableCell? target = null; Block[] roots;
        if (cell) { target = table.Rows[0].Cells[0]; target.Paragraphs.Clear(); target.Paragraphs.Add(p); roots = [table, new Paragraph("tail")]; }
        else roots = [p, table];
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, roots); else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, roots);
        return new(document, p, table, target, footnote);
    }
    private static void AssertRaw(Fixture f)
    {
        f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");
        f.Paragraph.Runs.Count(run => run.NoteReferenceMark is not null).Should().Be(1);
        f.Paragraph.BlockContentControl!.Tag.Should().Be("editable-envelope"); f.Paragraph.MarkFormatting.Should().Be(DocumentEmbeddedFontTests.Formatting());
        (f.Footnote ? f.Document.Footnotes[47].OrderedBlocks! : f.Document.Endnotes[47].OrderedBlocks!).Should().Contain(f.Table);
    }
    private static DocumentView Open(MainWindow window, Fixture fixture)
    {
        window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(fixture.Footnote, 47); window.UpdateLayout(); Pump();
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); return editor;
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        TopLevel.GetTopLevel(editor).Should().BeSameAs(window); editor.Focus().Should().BeTrue(); Pump();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void Press(Window window, Key key, PhysicalKey physical)
    { window.KeyPress(key, RawInputModifiers.None, physical, null); window.KeyRelease(key, RawInputModifiers.None, physical, null); Pump(); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme); MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1400, Height = 1000 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { app.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
    }, CancellationToken.None);
}
