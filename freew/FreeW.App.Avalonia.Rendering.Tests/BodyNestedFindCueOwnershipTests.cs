using System.Text.Json;
using Avalonia.Headless;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedFindCueOwnershipTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChangedQueryCannotRetargetAStaleCueOrApplyThePreviousLeafsDelayedFont(bool replaceAncestor) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var first = new Paragraph("CHILDFIRST TOKEN"); var last = new Paragraph("CHILDLAST TOKEN");
            var after = new Paragraph("PARENTAFTER TOKEN");
            var child = CellTable(first, last); var root = CellTable(new Paragraph("PARENTBEFORE TOKEN"), after);
            var cell = root.Rows[0].Cells[0]; cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            view.FindNext(first.PlainText).Should().BeTrue(); var delayed = view.CaptureFontFormattingTarget();
            view.FindNext("CHILDFIRST TOKEN^pCHILDLAST TOKEN").Should().BeTrue(); view.FindNestedMatch.Should().NotBeNull();
            var called = false;
            view.TryExecuteFontFormatting(delayed, "Font", () => called = true).Should().BeFalse(); called.Should().BeFalse();
            Action restore;
            if (replaceAncestor)
            {
                var replacement = ((Table)DocumentModelCloner.CloneBlock(root, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
                replacement.NestedTables.Clear(); replacement.NestedTables.Add(child); root.Rows[0].Cells[0] = replacement;
                restore = () => root.Rows[0].Cells[0] = cell;
            }
            else { cell.NestedTableParagraphOffsets[0] = 0; restore = () => cell.NestedTableParagraphOffsets[0] = 1; }
            var snapshot = Snapshot(document);
            view.FindNext("TOKEN").Should().BeFalse(); view.SetFontColor("#A83B6A");
            Snapshot(document).Should().Be(snapshot); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            restore(); view.FindNext("TOKEN").Should().BeTrue();
            view.TryGetDisplaySelectionProjection(out var selected, out _).Should().BeTrue(); selected.Should().BeSameAs(after);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    private static Table CellTable(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
