using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class FontParagraphMarkInsertionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AuthoredEmptyCellParagraphMarkSuppliesFormattingAfterReenteringTheCell(bool hasEmptyRun) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var paragraph = new Paragraph();
            var initial = DocumentEmbeddedFontTests.Formatting() with
            {
                ColorHex = "#7632A4", KerningMinSizePt = 0,
                TextEffects = new RunTextEffects { Glow = "opaque source glow" },
            };
            if (hasEmptyRun) paragraph.Runs.Add(new Run(string.Empty, initial));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            document.Blocks.Add(table);
            using var view = new DocumentView();
            view.LoadDocument(document); view.Measure(new Size(816, 1000)); view.Arrange(new Rect(0, 0, 816, 1000));
            view.SetCellBlockSelection(0, 0, 0, 0, 0);
            view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () =>
            {
                view.SetSelectionFontSize(20);
                view.ApplyTextEffectFormatting(formatting => formatting with
                {
                    TextEffects = formatting.TextEffects.WithContextualAlternates(true),
                });
            }).Should().BeTrue();
            paragraph.MarkFormatting!.FontSizePt.Should().Be(20);
            paragraph.MarkFormatting.TextEffects.GetContextualAlternates().Should().BeTrue();
            // Reload the authored model to clear transient selection and pending formatting.
            // Subsequent typing must inherit the persisted mark, not a dialog's pending cache.
            view.LoadDocument(document); view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.InsertText("X");
            var inserted = paragraph.Runs.Single(run => run.Text == "X");
            inserted.Formatting.FontSizePt.Should().Be(20);
            inserted.Formatting.TextEffects.GetContextualAlternates().Should().BeTrue();
            if (hasEmptyRun)
                inserted.Formatting.Should().Be(initial with
                {
                    FontSizePt = 20,
                    TextEffects = initial.TextEffects.WithContextualAlternates(true),
                }, "authoring the empty mark must preserve its existing literal typing format");
            view.Undo(); paragraph.PlainText.Should().BeEmpty();
            paragraph.MarkFormatting.FontSizePt.Should().Be(20);
            view.Redo(); paragraph.Runs.Single(run => run.Text == "X").Formatting.FontSizePt.Should().Be(20);
        }, CancellationToken.None);
}
