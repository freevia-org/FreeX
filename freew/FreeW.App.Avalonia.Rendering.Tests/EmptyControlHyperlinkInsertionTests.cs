using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using ContentControl = FreeW.Core.Model.ContentControl;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class EmptyControlHyperlinkInsertionTests
{
    private const string Url = "https://example.invalid/empty-control-link";
    private const string TargetBookmark = "EmptyHyperlinkTarget";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static RunFormatting Mark => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 14, ColorHex = "#235F91" };
    private static RunFormatting ControlText => DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 24, ColorHex = "#602B80" };

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public Task CollapsedInsertionHonorsAnEmptyInlineControlAndPreservesRefusedHistory(bool cell, bool locked) => InView((window, editor) =>
    {
        var control = new ContentControl(ContentControlKind.RichText, Tag: "Empty target", Alias: "Empty text",
            LockMode: locked ? ContentControlLockMode.ContentLocked : ContentControlLockMode.ControlLocked);
        var paragraph = EmptyControlParagraph(control);
        var document = CreateDocument(paragraph, cell); editor.LoadDocument(document); Layout(window); PrimeRedo(editor);
        if (cell) editor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else editor.GoToBookmark(TargetBookmark).Should().BeTrue();
        Focus(window, editor);
        editor.SelectedText.Should().BeEmpty();
        if (cell) editor.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
        else { editor.CellCaretInfo.Should().BeNull(); editor.HeaderFooterCaretInfo.Should().BeNull(); }
        paragraph.Runs.Should().ContainSingle().Which.Control.Should().BeSameAs(control);
        var before = Snapshot(document); var anchorBefore = JsonSerializer.Serialize(paragraph.Runs[0]);
        var canUndo = editor.CanUndo; var canRedo = editor.CanRedo;
        Observe(cell, locked, "before", editor);

        editor.InsertHyperlink("Linked", Url); Pump();
        Observe(cell, locked, "after-before-target", editor);

        editor.Document.Should().BeSameAs(document);
        if (locked)
        {
            Snapshot(document).Should().Be(before, "an empty inline content lock must not be bypassed by choosing a null literal prototype");
            editor.SelectedText.Should().BeEmpty(); editor.CanUndo.Should().Be(canUndo); editor.CanRedo.Should().Be(canRedo);
            editor.Redo(); Pump(); History(document, cell).PlainText.Should().Be("AUTHORED_HISTORY");
            paragraph.Runs.Should().ContainSingle().Which.Text.Should().BeEmpty();
            paragraph.Runs[0].Control.Should().BeSameAs(control); paragraph.Runs[0].HyperlinkUrl.Should().BeNull();
        }
        else
        {
            var inserted = paragraph.Runs.Should().ContainSingle(run => run.Text == "Linked").Which;
            inserted.HyperlinkUrl.Should().Be(Url); inserted.HyperlinkAnchor.Should().BeNull(); inserted.HyperlinkTooltip.Should().BeNull();
            inserted.Control.Should().BeSameAs(control, "a delete-only lock leaves the control's text editable");
            inserted.StyleId.Should().Be("EmptyControlCharacter"); inserted.Formatting.Should().Be(ControlText);
            var anchor = paragraph.Runs.Should().ContainSingle(run => run.Text.Length == 0).Which;
            JsonSerializer.Serialize(anchor).Should().Be(anchorBefore);
            paragraph.BookmarkName.Should().Be(TargetBookmark); paragraph.MarkFormatting.Should().Be(Mark);
            History(document, cell).PlainText.Should().Be("HISTORY_TRAP");
            editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
            editor.Undo(); Pump(); Snapshot(document).Should().Be(before); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
            editor.Redo(); Pump(); paragraph.Runs.Single(run => run.Text == "Linked").HyperlinkUrl.Should().Be(Url);
            paragraph.Runs.Single(run => run.Text == "Linked").Control.Should().BeSameAs(control);
            History(document, cell).PlainText.Should().Be("HISTORY_TRAP");
        }
    });

    [Fact]
    public Task InsertionBeforeAFieldDoesNotInheritTheTrailingEmptyControl() => InView((window, editor) =>
    {
        var trailingControl = new ContentControl(ContentControlKind.RichText, Tag: "Trailing owner", Alias: "Trailing text",
            LockMode: ContentControlLockMode.ContentLocked);
        var paragraph = new Paragraph { MarkFormatting = Mark, BookmarkName = TargetBookmark };
        var field = new Run("cached-source", Mark) { FieldKind = RunFieldKind.PageNumber };
        var anchor = new Run(string.Empty, ControlText) { Control = trailingControl, StyleId = "EmptyControlCharacter" };
        paragraph.Runs.Add(field); paragraph.Runs.Add(anchor);
        var document = CreateDocument(paragraph, false); editor.LoadDocument(document); Layout(window); PrimeRedo(editor);
        editor.GoToBookmark(TargetBookmark).Should().BeTrue(); Focus(window, editor);
        // Public routed selection proves the actual cut precedes the displayed field, not the
        // unrelated zero-width control at the raw paragraph end.
        Press(window, Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        editor.SelectedText.Should().Be("1");
        editor.TryGetDisplaySelectionProjection(out var selectedParagraph, out var projection).Should().BeTrue();
        selectedParagraph.Should().BeSameAs(paragraph); projection.DisplayStart.Should().Be(0); projection.DisplayEnd.Should().Be(1);
        projection.WholeAtomicRuns.Should().ContainSingle().Which.SourceRun.Should().BeSameAs(field);
        Press(window, Key.Left, PhysicalKey.ArrowLeft); editor.SelectedText.Should().BeEmpty();
        var fieldBefore = JsonSerializer.Serialize(field); var anchorBefore = JsonSerializer.Serialize(anchor);
        var before = Snapshot(document);

        editor.InsertHyperlink("Linked", Url); Pump();

        paragraph.Runs[0].Text.Should().Be("Linked"); paragraph.Runs[0].HyperlinkUrl.Should().Be(Url);
        paragraph.Runs[0].Control.Should().BeNull("the actual caret is outside the trailing locked control");
        paragraph.Runs[0].StyleId.Should().BeNull("a character style from beyond an atomic field must not leak backward to the caret");
        var retainedField = paragraph.Runs.Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber).Which;
        JsonSerializer.Serialize(retainedField).Should().Be(fieldBefore);
        var retainedAnchor = paragraph.Runs.Should().ContainSingle(run => run.Control is not null).Which;
        JsonSerializer.Serialize(retainedAnchor).Should().Be(anchorBefore);
        History(document, false).PlainText.Should().Be("HISTORY_TRAP");
        editor.Undo(); Pump(); Snapshot(document).Should().Be(before); editor.CanUndo.Should().BeFalse();
        editor.Redo(); Pump(); paragraph.Runs[0].Text.Should().Be("Linked"); paragraph.Runs[0].Control.Should().BeNull();
        paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");
    });

    private static Paragraph EmptyControlParagraph(ContentControl control)
    {
        var paragraph = new Paragraph { MarkFormatting = Mark, BookmarkName = TargetBookmark };
        paragraph.Runs.Add(new Run(string.Empty, ControlText) { Control = control, StyleId = "EmptyControlCharacter" }); return paragraph;
    }
    private static TextDocument CreateDocument(Paragraph target, bool cell)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles.Add("EmptyControlCharacter", new DocumentStyle
            { Id = "EmptyControlCharacter", Name = "Empty control character", Type = StyleType.Character, Run = ControlText });
        var history = new Paragraph { Runs = { new Run("HISTORY_TRAP", Mark) } };
        if (cell)
        {
            document.Blocks.Add(history); var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(target); document.Blocks.Add(table);
        }
        else { document.Blocks.Add(target); document.Blocks.Add(history); }
        return document;
    }
    private static Paragraph History(TextDocument document, bool cell) => (Paragraph)document.Blocks[cell ? 0 : 1];
    private static void PrimeRedo(DocumentView editor)
    {
        editor.FindNext("HISTORY_TRAP").Should().BeTrue(); editor.SelectedText.Should().Be("HISTORY_TRAP");
        editor.InsertText("AUTHORED_HISTORY"); editor.Undo(); Pump();
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        blocks = document.Blocks.Cast<object>().ToArray(), document.DefaultRun, document.DefaultParagraph,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
    });
    private static void Observe(bool cell, bool locked, string stage, DocumentView editor)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"empty-control-{cell}-{locked}-{stage}.json"), JsonSerializer.Serialize(new
        {
            cell, locked, stage, physicalInput = false, editor.SelectedText, editor.CellCaretInfo,
            editor.CanUndo, editor.CanRedo, source = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)),
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void Focus(Window window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void Press(Window window, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, physical, null); window.KeyRelease(key, RawInputModifiers.None, physical, null); Pump();
    }
    private static void Layout(Window window) { Pump(); window.UpdateLayout(); Pump(); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InView(Action<Window, DocumentView> action) => Session.Dispatch(() =>
    {
        using var editor = new DocumentView(); var window = new Window { Content = editor, Width = 900, Height = 800 };
        try { window.Show(); Layout(window); action(window, editor); }
        finally { window.Close(); Pump(); }
    }, CancellationToken.None);
}
