using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class ReadAloudCellOrderTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ControllerSpeaksTheAuthoredInterleavedCellFlowWithoutChangingItsSource(int depth)
    {
        var document = NestedDocument(depth);
        var before = JsonSerializer.Serialize(document);
        var expected = depth == 1
            ? new[] { "INTRO", "OUTER_BEFORE", "LEAF", "OUTER_AFTER", "OUTRO" }
            : new[] { "INTRO", "OUTER_BEFORE", "MIDDLE_BEFORE", "LEAF", "MIDDLE_AFTER", "OUTER_AFTER", "OUTRO" };
        var engine = new Engine(); var controller = new ReadAloudController(engine);

        controller.Start(document);
        for (var index = 0; index < expected.Length; index++)
        {
            engine.Spoken.Should().Equal(expected.Take(index + 1));
            controller.CurrentSegmentIndex.Should().Be(index);
            engine.Complete();
        }

        controller.State.Should().Be(ReadAloudState.Stopped);
        engine.Spoken.Should().Equal(expected);
        JsonSerializer.Serialize(document).Should().Be(before);
    }

    [Fact]
    public void AbsorbedVerticalMergeContinuationAndItsNestedPayloadAreNotSpoken()
    {
        var document = MergedDocument(); var before = JsonSerializer.Serialize(document);
        ReadAloudController.ExtractSegments(document).Select(segment => segment.Text)
            .Should().Equal("INTRO", "MERGE_START", "FIRST_SIDE", "LAST_SIDE", "OUTRO");
        JsonSerializer.Serialize(document).Should().Be(before);
    }

    [Fact]
    public void CaretBlockMappingCountsOnlyTheSameCanonicalCellFlowAsSpeech()
    {
        var document = MergedDocument(); var before = JsonSerializer.Serialize(document);
        ReadAloudController.MapCaretBlockToSegmentIndex(document, 1).Should().Be(1);
        ReadAloudController.MapCaretBlockToSegmentIndex(document, 2).Should().Be(4);
        ReadAloudController.MapCaretBlockToSegmentIndex(document, 99).Should().Be(5);
        JsonSerializer.Serialize(document).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingAndNonmonotonicChildHintsKeepTheirAuthoredMeaningWithoutNormalization(bool nonmonotonic)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph("P0")); cell.Paragraphs.Add(new Paragraph("P1"));
        cell.NestedTables.Add(Leaf("FIRST_CHILD")); cell.NestedTables.Add(Leaf("SECOND_CHILD"));
        if (nonmonotonic) { cell.NestedTableParagraphOffsets.Add(1); cell.NestedTableParagraphOffsets.Add(0); }
        document.Blocks.Add(table); var before = JsonSerializer.Serialize(document);
        var children = cell.NestedTables.ToArray(); var paragraphs = cell.Paragraphs.ToArray();

        ReadAloudController.ExtractSegments(document).Select(segment => segment.Text).Should().Equal(nonmonotonic
            ? new[] { "SECOND_CHILD", "P0", "FIRST_CHILD", "P1" }
            : new[] { "FIRST_CHILD", "SECOND_CHILD", "P0", "P1" });

        cell.NestedTables.Should().Equal(children); cell.Paragraphs.Should().Equal(paragraphs);
        JsonSerializer.Serialize(document).Should().Be(before);
    }

    [Fact]
    public void EqualTextAtDistinctParagraphLocationsRemainsSeparateSpeechSegments()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("REPEAT")); var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("REPEAT");
        table.Rows[0].Cells[0].NestedTables.Add(Leaf("REPEAT")); document.Blocks.Add(table);
        var before = JsonSerializer.Serialize(document);
        var segments = ReadAloudController.ExtractSegments(document);
        segments.Select(segment => segment.Text).Should().Equal("REPEAT", "REPEAT", "REPEAT");
        segments.Select(segment => segment.ParagraphIndex).Should().Equal(0, 1, 2);
        JsonSerializer.Serialize(document).Should().Be(before);
    }

    [Fact]
    public void RepeatedParagraphInstanceIsNotDeduplicatedAcrossPhysicalCellLocations()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var shared = new Paragraph("SAME_SOURCE"); var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0] = shared; table.Rows[0].Cells[1].Paragraphs[0] = shared;
        document.Blocks.Add(table);
        ReadAloudController.ExtractSegments(document).Select(segment => segment.Text).Should().Equal("SAME_SOURCE", "SAME_SOURCE");
        ReadAloudController.MapCaretBlockToSegmentIndex(document, 1).Should().Be(2);
        table.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(shared);
        table.Rows[0].Cells[1].Paragraphs[0].Should().BeSameAs(shared);
    }

    private static TextDocument NestedDocument(int depth)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("INTRO"));
        var child = depth == 1 ? Leaf("LEAF") : Around("MIDDLE", Leaf("LEAF"));
        document.Blocks.Add(Around("OUTER", child)); document.Blocks.Add(new Paragraph("OUTRO")); return document;
    }

    private static Table Around(string prefix, Table child)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph(prefix + "_BEFORE")); cell.Paragraphs.Add(new Paragraph(prefix + "_AFTER"));
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1); return table;
    }

    private static Table Leaf(string text)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph(text); return table;
    }

    private static TextDocument MergedDocument()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("INTRO"));
        var table = Table.Create(2, 2); document.Blocks.Add(table); document.Blocks.Add(new Paragraph("OUTRO"));
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("MERGE_START");
        table.Rows[0].Cells[1].Paragraphs[0] = new Paragraph("FIRST_SIDE");
        var continuation = table.Rows[1].Cells[0]; continuation.VerticalMerge = VerticalMergeState.Continue;
        continuation.Paragraphs[0] = new Paragraph("ABSORBED_LITERAL"); continuation.NestedTables.Add(Leaf("ABSORBED_CHILD"));
        table.Rows[1].Cells[1].Paragraphs[0] = new Paragraph("LAST_SIDE"); return document;
    }

    private sealed class Engine : ISpeechEngine
    {
        private Action? _completed;
        public List<string> Spoken { get; } = [];
        public void SpeakAsync(string text, Action onCompleted) { Spoken.Add(text); _completed = onCompleted; }
        public void Pause() { }
        public void Resume() { }
        public void Stop() => _completed = null;
        public void Complete() { var callback = _completed; _completed = null; callback?.Invoke(); }
    }
}
