using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedRichStructuralEditingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static RunFormatting Format => DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public Task PublicReplaceAllSplitOrJoinKeepsRawChildBoundaryAndActualPaintOrder(int ancestorDepth, bool join) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var edited = CellTable(join ? [P("LEFT"), P("RIGHT"), P("AFTER")] : [P("LEFT|RIGHT"), P("AFTER")]);
        var rawOwner = edited.Rows[0].Cells[0]; rawOwner.NestedTables.Add(CellTable(P("NESTED")));
        rawOwner.NestedTableParagraphOffsets.Add(join ? 2 : 1);
        var root = ancestorDepth == 0 ? edited : Around(edited, "OUTERBEFORE", "OUTERAFTER"); document.Blocks.Add(root);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var before = Snapshot(document); var raw = JsonSerializer.Serialize(rawOwner);
        BodyTableGlyphPdfSaveTests.Capture(view.Render).Text.Should().Be(ancestorDepth == 0
            ? (join ? "LEFTRIGHTNESTEDAFTER" : "LEFT|RIGHTNESTEDAFTER")
            : (join ? "OUTERBEFORELEFTRIGHTNESTEDAFTEROUTERAFTER" : "OUTERBEFORELEFT|RIGHTNESTEDAFTEROUTERAFTER"));
        view.ReplaceAll(join ? "LEFT^pRIGHT" : "|", join ? "JOINED" : "^p").Should().Be(1);
        AssertResult(); var after = Snapshot(document);
        JsonSerializer.Serialize(rawOwner).Should().Be(raw, "the planned clone cannot rewrite the undo graph");
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
        view.Undo(); Snapshot(document).Should().Be(before); document.Blocks[0].Should().BeSameAs(root);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        view.Redo(); Snapshot(document).Should().Be(after); AssertResult(); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();

        void AssertResult()
        {
            var current = (Table)document.Blocks[0];
            if (ancestorDepth == 1)
            {
                current.Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1);
                current = current.Rows[0].Cells[0].NestedTables[0];
            }
            var owner = current.Rows[0].Cells[0];
            owner.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(join ? new[] { "JOINED", "AFTER" } : new[] { "LEFT", "RIGHT", "AFTER" });
            owner.NestedTableParagraphOffsets.Should().Equal(join ? 1 : 2);
            BodyTableGlyphPdfSaveTests.Capture(view.Render).Text.Should().Be(ancestorDepth == 0
                ? (join ? "JOINEDNESTEDAFTER" : "LEFTRIGHTNESTEDAFTER")
                : (join ? "OUTERBEFOREJOINEDNESTEDAFTEROUTERAFTER" : "OUTERBEFORELEFTRIGHTNESTEDAFTEROUTERAFTER"));
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task DialogFormattingOnlyReplaceNextFormatsTheSelectedCanonicalLeafAsOneUndoEntry(int depth) => InLeaf(depth, false, (view, f) =>
    {
        IFindReplaceDialogCommandHost host = new AvaloniaFindReplaceCommandHost(view);
        view.FindNext("TARGET").Should().BeTrue(); AssertSelected(view, f.Source, "TARGET");
        var before = Snapshot(f.Document); var untouched = f.Untouched();
        host.ReplaceNext(new("TARGET", "", new(), ReplaceFormat: new FindFormat { Bold = true, ColorHex = "#237546" }));
        f.Source.PlainText.Should().Be("before TARGET after");
        var selected = f.Source.Runs.Should().ContainSingle(run => run.Text == "TARGET").Which;
        selected.Formatting.Bold.Should().BeTrue(); selected.Formatting.ColorHex.Should().Be("#237546");
        selected.StyleId.Should().Be("SourceCharacter"); AssertMetadata(f); f.Untouched().Should().Be(untouched);
        var after = Snapshot(f.Document); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
        view.Undo(); Snapshot(f.Document).Should().Be(before); AssertSelected(view, f.Source, "TARGET");
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        view.Redo(); Snapshot(f.Document).Should().Be(after); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("^m", true)]
    [InlineData("^n", false)]
    public Task PublicReplaceNextWritesTheRequestedManualBreakWithoutTouchingOtherOwners(string code, bool page) => InLeaf(2, false, (view, f) =>
    {
        view.FindNext("TARGET").Should().BeTrue(); AssertSelected(view, f.Source, "TARGET");
        var before = Snapshot(f.Document); var untouched = f.Untouched();
        view.ReplaceNext("TARGET", "LEFT" + code + "RIGHT");
        f.Source.PlainText.Should().Be("before LEFTRIGHT after");
        var mark = f.Source.Runs.Should().ContainSingle(run => run.IsPageBreak || run.IsColumnBreak).Which;
        mark.IsPageBreak.Should().Be(page); mark.IsColumnBreak.Should().Be(!page); mark.Text.Should().BeEmpty();
        f.Cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source);
        AssertMetadata(f); f.Untouched().Should().Be(untouched);
        var after = Snapshot(f.Document); AssertHistory(view, f.Document, before, after);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task PublicReplaceNextParagraphCodeReallySplitsTheSelectedNestedLeaf(int depth) => InLeaf(depth, false, (view, f) =>
    {
        view.FindNext("TARGET").Should().BeTrue(); AssertSelected(view, f.Source, "TARGET");
        var before = Snapshot(f.Document); var untouched = f.Untouched();
        view.ReplaceNext("TARGET", "LEFT^pRIGHT");
        f.Cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before LEFT", "RIGHT after");
        AssertSplitMetadata(f); f.Untouched().Should().Be(untouched);
        var after = Snapshot(f.Document); AssertHistory(view, f.Document, before, after);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualNestedEnterAtTheResolvedDisplayEndpointSplitsAndPreservesAtomicFieldCache(bool field) => InLeaf(2, field, (view, f) =>
    {
        view.FindNext("after").Should().BeTrue();
        view.TryGetDisplaySelectionProjection(out var source, out var projection).Should().BeTrue(); source.Should().BeSameAs(f.Source);
        projection.DisplayText.Should().Be(field ? "before 1after" : "before TARGET after");
        projection.DisplayStart.Should().Be(field ? 8 : 14);
        // Collapse the selected literal to its start. Select its first actual display character to
        // prove the public key route reached that endpoint, then collapse there once more.
        SendKey(view, Key.Left); view.SelectedText.Should().BeEmpty();
        SendKey(view, Key.Right, KeyModifiers.Shift); AssertSelected(view, f.Source, "a");
        var range = view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.StartOffset.Should().Be(field ? "before cached-source".Length : "before TARGET ".Length);
        SendKey(view, Key.Left); view.SelectedText.Should().BeEmpty();
        var before = Snapshot(f.Document); var untouched = f.Untouched(); var fieldBefore = field ? JsonSerializer.Serialize(f.Source.Runs[1]) : null;
        SendKey(view, Key.Enter);
        f.Cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(field ? "before cached-source" : "before TARGET ", "after");
        AssertSplitMetadata(f); f.Untouched().Should().Be(untouched);
        var fields = f.Cell.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.FieldKind == RunFieldKind.PageNumber).ToArray();
        if (field) { fields.Should().ContainSingle(); JsonSerializer.Serialize(fields[0]).Should().Be(fieldBefore); fields[0].Text.Should().Be("cached-source"); }
        else fields.Should().BeEmpty();
        var after = Snapshot(f.Document); AssertHistory(view, f.Document, before, after);
    });

    [Fact]
    public Task PublicLiteralReplaceNextControlEditsOnlyItsNestedLeafAndHasOneOwnerHistory() => InLeaf(2, false, (view, f) =>
    {
        view.FindNext("TARGET").Should().BeTrue(); AssertSelected(view, f.Source, "TARGET");
        var before = Snapshot(f.Document); var untouched = f.Untouched();
        view.ReplaceNext("TARGET", "LITERAL"); f.Source.PlainText.Should().Be("before LITERAL after");
        AssertMetadata(f); f.Untouched().Should().Be(untouched);
        AssertHistory(view, f.Document, before, Snapshot(f.Document));
    });

    [Fact]
    public Task ActualOrdinaryLiteralEnterControlSplitsAtThePublicFindEndpointAsOneUndoEntry() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(P("before after"));
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); WithWindow(view, () =>
        {
            view.FindNext("after").Should().BeTrue(); SendKey(view, Key.Left); var before = Snapshot(document);
            SendKey(view, Key.Enter); document.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText).Should().Equal("before ", "after");
            AssertHistory(view, document, before, Snapshot(document));
        });
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Root, TableCell Cell, Paragraph Source,
        ParagraphFormatting RawParagraph, RunFormatting? RawMark, BlockContentControl? RawWrapper, Func<string> Untouched);
    private static Task InLeaf(int depth, bool field, Action<DocumentView, Fixture> test) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles["NestedEditing"] = new DocumentStyle { Id = "NestedEditing", Name = "Nested editing", NextStyleId = "NestedEditing" };
        document.Styles["SourceCharacter"] = new DocumentStyle { Id = "SourceCharacter", Name = "Source character", Type = StyleType.Character };
        var source = P(""); source.StyleId = "NestedEditing"; source.BookmarkNames.Add("source_marker");
        source.BlockContentControl = new(BlockContentControlKind.Group, Tag: "source-region");
        source.Runs.Clear(); source.Runs.Add(new Run("before ", Format));
        source.Runs.Add(field ? new Run("cached-source", Format) { FieldKind = RunFieldKind.PageNumber, FieldLocked = true, StyleId = "SourceCharacter" }
            : new Run("TARGET", Format) { StyleId = "SourceCharacter" });
        source.Runs.Add(new Run(field ? "after" : " after", Format));
        var leaf = CellTable(source); var cell = leaf.Rows[0].Cells[0]; var root = Around(leaf, "PARENTBEFORE", "PARENTAFTER");
        if (depth == 2) root = Around(root, "OUTERBEFORE", "OUTERAFTER"); document.Blocks.Add(root);
        var ancestors = depth == 2 ? new[] { root, root.Rows[0].Cells[0].NestedTables[0] } : new[] { root };
        string Untouched() => JsonSerializer.Serialize(ancestors.Select(table => new
        { paragraphs = table.Rows[0].Cells[0].Paragraphs, hints = table.Rows[0].Cells[0].NestedTableParagraphOffsets }).ToArray());
        var f = new Fixture(document, root, cell, source, source.Formatting, source.MarkFormatting, source.BlockContentControl, Untouched);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); WithWindow(view, () => test(view, f));
    }, CancellationToken.None);

    private static void AssertMetadata(Fixture f)
    {
        f.Source.StyleId.Should().Be("NestedEditing"); f.Source.Formatting.Should().BeSameAs(f.RawParagraph);
        f.Source.MarkFormatting.Should().BeSameAs(f.RawMark); f.Source.BlockContentControl.Should().BeSameAs(f.RawWrapper);
        f.Source.BookmarkNames.Should().Equal("source_marker");
    }
    private static void AssertSplitMetadata(Fixture f)
    {
        f.Cell.Paragraphs.Should().HaveCount(2);
        foreach (var paragraph in f.Cell.Paragraphs)
        {
            paragraph.StyleId.Should().Be("NestedEditing"); paragraph.Formatting.Should().Be(f.RawParagraph);
            paragraph.MarkFormatting.Should().Be(f.RawMark); paragraph.BlockContentControl.Should().BeSameAs(f.RawWrapper);
        }
        f.Cell.Paragraphs.SelectMany(paragraph => paragraph.BookmarkNames).Should().ContainSingle(name => name == "source_marker");
    }
    private static void AssertSelected(DocumentView view, Paragraph expected, string text)
    { view.SelectedText.Should().Be(text); view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(expected); }
    private static void AssertHistory(DocumentView view, TextDocument document, string before, string after)
    {
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
        view.Undo(); Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        view.Redo(); Snapshot(document).Should().Be(after); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
    }
    private static void WithWindow(DocumentView view, Action action)
    {
        var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs();
            view.IsVisible.Should().BeTrue(); view.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(view); action();
        }
        finally { window.Close(); }
    }
    private static void SendKey(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Paragraph P(string text)
    {
        var paragraph = new Paragraph { MarkFormatting = Format, Formatting = new()
            { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact, LineHeightPt = 22, LineSpacingIsSet = true } };
        if (text.Length > 0) paragraph.Runs.Add(new Run(text, Format)); return paragraph;
    }
    private static Table CellTable(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table;
    }
    private static Table Around(Table child, string before, string after)
    {
        var table = CellTable(P(before), P(after)); table.Rows[0].Cells[0].NestedTables.Add(child);
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
