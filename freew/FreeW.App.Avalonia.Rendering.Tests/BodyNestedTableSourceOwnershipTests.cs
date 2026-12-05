using System.Text.Json;
using Avalonia.Headless;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedTableSourceOwnershipTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CapturedFindSelectionCannotRetargetAReplacedAncestorOrChangedOffset(bool offset) =>
        Session.Dispatch(() =>
        {
            var f = Create(); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            view.FindNext("CHILDTOKEN").Should().BeTrue(); view.SelectedText.Should().Be("CHILDTOKEN");
            view.TryGetDisplaySelectionProjection(out var selected, out _).Should().BeTrue(); selected.Should().BeSameAs(f.Source);
            var restore = ReplaceAncestor(f, offset); var before = Snapshot(f.Document); var raw = JsonSerializer.Serialize(f.Source);
            view.InsertText("FOREIGN");
            Snapshot(f.Document).Should().Be(before); JsonSerializer.Serialize(f.Source).Should().Be(raw);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            restore(); view.InsertText("ACCEPTED"); f.Source.PlainText.Should().Be("ACCEPTED");
            view.Undo(); f.Source.PlainText.Should().Be("CHILDTOKEN"); view.SelectedText.Should().Be("CHILDTOKEN");
        }, CancellationToken.None);

    [Fact]
    public Task AcceptedNestedHistoryRefusesAnEqualDataAncestorBeforeUndoAndRedo() =>
        Session.Dispatch(() =>
        {
            var f = Create(); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            var before = Snapshot(f.Document);
            view.FindNext("CHILDTOKEN").Should().BeTrue(); view.InsertText("ACCEPTED");
            var after = Snapshot(f.Document);
            var restore = ReplaceAncestor(f, false); Snapshot(f.Document).Should().Be(after);
            Action undo = view.Undo; undo.Should().Throw<InvalidOperationException>();
            Snapshot(f.Document).Should().Be(after); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            restore(); view.Undo(); Snapshot(f.Document).Should().Be(before);
            view.SelectedText.Should().Be("CHILDTOKEN");
            restore = ReplaceAncestor(f, false); Snapshot(f.Document).Should().Be(before);
            Action redo = view.Redo; redo.Should().Throw<InvalidOperationException>();
            Snapshot(f.Document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            restore(); view.Redo(); Snapshot(f.Document).Should().Be(after);
            f.Child.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(f.Source);
        }, CancellationToken.None);

    [Fact]
    public Task PublicReplaceNextUsesTheSelectedCanonicalLeafAndOneOwnerHistoryEntry() =>
        Session.Dispatch(() =>
        {
            var f = Create(); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            var root = f.Root; var row = root.Rows[0]; var cell = row.Cells[0];
            var before = Snapshot(f.Document);
            view.FindNext("CHILDTOKEN").Should().BeTrue();
            view.ReplaceNext("CHILDTOKEN", "REPLACED");
            f.Source.PlainText.Should().Be("REPLACED"); var after = Snapshot(f.Document);
            f.Document.Blocks[0].Should().BeSameAs(root); root.Rows[0].Should().BeSameAs(row);
            row.Cells[0].Should().BeSameAs(cell); cell.NestedTables[0].Should().BeSameAs(f.Child);
            f.Child.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(f.Source);
            view.CanUndo.Should().BeTrue(); view.Undo(); Snapshot(f.Document).Should().Be(before);
            view.SelectedText.Should().Be("CHILDTOKEN"); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            view.Redo(); Snapshot(f.Document).Should().Be(after); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Root, Table Child, Paragraph Source);
    private static Fixture Create()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var root = Table.Create(1, 1); root.AutoFit = AutoFitMode.Fixed; root.ColumnWidthsPt.Clear(); root.ColumnWidthsPt.Add(360);
        var parent = root.Rows[0].Cells[0]; parent.Paragraphs.Clear();
        parent.Paragraphs.Add(new Paragraph("OUTERBEFORE")); parent.Paragraphs.Add(new Paragraph("OUTERAFTER"));
        var child = Table.Create(1, 1); child.AutoFit = AutoFitMode.Fixed; child.ColumnWidthsPt.Clear(); child.ColumnWidthsPt.Add(240);
        var source = new Paragraph("CHILDTOKEN"); source.BookmarkNames.Add("source-mark");
        child.Rows[0].Cells[0].Paragraphs.Clear(); child.Rows[0].Cells[0].Paragraphs.Add(source);
        parent.NestedTables.Add(child); parent.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        return new(document, root, child, source);
    }
    private static Action ReplaceAncestor(Fixture f, bool offset)
    {
        var parent = f.Root.Rows[0].Cells[0];
        if (offset)
        {
            parent.NestedTableParagraphOffsets[0] = 0;
            return () => parent.NestedTableParagraphOffsets[0] = 1;
        }
        var replacement = ((Table)DocumentModelCloner.CloneBlock(f.Root, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
        replacement.NestedTables.Clear(); replacement.NestedTables.Add(f.Child);
        f.Root.Rows[0].Cells[0] = replacement;
        return () => f.Root.Rows[0].Cells[0] = parent;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
