using System.Text.Json;
using Avalonia.Headless;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedFindCueTransitionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task SpanningCueClearsTheOldNativeLeafAndResumesAtTheActualSpanEndpoint() =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var before = new Paragraph("PARENTBEFORE TOKEN"); var after = new Paragraph("PARENTAFTER TOKEN");
            var first = new Paragraph("CHILDFIRST TOKEN"); var last = new Paragraph("CHILDLAST TOKEN");
            var child = CellTable(first, last); var root = CellTable(before, after);
            root.Rows[0].Cells[0].NestedTables.Add(child);
            root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            var snapshot = Snapshot(document);
            view.FindNext(first.PlainText).Should().BeTrue();
            view.TryGetDisplaySelectionProjection(out var selected, out _).Should().BeTrue(); selected.Should().BeSameAs(first);
            view.FindNext("CHILDFIRST TOKEN^pCHILDLAST TOKEN").Should().BeTrue();
            view.FindNestedMatch.Should().NotBeNull();
            view.FindNestedMatch!.SourceFirstParagraph.Should().BeSameAs(first);
            view.FindNestedMatch.SourceLastParagraph.Should().BeSameAs(last);
            // The legacy spanning cue has no native selection or formatting authority. In particular
            // it must not inherit the previous single leaf's source, range, or delayed Font command.
            view.TryGetDisplaySelectionProjection(out _, out _).Should().BeFalse();
            view.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
            view.CanOpenFontDialogForCurrentTextTarget().Should().BeFalse();
            var called = false;
            view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => called = true).Should().BeFalse();
            called.Should().BeFalse(); view.SetFontColor("#A83B6A");
            Snapshot(document).Should().Be(snapshot); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            view.FindNext("TOKEN").Should().BeTrue();
            view.TryGetDisplaySelectionProjection(out selected, out _).Should().BeTrue(); selected.Should().BeSameAs(after);
            view.SelectedText.Should().Be("TOKEN"); view.FindNestedMatch.Should().BeNull();
            Snapshot(document).Should().Be(snapshot); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    private static Table CellTable(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
