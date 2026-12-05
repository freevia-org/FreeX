using System.Text.Json;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedInterleavedFindOrderTests
{
    private const string Term = "TOKEN";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task RepeatedOccurrencesFollowAuthoredBeforeChildAfterOrderAcrossTwoWraps(int depth) =>
        Session.Dispatch(() =>
        {
            var f = Nested(depth); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            var before = Snapshot(f.Document);
            // Expected is authored explicitly below, independently of any editor/search traversal.
            foreach (var expected in f.Expected.Concat(f.Expected).Append(f.Expected[0]))
            {
                view.FindNext(Term).Should().BeTrue(); AssertSelected(view, expected, Term);
                Snapshot(f.Document).Should().Be(before);
                view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            }
        }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task FindAfterTheActualChildEndpointVisitsItsSuccessorsThenWrapsInAuthoredOrder(int depth) =>
        Session.Dispatch(() =>
        {
            var f = Nested(depth); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            var before = Snapshot(f.Document);
            // The unique whole paragraph parks the real nested active endpoint AFTER its TOKEN.
            view.FindNext(f.Target.Text).Should().BeTrue(); AssertSelected(view, f.Target, f.Target.Text);
            foreach (var expected in f.AfterTarget)
            {
                view.FindNext(Term).Should().BeTrue(); AssertSelected(view, expected, Term);
                Snapshot(f.Document).Should().Be(before);
            }
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task FindResumesWithinTheChildAndEditingOnlyThatRepeatedOccurrenceHasOneOwnerHistory(int depth) =>
        Session.Dispatch(() => ExerciseSameParagraphResumeAndHistory(Nested(depth)), CancellationToken.None);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task SelectedRepeatedChildOccurrenceReportsItsOwnPublicRichRangeAndFormatting(int depth) =>
        Session.Dispatch(() =>
        {
            var f = Nested(depth); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            var before = Snapshot(f.Document);
            view.FindNext(f.Target.Text).Should().BeTrue(); AssertSelected(view, f.Target, f.Target.Text);
            var rich = view.GetSelectionRichSnapshot(); rich.Document.Should().BeSameAs(f.Document);
            rich.Ranges.Should().ContainSingle(); var range = rich.Ranges[0];
            range.Paragraph.Should().BeSameAs(f.Target.Source); range.StartOffset.Should().Be(0);
            range.EndOffset.Should().Be(f.Target.Text.Length); range.IncludesParagraphMark.Should().BeFalse();
            var selected = view.GetSelectionFormatting(); selected.SizeIndeterminate.Should().BeFalse();
            selected.Run.FontSizePt.Should().Be(f.Target.Format.FontSizePt);
            selected.Run.ColorHex.Should().Be(f.Target.Format.ColorHex);
            view.GetCaretFormatting().Run.FontSizePt.Should().Be(f.Target.Format.FontSizePt);
            view.CurrentParagraphStyleId.Should().Be(f.Target.Source.StyleId);
            Snapshot(f.Document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    [Fact]
    public Task OrdinaryRootParagraphOccurrencesStillFollowForwardOrderAndWrap() =>
        Session.Dispatch(() =>
        {
            var f = Ordinary(); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
            var before = Snapshot(f.Document);
            foreach (var expected in f.Expected.Concat(f.Expected).Append(f.Expected[0]))
            {
                view.FindNext(Term).Should().BeTrue(); AssertSelected(view, expected, Term);
                Snapshot(f.Document).Should().Be(before);
            }
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    [Fact]
    public Task OrdinaryRootResumeAndReplacementRetainTheSelectedOccurrenceAndHistory() =>
        Session.Dispatch(() => ExerciseSameParagraphResumeAndHistory(Ordinary()), CancellationToken.None);

    private static void ExerciseSameParagraphResumeAndHistory(Fixture f)
    {
        using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        var before = Snapshot(f.Document); var rawParagraph = f.Target.Source;
        var rawMark = rawParagraph.MarkFormatting; var rawWrapper = rawParagraph.BlockContentControl;
        var rawParagraphFormatting = rawParagraph.Formatting;
        view.FindNext(f.Target.Marker).Should().BeTrue(); AssertSelected(view, f.Target, f.Target.Marker);
        // TOKEN follows this unique prefix IN THE SAME actual paragraph. A root-only resume or
        // a child-flow restart must not jump to another identical TOKEN in a neighbouring owner.
        view.FindNext(Term).Should().BeTrue(); AssertSelected(view, f.Target, Term);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        view.InsertText("EDITED"); AssertEdited(); var after = Snapshot(f.Document);
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
        view.Undo(); Snapshot(f.Document).Should().Be(before); AssertSelected(view, f.Target, Term);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
        view.Redo(); Snapshot(f.Document).Should().Be(after); AssertEdited();
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();

        void AssertEdited()
        {
            rawParagraph.PlainText.Should().Be(f.Target.Marker + " EDITED");
            foreach (var other in f.Expected.Where(item => !ReferenceEquals(item.Source, rawParagraph)))
                JsonSerializer.Serialize(other.Source).Should().Be(f.OriginalParagraphs[other.Source]);
            rawParagraph.MarkFormatting.Should().BeSameAs(rawMark);
            rawParagraph.Formatting.Should().BeSameAs(rawParagraphFormatting);
            rawParagraph.BlockContentControl.Should().BeSameAs(rawWrapper);
            rawParagraph.BookmarkNames.Should().ContainSingle().Which.Should().Be(f.Target.Marker + "_mark");
            rawParagraph.Runs.Should().OnlyContain(run => run.Formatting == f.Target.Format);
        }
    }

    private static void AssertSelected(DocumentView view, Occurrence expected, string selected)
    {
        view.SelectedText.Should().Be(selected);
        view.TryGetDisplaySelectionProjection(out var source, out var projection).Should().BeTrue();
        source.Should().BeSameAs(expected.Source, "equal text belongs to this independently authored occurrence");
        projection.SelectedText.Should().Be(selected);
        projection.LiteralRanges.Should().NotBeEmpty();
        foreach (var slice in projection.LiteralRanges)
            slice.Span.SourceRun.Formatting.Should().BeSameAs(expected.Format);
        source.BookmarkNames.Should().ContainSingle().Which.Should().Be(expected.Marker + "_mark");
        if (expected.Table is null) view.CaretTableCell().Should().BeNull();
        else
        {
            view.CaretTableCell().Should().NotBeNull();
            view.CaretTableCell()!.Value.Table.Should().BeSameAs(expected.Table);
        }
    }

    private sealed record Occurrence(Paragraph Source, Table? Table, string Marker, RunFormatting Format)
    { public string Text => Marker + " " + Term; }
    private sealed record Fixture(TextDocument Document, Occurrence Target, Occurrence[] Expected,
        Occurrence[] AfterTarget, IReadOnlyDictionary<Paragraph, string> OriginalParagraphs);

    private static Fixture Nested(int depth)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var outer = TableAt(360); var child = TableAt(240);
        var lead = Authored(document, "ROOTLEAD", 0); var tail = Authored(document, "ROOTTAIL", 7);
        var before = Authored(document, "PARENTBEFORE", 1, outer);
        var after = Authored(document, "PARENTAFTER", 6, outer);
        var parent = outer.Rows[0].Cells[0]; parent.Paragraphs.Clear(); parent.Paragraphs.AddRange([before.Source, after.Source]);
        parent.NestedTables.Add(child); parent.NestedTableParagraphOffsets.Add(1);
        var cell = child.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        Occurrence target; Occurrence[] expected; Occurrence[] afterTarget;
        if (depth == 1)
        {
            target = Authored(document, "CHILDANCHOR", 3, child); cell.Paragraphs.Add(target.Source);
            expected = [lead, before, target, after, tail];
            afterTarget = [after, tail, lead, before, target];
        }
        else
        {
            var deep = TableAt(160); var childBefore = Authored(document, "CHILDBEFORE", 2, child);
            var childAfter = Authored(document, "CHILDAFTER", 4, child);
            target = Authored(document, "DEEPANCHOR", 3, deep);
            cell.Paragraphs.AddRange([childBefore.Source, childAfter.Source]);
            cell.NestedTables.Add(deep); cell.NestedTableParagraphOffsets.Add(1);
            var deepCell = deep.Rows[0].Cells[0]; deepCell.Paragraphs.Clear(); deepCell.Paragraphs.Add(target.Source);
            expected = [lead, before, childBefore, target, childAfter, after, tail];
            afterTarget = [childAfter, after, tail, lead, before, childBefore, target];
        }
        document.Blocks.AddRange([lead.Source, outer, tail.Source]);
        return Freeze(document, target, expected, afterTarget);
    }

    private static Fixture Ordinary()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var first = Authored(document, "ROOTFIRST", 0); var middle = Authored(document, "ROOTMIDDLE", 3);
        var last = Authored(document, "ROOTLAST", 7); document.Blocks.AddRange([first.Source, middle.Source, last.Source]);
        return Freeze(document, middle, [first, middle, last], [last, first, middle]);
    }

    private static Fixture Freeze(TextDocument document, Occurrence target, Occurrence[] expected, Occurrence[] afterTarget) =>
        new(document, target, expected, afterTarget, expected.ToDictionary(item => item.Source, item => JsonSerializer.Serialize(item.Source)));

    private static Occurrence Authored(TextDocument document, string marker, int ordinal, Table? table = null)
    {
        var format = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 12 + ordinal * .5, ColorHex = new[] { "#1F446A", "#914617", "#623D8F", "#196B51", "#7C284D", "#43657A", "#875A1E", "#255C91" }[ordinal] };
        var style = "FindOrder" + marker;
        document.Styles[style] = new DocumentStyle { Id = style, Name = marker };
        var paragraph = new Paragraph
        {
            StyleId = style, MarkFormatting = format,
            Formatting = new() { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                LineRule = LineSpacingRule.Exact, LineHeightPt = 22, LineSpacingIsSet = true },
            BlockContentControl = new(BlockContentControlKind.Group, Tag: marker)
        };
        paragraph.Runs.Add(new Run(marker + " " + Term, format)); paragraph.BookmarkNames.Add(marker + "_mark");
        return new(paragraph, table, marker, format);
    }
    private static Table TableAt(double width)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = width;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(width); table.DefaultCellMargins = new(4, 4, 4, 4);
        return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Blocks = document.Blocks.Cast<object>().ToArray(), document.DefaultRun, document.Styles });
}
