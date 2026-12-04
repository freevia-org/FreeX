using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class RecursiveOrderedNoteCommandRoutingTests
{
    private const string Token = "NESTED_TOKEN";
    private const string Cache = "cached-source";
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PrimaryBoldFormatsTheActualDeepSelectionWithoutChangingItsAtomicPrefix(bool footnote) => InWindow((window, unusedClipboard) =>
    {
        var f = Create(footnote); var editor = Open(window, f); Select(window, editor, f);
        window.Editor.CanUndo.Should().BeFalse(); Press(window, Key.B);
        AssertSource(f, Cache + Token); AssertUnrelated(f);
        AssertFormat(f.Paragraph.Runs.Single(run => run.Text == Token).Formatting, f.LiteralFormat with { Bold = true });
        window.Editor.CanUndo.Should().BeTrue();
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token); AssertUnrelated(f);
        AssertFormat(f.Paragraph.Runs.Single(run => run.Text == Token).Formatting, f.LiteralFormat);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.Redo(); Pump();
        AssertFormat(f.Paragraph.Runs.Single(run => run.Text == Token).Formatting, f.LiteralFormat with { Bold = true });
        AssertSource(f, Cache + Token); AssertUnrelated(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PrimaryBoldRefusesAnAncestorLockedAfterSelectionWithoutLosingOwnerRedo(bool footnote) => InWindow((window, unusedClipboard) =>
    {
        var f = Create(footnote); var editor = Open(window, f);
        window.Editor.InsertText("history"); window.Editor.Undo(); Pump(); Select(window, editor, f);
        var captured = f.Owner.ParagraphAddress(f.Paragraph); var original = f.MiddleCell.CellContentControl;
        var locked = new TableContentControl(new FreeW.Core.Model.ContentControl(ContentControlKind.RichText,
            Tag: "late-command-lock", LockMode: ContentControlLockMode.ContentLocked));
        f.MiddleCell.CellContentControl = locked;
        Action bold = () => Press(window, Key.B); bold.Should().NotThrow();
        captured.IsCurrent.Should().BeFalse(); f.MiddleCell.CellContentControl.Should().BeSameAs(locked);
        f.Paragraph.PlainText.Should().Be(Cache + Token); AssertUnrelated(f);
        AssertFormat(f.Paragraph.Runs.Single(run => run.Text == Token).Formatting, f.LiteralFormat);
        Action roots = () => _ = f.Owner.Roots; roots.Should().Throw<NoteStoryIntegrityException>();
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        f.MiddleCell.CellContentControl = original;
        AssertSource(f, Cache + Token); AssertUnrelated(f);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PrimaryCopyCarriesOnlyTheDeepLiteralWithItsDirectFormatting(bool footnote) => InWindow((window, clipboard) =>
    {
        var f = Create(footnote); var editor = Open(window, f);
        window.Editor.InsertText("history"); window.Editor.Undo(); Pump(); Select(window, editor, f);
        Press(window, Key.C); clipboard.WriteCalls.Should().Be(1); clipboard.Written.Should().NotBeNull();
        clipboard.Written!.Text.Should().Be(Token);
        clipboard.Written.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat, PlatformClipboardFormatScope.Application)
            .Should().NotBeNull("Copy must expose the actual selected run metadata as well as display text");
        var read = FreeWClipboardApplicationWorkflow.ReadPasteSpecialAsync(clipboard); read.IsCompletedSuccessfully.Should().BeTrue();
        var payload = read.Result.Payload?.RichDocument; payload.Should().NotBeNull();
        var copied = payload!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        copied.PlainText.Should().Be(Token); copied.Runs.Should().OnlyContain(run => run.NoteReferenceMark == null && run.FieldKind == RunFieldKind.None);
        foreach (var run in copied.Runs) AssertFormat(run.Formatting, f.LiteralFormat);
        AssertSource(f, Cache + Token); AssertUnrelated(f); editor.SelectedText.Should().Be(Token);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PrimaryRichPasteKeepsTwoLiteralRunFormatsInsideTheSameDeepOwner(bool footnote) => InWindow((window, clipboard) =>
    {
        var f = Create(footnote); AddAuthenticItalicFace(f.Document); var editor = Open(window, f); Select(window, editor, f);
        var incoming = DocumentEmbeddedFontTests.Document(); AddAuthenticItalicFace(incoming); incoming.Blocks.Clear(); var paragraph = new Paragraph();
        var first = DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 24, ColorHex = "#C05020", CharacterSpacingPt = 1.5 };
        var second = DocumentEmbeddedFontTests.Formatting() with { Italic = true, FontSizePt = 18, ColorHex = "#2050A0" };
        paragraph.Runs.Add(new Run("FIRST", first)); paragraph.Runs.Add(new Run("second", second)); incoming.Blocks.Add(paragraph);
        clipboard.Content = FreeWClipboardApplicationWorkflow.CreateWriteContent("FIRSTsecond", incoming, incoming)!;
        clipboard.Content.Should().NotBeNull();
        var read = FreeWClipboardApplicationWorkflow.ReadPasteSpecialAsync(clipboard); read.IsCompletedSuccessfully.Should().BeTrue();
        var decoded = read.Result.Payload?.RichDocument; decoded.Should().NotBeNull();
        var decodedParagraph = decoded!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        decodedParagraph.Runs.Should().HaveCount(2); decodedParagraph.PlainText.Should().Be("FIRSTsecond");
        AssertFormat(decodedParagraph.Runs[0].Formatting, first); AssertFormat(decodedParagraph.Runs[1].Formatting, second);
        var decodedItalic = decoded.EmbeddedFonts.Single(font => font.Family == "Carlito").Italic;
        decodedItalic.Should().NotBeNull();
        decodedItalic!.Should().Equal(editor.Document.EmbeddedFonts.Single(font => font.Family == "Carlito").Italic!);
        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(decoded, editor.Document, f.Paragraph, out var admitted)
            .Should().BeTrue("the fixture must supply the actual requested italic face before testing the multi-format adapter");
        admitted.Should().BeSameAs(decodedParagraph);
        window.Editor.CanUndo.Should().BeFalse(); Press(window, Key.V);
        AssertPasted(); window.Editor.CanUndo.Should().BeTrue();
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token); AssertUnrelated(f);
        AssertFormat(f.Paragraph.Runs.Single(run => run.Text == Token).Formatting, f.LiteralFormat);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.Redo(); Pump(); AssertPasted();
        paragraph.Runs.Select(run => run.Text).Should().Equal("FIRST", "second");
        paragraph.Runs[0].Formatting.Should().BeSameAs(first); paragraph.Runs[1].Formatting.Should().BeSameAs(second);
        decodedParagraph.Runs.Select(run => run.Text).Should().Equal("FIRST", "second");

        void AssertPasted()
        {
            AssertSource(f, Cache + "FIRSTsecond"); AssertUnrelated(f);
            f.Paragraph.Runs.Single(run => run.Text == "FIRST").Formatting.Should().Be(decodedParagraph.Runs[0].Formatting);
            f.Paragraph.Runs.Single(run => run.Text == "second").Formatting.Should().Be(decodedParagraph.Runs[1].Formatting);
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NativeArrowsSelectTheActualAtomicFieldThenReturnToTheDeepLiteral(bool footnote) => InWindow((window, unusedClipboard) =>
    {
        var f = Create(footnote); var editor = Open(window, f); Select(window, editor, f);
        Arrow(window, Key.Left); editor.SelectedText.Should().BeEmpty();
        Arrow(window, Key.Left, shift: true);
        editor.TryGetDisplaySelectionProjection(out var source, out var projection).Should().BeTrue(); source.Should().BeSameAs(f.Paragraph);
        projection.WholeAtomicRuns.Should().ContainSingle().Which.SourceRun.Should().BeSameAs(f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber));
        AssertSource(f, Cache + Token); AssertUnrelated(f); window.Editor.CanUndo.Should().BeFalse();
        Arrow(window, Key.Right); Arrow(window, Key.Right, shift: true); editor.SelectedText.Should().Be("N");
        editor.TryGetDisplaySelectionProjection(out source, out projection).Should().BeTrue(); source.Should().BeSameAs(f.Paragraph);
        projection.WholeAtomicRuns.Should().BeEmpty(); projection.LiteralRanges.Should().ContainSingle();
        Arrow(window, Key.Left); editor.SelectedText.Should().BeEmpty(); editor.InsertText("X"); Pump();
        AssertSource(f, Cache + "X" + Token); AssertUnrelated(f);
        window.Editor.Undo(); Pump(); AssertSource(f, Cache + Token); AssertUnrelated(f);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.Redo(); Pump(); AssertSource(f, Cache + "X" + Token); AssertUnrelated(f);
    });

    private sealed record Fixture(TextDocument Document, NoteStoryOwner Owner, bool Footnote, Table Outer, Table Middle,
        TableCell MiddleCell, Table Inner, TableCell Cell, Paragraph Paragraph, RunFormatting LiteralFormat,
        RunFormatting MarkerFormat, RunFormatting FieldFormat, BlockContentControl Envelope, Paragraph Body,
        string BodyText, RunFormatting[] BodyFormats, Paragraph OtherNote, Paragraph[] Decoys, string[] DecoyText);

    private static Fixture Create(bool footnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY " + Token); body.Runs.Add(footnote ? Run.FootnoteReference(47) : Run.EndnoteReference(47)); document.Blocks.Add(body);
        (footnote ? document.FootnoteNumbering : document.EndnoteNumbering).StartAt = 23;
        var envelope = new BlockContentControl(BlockContentControlKind.Group, Tag: "deep-command-envelope", LockMode: ContentControlLockMode.ControlLocked);
        var markerFormat = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript };
        var literalFormat = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#206040", FontSizePt = 16, CharacterSpacingPt = 0.75 };
        var p = new Paragraph { MarkFormatting = DocumentEmbeddedFontTests.Formatting(), BlockContentControl = envelope };
        p.Runs.Add(new Run("", markerFormat) { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        var field = new Run(Cache) { FieldKind = RunFieldKind.PageNumber }; p.Runs.Add(field); p.Runs.Add(new Run(Token, literalFormat));
        var outer = Table.Create(1, 1); var middle = Table.Create(1, 1); var inner = Table.Create(1, 1);
        var outerCell = outer.Rows[0].Cells[0]; var middleCell = middle.Rows[0].Cells[0]; var cell = inner.Rows[0].Cells[0];
        outerCell.Paragraphs[0].Runs.Add(new Run("outer final")); middleCell.Paragraphs[0].Runs.Add(new Run("middle final"));
        outerCell.NestedTables.Add(middle); outerCell.NestedTableParagraphOffsets.Add(0);
        middleCell.NestedTables.Add(inner); middleCell.NestedTableParagraphOffsets.Add(0);
        cell.Paragraphs.Clear(); cell.Paragraphs.Add(p);
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]);
        else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [outer]);
        var other = new Paragraph("OTHER " + Token);
        if (footnote) document.Endnotes[48] = new Endnote(48) { Content = { other } };
        else document.Footnotes[48] = new Footnote(48) { Content = { other } };
        var owner = NoteStoryOwner.Capture(document, 47, footnote);
        owner.ParagraphAddress(p).Container.Cell.Should().BeSameAs(cell);
        var decoys = TextDocumentStoryTraversal.EnumerateBlockParagraphs(owner.Roots,
            TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs | TextDocumentStoryTraversalOptions.IncludeNestedTables)
            .Where(item => !ReferenceEquals(item, p)).ToArray();
        return new(document, owner, footnote, outer, middle, middleCell, inner, cell, p, literalFormat, markerFormat,
            field.Formatting, envelope, body, body.PlainText, body.Runs.Select(run => run.Formatting).ToArray(), other,
            decoys, decoys.Select(item => item.PlainText).ToArray());
    }

    private static void AddAuthenticItalicFace(TextDocument document)
    {
        var existing = document.EmbeddedFonts.Single(font => font.Family == "Carlito");
        using var source = AssetLoader.Open(new Uri("avares://FreeW/Assets/Fonts/Carlito/Carlito-Italic.ttf"));
        using var bytes = new MemoryStream(); source.CopyTo(bytes);
        document.EmbeddedFonts[document.EmbeddedFonts.IndexOf(existing)] = existing with { Italic = bytes.ToArray() };
    }

    private static void AssertSource(Fixture f, string text)
    {
        f.Paragraph.PlainText.Should().Be(text); f.Cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        f.Paragraph.Runs.First().Text.Should().BeEmpty(); f.Paragraph.Runs.First().Formatting.Should().Be(f.MarkerFormat);
        f.Paragraph.Runs.First().NoteReferenceMark.Should().Be(f.Footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote);
        f.Paragraph.Runs.Count(run => run.NoteReferenceMark is not null).Should().Be(1);
        var field = f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber); field.Text.Should().Be(Cache); field.Formatting.Should().Be(f.FieldFormat);
        f.Paragraph.BlockContentControl.Should().BeSameAs(f.Envelope);
        f.Owner.Roots.Should().ContainSingle().Which.Should().BeSameAs(f.Outer);
        f.Outer.Rows[0].Cells[0].NestedTables.Should().ContainSingle().Which.Should().BeSameAs(f.Middle);
        f.MiddleCell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(f.Inner);
    }
    private static void AssertUnrelated(Fixture f)
    {
        f.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(f.Body); f.Body.PlainText.Should().Be(f.BodyText);
        f.Body.Runs.Select(run => run.Formatting).Should().Equal(f.BodyFormats); f.OtherNote.PlainText.Should().Be("OTHER " + Token);
        for (var index = 0; index < f.Decoys.Length; index++) f.Decoys[index].PlainText.Should().Be(f.DecoyText[index]);
    }
    private static void AssertFormat(RunFormatting actual, RunFormatting expected)
    {
        actual.FontFamily.Should().Be(expected.FontFamily); actual.FontSizePt.Should().Be(expected.FontSizePt);
        actual.Bold.Should().Be(expected.Bold); actual.Italic.Should().Be(expected.Italic);
        actual.ColorHex.Should().Be(expected.ColorHex); actual.CharacterSpacingPt.Should().Be(expected.CharacterSpacingPt);
    }
    private static DocumentView Open(MainWindow window, Fixture f)
    {
        window.Editor.LoadDocument(f.Document); Pump(); window.UpdateLayout();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(f.Footnote, 47); Pump();
        window.UpdateLayout(); Pump(); var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); return editor;
    }
    private static void Select(MainWindow window, DocumentView editor, Fixture f)
    {
        editor.FindNext(Token).Should().BeTrue(); editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        editor.SelectedText.Should().Be(Token); editor.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(f.Paragraph);
        editor.CaretTableContext()!.Table.Should().BeSameAs(f.Inner); editor.CaretTableContext()!.Cell.Should().BeSameAs(f.Cell);
    }
    private static void Press(Window window, Key key)
    {
        var physical = key switch { Key.B => PhysicalKey.B, Key.C => PhysicalKey.C, Key.V => PhysicalKey.V, _ => throw new ArgumentOutOfRangeException(nameof(key)) };
        var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPress(key, primary, physical, null); window.KeyRelease(key, RawInputModifiers.None, physical, null); Pump();
    }
    private static void Arrow(Window window, Key key, bool shift = false)
    {
        var physical = key == Key.Left ? PhysicalKey.ArrowLeft : PhysicalKey.ArrowRight;
        window.KeyPress(key, shift ? RawInputModifiers.Shift : RawInputModifiers.None, physical, null);
        window.KeyRelease(key, RawInputModifiers.None, physical, null); Pump();
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private sealed class Clipboard : IPlatformClipboard
    {
        public PlatformClipboardContent Content { get; set; } = new(Text: "clipboard sentinel");
        public PlatformClipboardContent? Written { get; private set; }
        public int WriteCalls { get; private set; }
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(Content));
        public ValueTask<PlatformClipboardWriteResult> WriteAsync(PlatformClipboardContent content, CancellationToken cancellationToken = default)
        { Written = Content = content; WriteCalls++; return ValueTask.FromResult(PlatformClipboardWriteResult.Success()); }
        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
    private static Task InWindow(Action<MainWindow, Clipboard> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme); MainWindow? window = null;
        var clipboard = new Clipboard(); Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(), platformClipboard: clipboard,
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1400, Height = 1200 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); action(window, clipboard);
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
