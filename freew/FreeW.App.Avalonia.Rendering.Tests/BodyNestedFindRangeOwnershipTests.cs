using System.Text.Json;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedFindRangeOwnershipTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string Query = "LEFT^pMIDDLE^pRIGHT";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CanonicalThreeParagraphRangeReallyEditsAndRestoresEverySourceAsOneHistory(bool nested) => Session.Dispatch(() =>
    {
        var f = Create(nested); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        var before = Snapshot(f.Document); var raw = JsonSerializer.Serialize(f.Sources);
        view.FindNext(Query).Should().BeTrue();
        if (nested) AssertObservedCue(view, f.Sources);
        var result = view.ReplaceNextDetailed(new(Query, "joined", new())); result.Applied.Should().BeTrue();
        CurrentCell(f.Document, nested).Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("headjoinedtail");
        JsonSerializer.Serialize(f.Sources).Should().Be(raw); var after = Snapshot(f.Document);
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); view.Undo(); Snapshot(f.Document).Should().Be(before);
        var restored = CurrentCell(f.Document, nested).Paragraphs; restored.Should().HaveCount(3);
        for (var index = 0; index < 3; index++) restored[index].Should().BeSameAs(f.Sources[index]);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(f.Document).Should().Be(after);
        view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Fact]
    public Task DelayedSameTextForeignMiddleCannotBecomeTheAuthorityForTheObservedFindRange() => Session.Dispatch(() =>
    {
        var f = Create(true); using var view = BodyTableGlyphPdfSaveTests.Layout(f.Document);
        view.FindNext(Query).Should().BeTrue(); AssertObservedCue(view, f.Sources);
        var originalMiddle = f.Sources[1]; var rawOriginal = JsonSerializer.Serialize(f.Sources);
        var foreign = P("MIDDLE"); foreign.BlockContentControl = new(BlockContentControlKind.Group, Tag: "foreign-owner");
        CurrentCell(f.Document, true).Paragraphs[1] = foreign; var before = Snapshot(f.Document);
        var result = view.ReplaceNextDetailed(new(Query, "joined", new()));
        result.Refused.Should().BeTrue("the Find result observed the original middle paragraph, not its later lookalike");
        result.Applied.Should().BeFalse(); result.NextMatchFound.Should().BeFalse(); Snapshot(f.Document).Should().Be(before);
        CurrentCell(f.Document, true).Paragraphs[1].Should().BeSameAs(foreign);
        JsonSerializer.Serialize(f.Sources).Should().Be(rawOriginal); originalMiddle.PlainText.Should().Be("MIDDLE");
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    private static void AssertObservedCue(DocumentView view, Paragraph[] sources)
    {
        view.FindNestedMatch.Should().NotBeNull();
        view.FindNestedMatch!.SourceFirstParagraph.Should().BeSameAs(sources[0]);
        view.FindNestedMatch.SourceLastParagraph.Should().BeSameAs(sources[2]);
    }
    private sealed record Fixture(TextDocument Document, Paragraph[] Sources);
    private static Fixture Create(bool nested)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "observed-source");
        var sources = new[] { P("headLEFT"), P("MIDDLE"), P("RIGHTtail") };
        foreach (var source in sources) source.BlockContentControl = wrapper;
        var table = TableOf(sources);
        if (nested)
        {
            var root = TableOf(P("OUTERBEFORE"), P("OUTERAFTER")); root.Rows[0].Cells[0].NestedTables.Add(table);
            root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); table = root;
        }
        document.Blocks.Add(table); return new(document, sources);
    }
    private static TableCell CurrentCell(TextDocument document, bool nested)
    {
        var table = (Table)document.Blocks[0];
        if (nested) table = table.Rows[0].Cells[0].NestedTables[0];
        return table.Rows[0].Cells[0];
    }
    private static Paragraph P(string text) => new(text);
    private static Table TableOf(params Paragraph[] paragraphs)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360);
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.AddRange(paragraphs); return table;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
