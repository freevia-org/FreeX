using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteReferenceMarkDraftTypingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualNotePaneDraftTypesFromRawParagraphMarkAndPreservesTypedMarkerThroughLiveOwnerHistory(bool endnote) =>
        Session.Dispatch(() =>
        {
            const int id = 47;
            var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear();
            var body = new Paragraph("BODY_OWNER");
            body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id)); source.Blocks.Add(body);
            var options = endnote ? source.EndnoteNumbering : source.FootnoteNumbering;
            options.StartAt = 3; options.NumberFormat = NoteNumberFormat.Decimal;
            var rawMark = DocumentEmbeddedFontTests.Formatting() with
            { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
            var markerFormatting = DocumentEmbeddedFontTests.Formatting(true) with
            { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
            source.Styles["marker-character"] = new DocumentStyle
            { Id = "marker-character", Name = "Authored marker", Type = StyleType.Character, Run = markerFormatting };
            var marker = new Run(string.Empty, markerFormatting)
            {
                NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote,
                StyleId = "marker-character",
            };
            var note = new Paragraph { MarkFormatting = rawMark }; note.Runs.Add(marker);
            if (endnote) source.Endnotes.Add(id, new Endnote(id) { Content = { note } });
            else source.Footnotes.Add(id, new Footnote(id) { Content = { note } });
            source.Footnotes[900] = new Footnote(900, "OTHER_FOOTNOTE");
            source.Endnotes[901] = new Endnote(901, "OTHER_ENDNOTE");
            var bodyPlainTextBefore = body.PlainText;
            var unrelatedBefore = JsonSerializer.Serialize(new { body, footnote = source.Footnotes[900], endnote = source.Endnotes[901] });
            var font = source.EmbeddedFonts.Single();
            var regularHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(source, false));
            using var owner = new DocumentView { Height = 350 };
            owner.LoadDocument(source);
            var pane = new NotesPane(owner);
            var window = new Window
            {
                Width = 900, Height = 750, WindowState = WindowState.Normal, ShowActivated = false,
                Content = new StackPanel { Orientation = Orientation.Vertical, Children = { owner, pane } },
            };
            window.Styles.Add(new FluentTheme());
            try
            {
                window.Show(); pane.ShowAndSelect(!endnote, id); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
                draft.IsVisible.Should().BeTrue(); draft.IsEnabled.Should().BeTrue();
                var paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
                var draftMarker = paragraph.Runs.Single(run => run.NoteReferenceMark is not null);
                draftMarker.Should().BeSameAs(marker,
                    "the live projection starts with the accepted note run rather than a detached draft");
                draftMarker.Text.Should().BeEmpty(); draftMarker.Formatting.Should().Be(markerFormatting);
                draftMarker.StyleId.Should().Be("marker-character"); paragraph.MarkFormatting.Should().Be(rawMark);
                paragraph.PlainText.Should().BeEmpty(); draft.CanUndo.Should().BeFalse();
                draft.ShowRuler = false;
                var initialGlyphs = NoteReferenceMarkPaintingTests.Glyphs(draft.Render);
                Observe("initial-display", new { endnote, glyphs = initialGlyphs, sourceRuns = Runs(note) });
                AssertAccepted();

                // This is the actual NotesPane body-editor input path, not Story.TypingRun alone.
                draft.InsertText("X");
                paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
                Observe("first-input", new { endnote, runs = Runs(paragraph), paragraph.MarkFormatting,
                    draft.CanUndo, draft.CanRedo, sourceRuns = Runs(note) });
                AssertAccepted();
                var typed = paragraph.Runs.Single(run => run.Text == "X");
                typed.Formatting.Should().Be(rawMark,
                    "an empty note-side anchor is not the next character's seven-point superscript prototype");
                typed.StyleId.Should().BeNull("the marker character-style identity must not leak into literal input");
                AssertDraftMarker(paragraph);
                draft.CanUndo.Should().BeTrue(); draft.Undo();
                paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
                paragraph.PlainText.Should().BeEmpty(); paragraph.MarkFormatting.Should().Be(rawMark);
                AssertDraftMarker(paragraph); AssertAccepted(); draft.Redo();
                paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
                paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
                AssertDraftMarker(paragraph);

                // Establish an unambiguous nonempty body insertion target. This separate pending
                // control must not prescribe an empty paragraph's authored-mark Font slot policy.
                draft.FindNext("X").Should().BeTrue(); draft.SelectedText.Should().Be("X");
                var end = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End };
                draft.RaiseEvent(end); end.Handled.Should().BeTrue();
                draft.SelectedText.Should().BeEmpty(); paragraph.PlainText.Should().Be("X");
                draft.GetCaretFormatting().Run.FontSizePt.Should().Be(20);
                var target = draft.CaptureFontFormattingTarget();
                draft.TryExecuteFontFormatting(target, "Font", () => draft.SetSelectionFontSize(28)).Should().BeTrue();
                paragraph.MarkFormatting.Should().Be(rawMark);
                paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark); AssertAccepted();
                draft.InsertText("P");
                paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
                Observe("pending-input", new { endnote, runs = Runs(paragraph), paragraph.MarkFormatting });
                paragraph.PlainText.Should().Be("XP");
                paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
                paragraph.Runs.Single(run => run.Text == "P").Formatting.Should().Be(rawMark with { FontSizePt = 28 });
                AssertDraftMarker(paragraph); AssertAccepted();
                var applied = (endnote ? source.Endnotes[id].Content : source.Footnotes[id].Content).Single();
                applied.PlainText.Should().Be("XP");
                AssertDraftMarker(applied);
                applied.Runs.Single(run => run.Text == "P").Formatting.Should().Be(rawMark with { FontSizePt = 28 });
                applied.MarkFormatting.Should().Be(rawMark);
                owner.CanUndo.Should().BeTrue(); owner.Undo();
                var undone = (endnote ? source.Endnotes[id].Content : source.Footnotes[id].Content).Single();
                undone.PlainText.Should().Be("X"); AssertDraftMarker(undone); AssertAccepted();
                owner.Undo(); Content().Single().PlainText.Should().BeEmpty(); AssertAccepted();
                owner.Redo(); Content().Single().PlainText.Should().Be("X"); AssertAccepted();
                owner.Redo();
                var redone = (endnote ? source.Endnotes[id].Content : source.Footnotes[id].Content).Single();
                redone.PlainText.Should().Be("XP"); AssertDraftMarker(redone); AssertAccepted();
                source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);
                source.EmbeddedFonts.Should().ContainSingle().Which.Should().BeSameAs(font);
                DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(source, false)).Should().Be(regularHash);
                // This display assertion is deliberately after the real input/history checks: the
                // initial glyph observations still diagnose context loss if an earlier input RED stops us.
                string.Concat(initialGlyphs.Select(run => run.Text)).Should().Be("3");
                initialGlyphs.Should().OnlyContain(run => run.NonzeroGlyphs && run.Color == Color.Parse("#602B80"));

                List<Paragraph> Content() => endnote ? source.Endnotes[id].Content : source.Footnotes[id].Content;

                void AssertDraftMarker(Paragraph current)
                {
                    var actual = current.Runs.Single(run => run.NoteReferenceMark is not null);
                    actual.NoteReferenceMark.Should().Be(endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
                    actual.Text.Should().BeEmpty(); actual.Formatting.Should().Be(markerFormatting);
                    actual.StyleId.Should().Be("marker-character");
                }

                void AssertAccepted()
                {
                    Content().Should().BeEquivalentTo(draft.Document.Blocks.Cast<Paragraph>().ToArray(),
                        options => options.WithStrictOrdering(), "the live owner accepts every note edit immediately");
                    Content().Should().OnlyContain(current => current.MarkFormatting == rawMark);
                    foreach (var current in Content()) AssertDraftMarker(current);
                    body.PlainText.Should().Be(bodyPlainTextBefore);
                    JsonSerializer.Serialize(new { body, footnote = source.Footnotes[900], endnote = source.Endnotes[901] })
                        .Should().Be(unrelatedBefore);
                    source.Footnotes[900].PlainText.Should().Be("OTHER_FOOTNOTE");
                    source.Endnotes[901].PlainText.Should().Be("OTHER_ENDNOTE");
                    pane.GetVisualDescendants().OfType<Button>()
                        .Should().NotContain(button => button.IsVisible && Equals(button.Content, FreeWUiTextCatalog.NotesApply));
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static object[] Runs(Paragraph paragraph) => paragraph.Runs.Select(run => (object)new
    { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark }).ToArray();

    private static void Observe(string stage, object data)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        // A separate file per kind/stage keeps each reached assertion boundary inspectable.
        var element = JsonSerializer.SerializeToElement(data);
        var kind = element.GetProperty("endnote").GetBoolean() ? "endnote" : "footnote";
        File.WriteAllText(Path.Combine(directory, kind + "-draft-" + stage + ".json"),
            JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }
}
