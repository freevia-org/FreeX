using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteReferenceMarkDraftInitialEntryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OpeningLiveNoteTypesAfterItsAuthoredLeadingMarkerWithoutReorderingIt(bool endnote) => Session.Dispatch(() =>
    {
        const int id = 47;
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY_OWNER");
        body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id)); document.Blocks.Add(body);
        var options = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        options.StartAt = 3; options.NumberFormat = NoteNumberFormat.Decimal;
        var rawMark = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var markerFormat = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        var marker = new Run(string.Empty, markerFormat)
        { NoteReferenceMark = kind, StyleId = "MarkerCharacter" };
        document.Styles["MarkerCharacter"] = new DocumentStyle
        { Id = "MarkerCharacter", Name = "Marker character", Type = StyleType.Character, Run = markerFormat };
        var note = new Paragraph { MarkFormatting = rawMark }; note.Runs.Add(marker);
        if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { note } });
        else document.Footnotes.Add(id, new Footnote(id) { Content = { note } });
        var regularHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false));
        var boldHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, true));
        document.Footnotes[900] = new Footnote(900, "OTHER_FOOTNOTE");
        document.Endnotes[901] = new Endnote(901, "OTHER_ENDNOTE");
        var bodyPlainTextBefore = body.PlainText;
        var unrelatedBefore = JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] });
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
            draft.IsVisible.Should().BeTrue(); draft.IsEnabled.Should().BeTrue(); draft.ShowRuler = false;
            TopLevel.GetTopLevel(draft).Should().BeSameAs(window);
            draft.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(draft);
            var paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
            AssertOrder(paragraph, string.Empty); AssertAccepted();
            draft.GetCaretFormatting().Run.FontSizePt.Should().Be(20);
            var before = NoteReferenceMarkPaintingTests.Glyphs(draft.Render);

            // Deliberately do not move the caret: this is the normal note-pane entry point.
            draft.InsertText("X");
            paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
            var after = NoteReferenceMarkPaintingTests.Glyphs(draft.Render);
            Observe(new
            {
                endnote, before = Scalars(before), after = Scalars(after),
                nativeText = string.Concat(after.Select(run => run.Text)),
                paragraph.MarkFormatting,
                runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark }),
            });
            AssertAccepted();
            string.Concat(before.Select(run => run.Text)).Should().Be("3");
            before.All(run => run.NonzeroGlyphs && run.FontHash == boldHash).Should().BeTrue();
            paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
            paragraph.Runs.Single(run => run.Text == "X").StyleId.Should().BeNull();
            after.Any(run => run.Text == "X" && run.NonzeroGlyphs && run.FontHash == regularHash
                && Math.Abs(run.EmSizeDip - 20 * 4d / 3) < .0001).Should().BeTrue();

            // The marker remains authored first; neither text nor displayed digits are rewritten.
            AssertOrder(paragraph, "X");
            string.Concat(after.Select(run => run.Text)).Should().Be("3X");
            draft.Undo(); AssertOrder(draft.Document.Blocks.OfType<Paragraph>().Single(), string.Empty); AssertAccepted();
            draft.Redo(); AssertOrder(draft.Document.Blocks.OfType<Paragraph>().Single(), "X"); AssertAccepted();
            AssertOrder(Content().Single(), "X");
            owner.CanUndo.Should().BeTrue(); owner.Undo(); AssertOrder(Content().Single(), string.Empty); AssertAccepted();
            owner.Redo(); AssertOrder(Content().Single(), "X"); AssertAccepted();
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)).Should().Be(regularHash);
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, true)).Should().Be(boldHash);

            List<Paragraph> Content() => endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content;
            void AssertAccepted()
            {
                Content().Should().BeEquivalentTo(draft.Document.Blocks.Cast<Paragraph>().ToArray(),
                    options => options.WithStrictOrdering(), "the live owner accepts every note edit immediately");
                Content().Should().OnlyContain(current => current.MarkFormatting == rawMark);
                foreach (var current in Content()) AssertOrder(current, current.PlainText);
                body.PlainText.Should().Be(bodyPlainTextBefore);
                JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] })
                    .Should().Be(unrelatedBefore);
                document.Footnotes[900].PlainText.Should().Be("OTHER_FOOTNOTE");
                document.Endnotes[901].PlainText.Should().Be("OTHER_ENDNOTE");
                pane.GetVisualDescendants().OfType<Button>()
                    .Should().NotContain(button => button.IsVisible && Equals(button.Content, FreeWUiTextCatalog.NotesApply));
            }
            void AssertOrder(Paragraph current, string text)
            {
                current.PlainText.Should().Be(text); current.MarkFormatting.Should().Be(rawMark);
                current.Runs.Should().HaveCount(text.Length == 0 ? 1 : 2);
                current.Runs[0].NoteReferenceMark.Should().Be(kind);
                current.Runs[0].Text.Should().BeEmpty(); current.Runs[0].Formatting.Should().Be(markerFormat);
                current.Runs[0].StyleId.Should().Be("MarkerCharacter");
                if (text.Length == 0) return;
                current.Runs[1].Text.Should().Be(text); current.Runs[1].Formatting.Should().Be(rawMark);
                current.Runs[1].NoteReferenceMark.Should().BeNull(); current.Runs[1].StyleId.Should().BeNull();
            }
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static object[] Scalars(IEnumerable<NoteReferenceMarkPaintingTests.Painted> runs) => runs.Select(run => (object)new
    {
        run.Text, run.Color, run.OriginX, run.OriginY, run.AdvanceEndX, run.AdvanceEndY,
        run.EmSizeDip, run.FontHash, run.NonzeroGlyphs,
    }).ToArray();

    private static void Observe(object data)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var endnote = JsonSerializer.SerializeToElement(data).GetProperty("endnote").GetBoolean();
        File.WriteAllText(Path.Combine(directory, (endnote ? "endnote" : "footnote") + "-initial-entry.json"),
            JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }
}
