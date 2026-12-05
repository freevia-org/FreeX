using System.Text.Json;
using Avalonia.Headless;
using FreeW.Core.Model;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyIndependentOffsetRectangleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RectangleFormattingUsesIndependentHintOrderAndOriginalOwnerHistory(bool explicitZero) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var untouched = new Paragraph("OUTSIDE"); document.Blocks.Add(untouched);
            var root = Table.Create(1, 2); root.AutoFit = AutoFitMode.Fixed; root.ColumnWidthsPt.Clear(); root.ColumnWidthsPt.AddRange([180, 180]);
            var parent = root.Rows[0].Cells[0]; parent.Paragraphs.Clear();
            var before = new Paragraph("PARENTBEFORE"); var after = new Paragraph("PARENTAFTER"); parent.Paragraphs.AddRange([before, after]);
            var first = Table.Create(1, 1); var second = Table.Create(1, 1);
            var firstSource = new Paragraph("FIRSTCHILD"); var secondSource = new Paragraph("SECONDCHILD");
            first.Rows[0].Cells[0].Paragraphs.Clear(); first.Rows[0].Cells[0].Paragraphs.Add(firstSource);
            second.Rows[0].Cells[0].Paragraphs.Clear(); second.Rows[0].Cells[0].Paragraphs.Add(secondSource);
            parent.NestedTables.AddRange([first, second]); var hints = explicitZero ? new[] { 1, 0 } : new[] { 1 };
            parent.NestedTableParagraphOffsets.AddRange(hints);
            var sibling = new Paragraph("SELECTEDSIBLING"); root.Rows[0].Cells[1].Paragraphs.Clear(); root.Rows[0].Cells[1].Paragraphs.Add(sibling);
            document.Blocks.Add(root);
            // Actual complete-cell rectangle order: independent childhint0, directp0, childhint1, directp1, nextcell.
            var selected = new[] { secondSource, before, firstSource, after, sibling };
            var formats = selected.Select(p => p.Formatting).ToArray(); var raw = selected.Select(p => JsonSerializer.Serialize(p.Runs)).ToArray();
            var outside = JsonSerializer.Serialize(untouched); var original = Snapshot(document);
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            view.SetCellBlockSelection(1, 0, 0, 0, 1); view.CanFormatParagraphSelection.Should().BeTrue();
            view.SetAlignment(TextAlignment.Center);
            selected.Select(p => p.Formatting).Should().Equal(formats.Select(f => f with { Alignment = TextAlignment.Center, AlignmentIsSet = true }));
            selected.Select(p => JsonSerializer.Serialize(p.Runs)).Should().Equal(raw); JsonSerializer.Serialize(untouched).Should().Be(outside);
            parent.NestedTableParagraphOffsets.Should().Equal(hints); var aligned = Snapshot(document);
            view.Undo(); Snapshot(document).Should().Be(original); view.CanUndo.Should().BeFalse();
            view.Redo(); Snapshot(document).Should().Be(aligned); view.CanRedo.Should().BeFalse();
            view.Undo(); Snapshot(document).Should().Be(original);
            view.SetCellBlockSelection(1, 0, 0, 0, 1); view.ToggleList(ListKind.Number);
            selected.Select(p => p.Formatting.ListKind).Should().OnlyContain(kind => kind == ListKind.Number);
            selected.Select(p => p.Formatting.ListStartOverride).Should().Equal(new int?[] { 1, null, null, null, null });
            selected.Select(p => JsonSerializer.Serialize(p.Runs)).Should().Equal(raw); JsonSerializer.Serialize(untouched).Should().Be(outside);
            parent.NestedTables.Should().Equal(first, second); parent.NestedTableParagraphOffsets.Should().Equal(hints);
            second.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(secondSource); var numbered = Snapshot(document);
            view.Undo(); Snapshot(document).Should().Be(original); view.CanUndo.Should().BeFalse();
            view.Redo(); Snapshot(document).Should().Be(numbered); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
