using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteHyperlinkRoutingTests
{
    private const string NewUrl = "https://example.invalid/updated";
    private const string EditedUrl = "https://example.invalid/edited";
    private const string NewTip = "Updated note tip";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body")]
    [InlineData("split")]
    public Task BodyAndSplitControlsUseActualLinkButtonsAndOwnerHistory(string surface) => InWindow(window =>
    {
        var fixture = CreateDocument(false, linkedNote: true); Load(window, fixture);
        var editor = surface == "split" ? OpenSplit(window) : window.Editor;
        var index = surface == "split" ? 1 : 0;
        var word = surface == "split" ? "SPLIT_LINK" : "BODY_LINK";
        Paragraph Current() => Body(fixture.Document, index);
        foreach (var operation in new[] { "insert", "edit", "tip", "remove" })
            ShellStep(window, fixture, editor, Current, word, operation, surface);
    });

    [Theory]
    [InlineData(false, "insert")]
    [InlineData(true, "insert")]
    [InlineData(false, "edit")]
    [InlineData(true, "edit")]
    [InlineData(false, "tip")]
    [InlineData(true, "tip")]
    [InlineData(false, "remove")]
    [InlineData(true, "remove")]
    public Task ActualNoteLinkCommandsPreserveTheirMarkerAndNeverEditTheStaleBody(bool endnote, string operation) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote, linkedNote: operation != "insert"); Load(window, fixture);
        var editor = OpenNote(window, endnote, 47);
        Paragraph Current() => Note(fixture.Document, endnote, 47);
        ShellStep(window, fixture, editor, Current, "NOTE_TEXT", operation, Name(endnote, operation));
        AssertRoundTrip(fixture, operation == "remove" ? null : operation == "tip" ? NoteUrl : operation == "edit" ? EditedUrl : NewUrl,
            operation == "remove" || operation == "insert" ? null : operation == "tip" ? NewTip : "Note tip");
    });

    [Theory]
    [InlineData(false, "insert")]
    [InlineData(true, "insert")]
    [InlineData(false, "edit")]
    [InlineData(true, "edit")]
    public Task CancelKeepsTheSelectedNoteBodyAndHistoryUnchanged(bool endnote, string operation) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote, linkedNote: operation == "edit"); Load(window, fixture);
        var editor = OpenNote(window, endnote, 47); Select(window, editor, "NOTE_TEXT");
        var before = Snapshot(fixture.Document); var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        Observe(Name(endnote, operation + "-cancel"), "before-ribbon-activation", window, editor);
        ClickRibbon(window, Command(operation));
        var dialog = Owned<HyperlinkDialog>(window);
        var display = Display(dialog).Text; var address = Address(dialog).Text;
        Observe(Name(endnote, operation + "-cancel"), "dialog-open", window, editor, dialog);
        ClickDialog(dialog, accept: false); Pump();
        Observe(Name(endnote, operation + "-cancel"), "after-cancel-before-target", window, editor);
        (Snapshot(fixture.Document) == before).Should().BeTrue();
        editor.SelectedText.Should().Be("NOTE_TEXT"); window.Editor.SelectedText.Should().Be("BODY_LINK");
        window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        display.Should().Be("NOTE_TEXT");
        if (operation == "edit") address.Should().Be(NoteUrl);
    });

    [Theory]
    [InlineData(false, "switch")]
    [InlineData(true, "switch")]
    [InlineData(false, "replace")]
    [InlineData(true, "replace")]
    public Task DelayedLinkDialogCannotFollowAnotherNoteOrAnOwnerReplacement(bool endnote, string invalidation) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote, linkedNote: invalidation == "replace"); Load(window, fixture);
        var editor = OpenNote(window, endnote, 47); Select(window, editor, "NOTE_TEXT");
        var oldProjection = editor.Document; var oldNote = Owner(fixture.Document, endnote, 47);
        var oldNoteState = ParagraphSnapshot(Note(fixture.Document, endnote, 47));
        Observe(Name(endnote, invalidation), "before-ribbon-activation", window, editor);
        ClickRibbon(window, Command(invalidation == "switch" ? "insert" : "edit"));
        var dialog = Owned<HyperlinkDialog>(window);
        Observe(Name(endnote, invalidation), "dialog-open-before-invalidation", window, editor, dialog);
        Display(dialog).Text = "NOTE_TEXT"; Address(dialog).Text = NewUrl;
        if (invalidation == "switch")
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(!endnote, 48); window.UpdateLayout(); Pump();
            editor.Document.Should().NotBeSameAs(oldProjection);
        }
        else
        {
            // Replace the canonical owner without refreshing the pane/wrapper. A modal target must
            // validate the actual note object independently of a later UI refresh.
            var paragraph = CreateNoteParagraph("REPLACEMENT", fixture);
            if (endnote) fixture.Document.Endnotes[47] = new Endnote(47) { Content = { paragraph } };
            else fixture.Document.Footnotes[47] = new Footnote(47) { Content = { paragraph } };
            editor.Document.Should().BeSameAs(oldProjection);
        }
        var expected = Snapshot(fixture.Document); var oldWrapperState = Snapshot(oldProjection);
        var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        Observe(Name(endnote, invalidation), "invalidated-before-apply", window, editor, dialog);
        var clicked = dialog.IsVisible;
        if (clicked) ClickDialog(dialog, accept: true);
        else window.OwnedWindows.Should().NotContain(dialog);
        Pump(); Observe(Name(endnote, invalidation), "after-apply-before-target", window, editor);
        (Snapshot(fixture.Document) == expected).Should().BeTrue("the delayed action must refuse instead of editing any story");
        (Snapshot(oldProjection) == oldWrapperState).Should().BeTrue("the orphaned original projection must not be edited either");
        var originalContent = endnote ? ((Endnote)oldNote).Content : ((Footnote)oldNote).Content;
        (ParagraphSnapshot(originalContent.Single()) == oldNoteState).Should().BeTrue("the original owner content must remain unchanged");
        window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
        if (invalidation == "switch") Owner(fixture.Document, endnote, 47).Should().BeSameAs(oldNote);
        else Owner(fixture.Document, endnote, 47).Should().NotBeSameAs(oldNote);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BoundNoteLinkPrimitivesPreserveRawMarkerAndCharacterStylesIndependentlyOfShellRouting(bool endnote) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote, linkedNote: false); Load(window, fixture);
        var editor = OpenNote(window, endnote, 47);
        editor.SelectAll(); editor.SelectedText.Should().Be("23NOTE_TEXT tail");
        Paragraph Current() => Note(fixture.Document, endnote, 47);
        foreach (var operation in new[] { "insert", "edit", "tip", "remove" })
        {
            Select(window, editor, "NOTE_TEXT"); editor.GetSelectionFormatting().Run.FontSizePt.Should().Be(20);
            var before = Snapshot(fixture.Document); var raw = RawTarget(Current()); var unrelated = Snapshot(fixture.Document, Current());
            var oldUrl = Literal(Current(), "NOTE_TEXT").HyperlinkUrl;
            if (operation == "insert") editor.InsertHyperlink("NOTE_TEXT", NewUrl);
            else if (operation == "edit") editor.EditHyperlink(EditedUrl, "NOTE_TEXT");
            else if (operation == "tip") editor.SetHyperlinkTooltip(NewTip);
            else editor.RemoveHyperlink();
            Pump(); Observe(Name(endnote, "primitive-" + operation), "after-operation-before-target", window, editor);
            var url = operation == "remove" ? null : operation == "edit" ? EditedUrl : operation == "tip" ? oldUrl : NewUrl;
            var tip = operation == "tip" ? NewTip : null;
            AssertTarget(fixture, Current(), "NOTE_TEXT", url, tip, raw, unrelated);
            AssertOneHistoryStep(window, fixture, Current, "NOTE_TEXT", url, tip, raw, unrelated, before);
            AssertRoundTrip(fixture, url, tip);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CollapsedNoteLinkInsertionAfterTheDisplayedMarkerKeepsAdjacentLiteralAuthorship(bool endnote) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote, linkedNote: false); Load(window, fixture);
        var editor = OpenNote(window, endnote, 47); Select(window, editor, "NOTE_TEXT");
        Paragraph Current() => Note(fixture.Document, endnote, 47);
        var before = Snapshot(fixture.Document); var unrelated = Snapshot(fixture.Document, Current());
        var originalRuns = JsonSerializer.Serialize(Current().Runs.ToArray());
        var paragraphFormatting = Current().Formatting; var markFormatting = Current().MarkFormatting; var paragraphStyle = Current().StyleId;
        AssertMarker(Current(), fixture);
        editor.TryGetDisplaySelectionProjection(out var selectedParagraph, out var selected).Should().BeTrue();
        selectedParagraph.Should().BeSameAs(editor.Document.Blocks.Single());
        ParagraphSnapshot(selectedParagraph!).Should().Be(ParagraphSnapshot(Current()));
        selected.DisplayText.Should().Be("23NOTE_TEXT tail");
        selected.DisplayStart.Should().Be(2); selected.SelectedText.Should().Be("NOTE_TEXT");
        var selectedLiteral = selected.LiteralRanges.Should().ContainSingle().Which;
        selectedLiteral.ModelStart.Should().Be(0); selectedLiteral.ModelLength.Should().Be("NOTE_TEXT".Length);
        selectedLiteral.Span.SourceRun.StyleId.Should().Be("NoteTextCharacter");

        Send(Key.Left); editor.SelectedText.Should().BeEmpty();
        // There is no public collapsed-caret offset property. Probe the immediately following
        // character through the public selection projection, then collapse that selection again.
        Send(Key.Right, KeyModifiers.Shift); editor.SelectedText.Should().Be("N");
        editor.TryGetDisplaySelectionProjection(out var probeParagraph, out var probe).Should().BeTrue();
        probeParagraph.Should().BeSameAs(editor.Document.Blocks.Single());
        ParagraphSnapshot(probeParagraph!).Should().Be(ParagraphSnapshot(Current()));
        probe.DisplayStart.Should().Be(2); probe.DisplayEnd.Should().Be(3);
        probe.WholeAtomicRuns.Should().BeEmpty();
        var literal = probe.LiteralRanges.Should().ContainSingle().Which;
        literal.ModelStart.Should().Be(0); literal.ModelLength.Should().Be(1);
        literal.Span.SourceRun.StyleId.Should().Be("NoteTextCharacter");
        Send(Key.Left); editor.SelectedText.Should().BeEmpty();
        (Snapshot(fixture.Document) == before).Should().BeTrue("the public key probe only moves the caret");
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
        Observe(Name(endnote, "collapsed-primitive"), "proven-after-marker-before-insert", window, editor);
        editor.InsertHyperlink("inserted", NewUrl); Pump();
        Observe(Name(endnote, "collapsed-primitive"), "after-insert-before-target", window, editor);

        Current().PlainText.Should().Be("insertedNOTE_TEXT tail");
        Current().Runs.Should().HaveCount(4, "the marker, inserted link, original literal and tail retain their boundaries");
        AssertMarker(Current(), fixture);
        var inserted = Current().Runs[1]; inserted.Text.Should().Be("inserted");
        inserted.NoteReferenceMark.Should().BeNull(); inserted.HyperlinkUrl.Should().Be(NewUrl);
        inserted.HyperlinkAnchor.Should().BeNull(); inserted.HyperlinkTooltip.Should().BeNull();
        inserted.Formatting.Should().Be(fixture.Text, "typing after the marker uses the adjacent literal's 20pt raw formatting");
        inserted.StyleId.Should().Be("NoteTextCharacter");
        (JsonSerializer.Serialize(Current().Runs.Where(run => !ReferenceEquals(run, inserted)).ToArray()) == originalRuns)
            .Should().BeTrue("all pre-existing runs, including the 7pt marker and literal character styles, remain byte-for-byte metadata-equivalent");
        Current().Formatting.Should().BeEquivalentTo(paragraphFormatting, options => options.WithStrictOrdering());
        Current().MarkFormatting.Should().BeEquivalentTo(markFormatting, options => options.WithStrictOrdering());
        Current().StyleId.Should().Be(paragraphStyle);
        (Snapshot(fixture.Document, Current()) == unrelated).Should().BeTrue();
        Owner(fixture.Document, endnote, 47).Should().BeSameAs(fixture.NoteOwner);
        Owner(fixture.Document, endnote, 48).Should().BeSameAs(fixture.OtherOwner);
        var after = Snapshot(fixture.Document);
        window.Editor.Undo(); Pump(); (Snapshot(fixture.Document) == before).Should().BeTrue();
        window.Editor.Redo(); Pump(); (Snapshot(fixture.Document) == after).Should().BeTrue();
        AssertMarker(Current(), fixture); window.Editor.CanRedo.Should().BeFalse();

        void Send(Key key, KeyModifiers modifiers = KeyModifiers.None)
        {
            var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
            editor.RaiseEvent(args); args.Handled.Should().BeTrue(); Pump();
        }
    });

    private static void ShellStep(MainWindow window, Fixture fixture, DocumentView editor,
        Func<Paragraph> current, string word, string operation, string caseName)
    {
        Select(window, editor, word);
        var before = Snapshot(fixture.Document); var raw = RawTarget(current()); var unrelated = Snapshot(fixture.Document, current());
        var oldTip = Literal(current(), word).HyperlinkTooltip; var oldUrl = Literal(current(), word).HyperlinkUrl;
        Observe(caseName, "before-ribbon-activation", window, editor);
        ClickRibbon(window, Command(operation));
        string? seedDisplay = null, seedAddress = null, seedTip = null;
        if (operation == "tip")
        {
            var dialog = Owned<ScreenTipDialog>(window); var input = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            seedTip = input.Text;
            Observe(caseName, "tip-dialog-open", window, editor, dialog); input.Text = NewTip; ClickDialog(dialog, accept: true);
        }
        else if (operation != "remove")
        {
            var dialog = Owned<HyperlinkDialog>(window);
            seedDisplay = Display(dialog).Text; seedAddress = Address(dialog).Text;
            Observe(caseName, "link-dialog-open", window, editor, dialog);
            Display(dialog).Text = word; Address(dialog).Text = operation == "edit" ? EditedUrl : NewUrl;
            ClickDialog(dialog, accept: true);
        }
        Pump(); Observe(caseName, "after-command-before-target", window, editor);
        var url = operation == "remove" ? null : operation == "tip" ? oldUrl : operation == "edit" ? EditedUrl : NewUrl;
        var tip = operation == "remove" || operation == "insert" ? null : operation == "tip" ? NewTip : oldTip;
        AssertTarget(fixture, current(), word, url, tip, raw, unrelated);
        if (operation is "insert" or "edit") seedDisplay.Should().Be(word);
        if (operation == "edit") seedAddress.Should().Be(oldUrl);
        if (operation == "tip") seedTip.Should().Be(oldTip ?? string.Empty);
        AssertOneHistoryStep(window, fixture, current, word, url, tip, raw, unrelated, before);
    }

    private static void AssertOneHistoryStep(MainWindow window, Fixture fixture, Func<Paragraph> current,
        string word, string? url, string? tip, string raw, string unrelated, string before)
    {
        var after = Snapshot(fixture.Document); window.Editor.CanUndo.Should().BeTrue();
        window.Editor.Undo(); Pump(); (Snapshot(fixture.Document) == before).Should().BeTrue("one owner Undo restores the link operation only");
        window.Editor.Redo(); Pump(); (Snapshot(fixture.Document) == after).Should().BeTrue();
        AssertTarget(fixture, current(), word, url, tip, raw, unrelated);
    }

    private static void AssertTarget(Fixture fixture, Paragraph current, string word, string? url,
        string? tip, string raw, string unrelated)
    {
        var run = Literal(current, word); run.HyperlinkUrl.Should().Be(url); run.HyperlinkAnchor.Should().BeNull();
        run.HyperlinkTooltip.Should().Be(tip);
        (RawTarget(current) == raw).Should().BeTrue("only hyperlink properties may change; authored style, text, marker and formatting must survive");
        (Snapshot(fixture.Document, current) == unrelated).Should().BeTrue("all other body/note content and owner resources must remain unchanged");
        Owner(fixture.Document, fixture.Endnote, 47).Should().BeSameAs(fixture.NoteOwner);
        Owner(fixture.Document, fixture.Endnote, 48).Should().BeSameAs(fixture.OtherOwner);
        AssertMarker(Note(fixture.Document, fixture.Endnote, 47), fixture);
        AssertMarker(Note(fixture.Document, fixture.Endnote, 48), fixture);
    }

    private static void AssertRoundTrip(Fixture fixture, string? url, string? tip)
    {
        var before = Snapshot(fixture.Document);
        using var stream = new MemoryStream(); DocxWriter.Write(fixture.Document, stream); stream.Position = 0;
        var reopened = DocxReader.Read(stream); var paragraph = Note(reopened, fixture.Endnote, 47);
        var run = Literal(paragraph, "NOTE_TEXT"); run.HyperlinkUrl.Should().Be(url); run.HyperlinkTooltip.Should().Be(tip);
        run.StyleId.Should().Be("NoteTextCharacter"); run.Formatting.FontSizePt.Should().Be(20); run.Formatting.ColorHex.Should().Be("#235F91");
        var marker = paragraph.Runs.Should().ContainSingle(item => item.NoteReferenceMark != null).Which;
        marker.NoteReferenceMark.Should().Be(fixture.Kind); marker.Text.Should().BeEmpty(); marker.StyleId.Should().Be("MarkerCharacter");
        marker.Formatting.FontSizePt.Should().Be(7); marker.Formatting.ColorHex.Should().Be("#602B80");
        marker.Formatting.VerticalAlign.Should().Be(VerticalAlign.Superscript);
        (Snapshot(fixture.Document) == before).Should().BeTrue("public DOCX write/read must not mutate the accepted source");
    }

    private const string NoteUrl = "https://example.invalid/note";
    private sealed record Fixture(TextDocument Document, bool Endnote, NoteReferenceMarkKind Kind,
        RunFormatting Text, RunFormatting Marker, object NoteOwner, object OtherOwner);
    private static Fixture CreateDocument(bool endnote, bool linkedNote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var text = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var marker = DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        document.Styles.Add("MarkerCharacter", new DocumentStyle { Id = "MarkerCharacter", Name = "Marker character", Type = StyleType.Character, Run = marker });
        document.Styles.Add("NoteTextCharacter", new DocumentStyle { Id = "NoteTextCharacter", Name = "Note text", Type = StyleType.Character, Run = text });
        Paragraph BodyLink(string word, string url, string tip)
        {
            var paragraph = new Paragraph { MarkFormatting = text };
            paragraph.Runs.Add(new Run(word, text) { HyperlinkUrl = url, HyperlinkTooltip = tip });
            paragraph.Runs.Add(new Run(" tail", text with { Italic = true })); return paragraph;
        }
        document.Blocks.Add(BodyLink("BODY_LINK", "https://example.invalid/body", "Body tip"));
        document.Blocks.Add(BodyLink("SPLIT_LINK", "https://example.invalid/split", "Split tip"));
        var references = new Paragraph("references "); document.Blocks.Add(references);
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        var fixture = new Fixture(document, endnote, kind, text, marker, new object(), new object());
        foreach (var id in new[] { 47, 48 })
        {
            references.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id));
            var paragraph = CreateNoteParagraph(id == 47 ? "NOTE_TEXT" : "OTHER_NOTE", fixture);
            if (id == 47 && linkedNote) { paragraph.Runs[1].HyperlinkUrl = NoteUrl; paragraph.Runs[1].HyperlinkTooltip = "Note tip"; }
            if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { paragraph } });
            else document.Footnotes.Add(id, new Footnote(id) { Content = { paragraph } });
        }
        return fixture with { NoteOwner = Owner(document, endnote, 47), OtherOwner = Owner(document, endnote, 48) };
    }
    private static Paragraph CreateNoteParagraph(string word, Fixture fixture)
    {
        var paragraph = new Paragraph { MarkFormatting = fixture.Text };
        paragraph.Runs.Add(new Run(string.Empty, fixture.Marker) { NoteReferenceMark = fixture.Kind, StyleId = "MarkerCharacter" });
        paragraph.Runs.Add(new Run(word, fixture.Text) { StyleId = "NoteTextCharacter" });
        paragraph.Runs.Add(new Run(" tail", fixture.Text with { Italic = true })); return paragraph;
    }
    private static object Owner(TextDocument document, bool endnote, int id) => endnote ? document.Endnotes[id] : document.Footnotes[id];
    private static Paragraph Note(TextDocument document, bool endnote, int id) => (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single();
    private static Paragraph Body(TextDocument document, int index) => document.Blocks[index].Should().BeOfType<Paragraph>().Which;
    private static Run Literal(Paragraph paragraph, string word) => paragraph.Runs.Where(run => run.Text == word).Should().ContainSingle("the authored literal run must remain separate from its marker and tail").Which;
    private static void AssertMarker(Paragraph paragraph, Fixture fixture)
    {
        paragraph.Runs[0].NoteReferenceMark.Should().Be(fixture.Kind); paragraph.Runs[0].Text.Should().BeEmpty();
        paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter"); paragraph.Runs[0].Formatting.Should().Be(fixture.Marker);
        paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null);
    }

    private static string Command(string operation) => operation switch
    { "insert" => "freew.hyperlink", "edit" => "freew.edit-hyperlink", "tip" => "freew.hyperlink-tooltip", "remove" => "freew.remove-hyperlink", _ => throw new ArgumentOutOfRangeException(nameof(operation)) };
    private static string Name(bool endnote, string operation) => (endnote ? "endnote-" : "footnote-") + operation;
    private static string RawTarget(Paragraph paragraph) => JsonSerializer.Serialize(new
    {
        paragraph.Formatting, paragraph.MarkFormatting, paragraph.StyleId,
        runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark,
            run.FootnoteId, run.EndnoteId, run.CommentId, run.Revision, run.RevisionAuthor, run.RevisionDateXml, run.FormatRevision }).ToArray(),
    });
    private static object ParagraphState(Paragraph paragraph, Paragraph? omit = null) => ReferenceEquals(paragraph, omit)
        ? new { changedTarget = true } : (object)new { paragraph.Formatting, paragraph.MarkFormatting, paragraph.StyleId, runs = paragraph.Runs.ToArray() };
    private static string ParagraphSnapshot(Paragraph paragraph) => JsonSerializer.Serialize(ParagraphState(paragraph));
    private static string Snapshot(TextDocument document, Paragraph? omit = null) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<Paragraph>().Select(paragraph => ParagraphState(paragraph, omit)).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark, content = pair.Value.Content.Select(paragraph => ParagraphState(paragraph, omit)).ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark, content = pair.Value.Content.Select(paragraph => ParagraphState(paragraph, omit)).ToArray() }).ToArray(),
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(), document.DefaultRun, document.DefaultParagraph,
        document.FootnoteNumbering, document.EndnoteNumbering,
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }.Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });

    private static void Load(MainWindow window, Fixture fixture)
    {
        window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump();
        Select(window, window.Editor, "BODY_LINK"); window.Editor.IsCaretOnHyperlink().Should().BeTrue();
        window.Editor.CanUndo.Should().BeFalse();
    }
    private static DocumentView OpenNote(MainWindow window, bool endnote, int id)
    {
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(!endnote, id); window.UpdateLayout(); Pump();
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); editor.ShowRuler = false;
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); return editor;
    }
    private static void Select(MainWindow window, DocumentView editor, string word)
    {
        editor.FindNext(word).Should().BeTrue(); editor.SelectedText.Should().Be(word); Focus(window, editor);
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static DocumentView OpenSplit(MainWindow window)
    {
        SelectTab(window, "view", "W"); var button = window.GetVisualDescendants().OfType<ToggleButton>().Single(item => Equals(item.Tag, "freew.split-window") && item.IsVisible);
        button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); window.UpdateLayout(); Pump();
        var split = window.GetVisualDescendants().OfType<DocumentView>().Single(editor => !ReferenceEquals(editor, window.Editor) && editor.IsVisible);
        split.Document.Should().BeSameAs(window.Editor.Document); return split;
    }
    private static void ClickRibbon(MainWindow window, string command)
    {
        SelectTab(window, "insert", "N");
        if (window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(item => Equals(item.Tag, command) && item.IsVisible) is { } button)
        {
            TopLevel.GetTopLevel(button).Should().BeSameAs(window); button.IsEnabled.Should().BeTrue();
            button.Focus().Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            return;
        }
        var anchor = window.GetVisualDescendants().OfType<Button>()
            .Single(item => Equals(item.Tag, "collapsed:links") && item.IsVisible);
        TopLevel.GetTopLevel(anchor).Should().BeSameAs(window); anchor.IsEnabled.Should().BeTrue();
        anchor.Focus().Should().BeTrue();
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump();
        flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, command));
            item.IsVisible.Should().BeTrue(); item.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull();
            item.Focus().Should().BeTrue(); item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { flyout.Hide(); }
        Pump();
    }
    private static void SelectTab(MainWindow window, string id, string keyTip)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, id)));
        tabs.ApplyTemplate(); var items = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        items.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, keyTip).Should().BeTrue(); Pump(); window.UpdateLayout(); Pump();
        var selected = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id)); tabs.SelectedItem.Should().BeSameAs(selected);
        selected.Content.Should().BeAssignableTo<Control>().Which.IsVisible.Should().BeTrue();
    }
    private static T Owned<T>(MainWindow window) where T : Window
    {
        var dialog = window.OwnedWindows.OfType<T>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window); return dialog;
    }
    private static TextBox Display(HyperlinkDialog dialog) => dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.Parent is Grid && Grid.GetRow(box) == 0 && Grid.GetColumn(box) == 1);
    private static TextBox Address(HyperlinkDialog dialog) => dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.Parent is Grid && Grid.GetRow(box) == 1 && Grid.GetColumn(box) == 1);
    private static void ClickDialog(Window dialog, bool accept)
    {
        dialog.IsVisible.Should().BeTrue();
        var button = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance).Single(item => accept ? item.IsDefault : item.IsCancel);
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        dialog.IsVisible.Should().BeFalse();
    }
    private static void Observe(string caseName, string stage, MainWindow window, DocumentView editor, Window? dialog = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, caseName + "-hyperlink-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            caseName, stage, physicalInput = false, owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            current = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)), editor.SelectedText,
            bodySelection = window.Editor.SelectedText, focusedType = window.FocusManager!.GetFocusedElement()?.GetType().Name,
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo, dialogVisible = dialog?.IsVisible,
            display = dialog is HyperlinkDialog link && link.IsVisible ? Display(link).Text : null,
            address = dialog is HyperlinkDialog hyperlink && hyperlink.IsVisible ? Address(hyperlink).Text : null,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current ?? throw new InvalidOperationException("The normal Skia test app must be initialized.");
        var prior = application.Styles.ToArray(); var normal = prior; var fluent = new FluentTheme();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>(); application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            { Width = 1920, Height = 1100 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            normal = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray(); normal.Take(prior.Length).Should().Equal(prior);
            action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) { try { child.Close(); } catch (Exception error) { cleanup.Add(error); } }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Should().Equal(normal); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Hyperlink fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Hyperlink fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
