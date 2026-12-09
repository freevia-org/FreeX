using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NotePendingPlainPasteTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PlainPasteUsesPendingRawFontAfterTheDisplayedNoteReferenceAndOneOwnerHistoryEntry(bool endnote) =>
        Session.Dispatch(() =>
        {
            const int id = 47;
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var body = new Paragraph("BODY_OWNER");
            body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id)); document.Blocks.Add(body);
            var options = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
            options.StartAt = 12; options.NumberFormat = NoteNumberFormat.Decimal;
            var rawMark = DocumentEmbeddedFontTests.Formatting() with
            { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
            var markerFormatting = DocumentEmbeddedFontTests.Formatting(true) with
            { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
            document.Styles["marker-character"] = new DocumentStyle
            { Id = "marker-character", Name = "Authored marker", Type = StyleType.Character, Run = markerFormatting };
            var marker = new Run(string.Empty, markerFormatting)
            {
                NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote,
                StyleId = "marker-character",
            };
            var paragraph = new Paragraph { MarkFormatting = rawMark, Runs = { marker } };
            if (endnote) document.Endnotes[id] = new Endnote(id) { Content = { paragraph } };
            else document.Footnotes[id] = new Footnote(id) { Content = { paragraph } };
            document.Footnotes[900] = new Footnote(900, "OTHER_FOOTNOTE");
            document.Endnotes[901] = new Endnote(901, "OTHER_ENDNOTE");
            using var owner = new DocumentView { Height = 350 }; owner.LoadDocument(document);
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
                draft.IsVisible.Should().BeTrue(); draft.IsLiveNoteBindingCurrent.Should().BeTrue();
                draft.Document.Blocks.Single().Should().BeSameAs(paragraph);
                var dormant = JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] });
                var catalog = JsonSerializer.Serialize(document.Styles);
                draft.ShowRuler = false;
                var initialGlyphs = NoteReferenceMarkPaintingTests.Glyphs(draft.Render);
                string.Concat(initialGlyphs.Select(run => run.Text)).Should().Be("12");
                draft.CanUndo.Should().BeFalse(); AssertSource("");

                draft.InsertText("X"); AssertSource("X");
                paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
                draft.FindNext("X").Should().BeTrue(); draft.SelectedText.Should().Be("X");
                var end = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End };
                draft.RaiseEvent(end); end.Handled.Should().BeTrue(); draft.SelectedText.Should().BeEmpty();
                draft.GetCaretFormatting().Run.FontSizePt.Should().Be(20);
                var target = draft.CaptureFontFormattingTarget();
                draft.TryExecuteFontFormatting(target, "Font", () => draft.SetSelectionFontSize(28)).Should().BeTrue();
                AssertSource("X"); paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);

                draft.PastePlainText("P").Should().BeTrue(); AssertPasted();
                // Paste is one owner gesture: one Undo restores X, and the next removes only the initial typing.
                owner.CanUndo.Should().BeTrue(); owner.Undo(); AssertSource("X");
                paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
                owner.CanRedo.Should().BeTrue(); owner.Redo(); AssertPasted();
                owner.Undo(); AssertSource("X"); owner.Undo(); AssertSource(""); owner.CanUndo.Should().BeFalse();
                owner.Redo(); AssertSource("X"); owner.Redo(); AssertPasted(); owner.CanRedo.Should().BeFalse();

                void AssertPasted()
                {
                    AssertSource("XP");
                    paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
                    var pasted = paragraph.Runs.Single(run => run.Text == "P");
                    pasted.Formatting.Should().Be(rawMark with { FontSizePt = 28 }); pasted.StyleId.Should().BeNull();
                }
                void AssertSource(string text)
                {
                    draft.Document.Blocks.Single().Should().BeSameAs(paragraph);
                    (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single().Should().BeSameAs(paragraph);
                    paragraph.PlainText.Should().Be(text); paragraph.MarkFormatting.Should().Be(rawMark);
                    var actual = paragraph.Runs.Single(run => run.NoteReferenceMark is not null);
                    actual.Text.Should().BeEmpty(); actual.Formatting.Should().Be(markerFormatting);
                    actual.StyleId.Should().Be("marker-character");
                    actual.NoteReferenceMark.Should().Be(endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
                    JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] }).Should().Be(dormant);
                    JsonSerializer.Serialize(document.Styles).Should().Be(catalog);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
}
