using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class StoryParagraphRangeEditPlannerTests
{
    [Theory]
    [InlineData(2, "X", "before X after", 0, 8)]
    [InlineData(3, "X", "before X after", 0, 8)]
    [InlineData(2, "", "before  after", 0, 7)]
    [InlineData(3, "", "before  after", 0, 7)]
    [InlineData(2, "\n", "before | after", 1, 0)]
    [InlineData(3, "\n", "before | after", 1, 0)]
    [InlineData(2, "A\r\nB\rC", "before A|B|C after", 2, 1)]
    [InlineData(3, "A\nB\nC", "before A|B|C after", 2, 1)]
    public void LiteralAndParagraphReplacementUseCanonicalSlicesAndExplicitCaret(
        int count, string text, string expected, int caretParagraph, int caretOffset)
    {
        var sources = Sources(count); var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[^1], 5), text);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        string.Join("|", result.Paragraphs.Select(paragraph => paragraph.PlainText)).Should().Be(expected);
        result.CaretParagraphIndex.Should().Be(caretParagraph); result.CaretTextOffset.Should().Be(caretOffset);
        var owner = result.Paragraphs[caretParagraph];
        if (owner.Runs.Count > 0) owner.Runs[result.Caret.RunIndex].Should().BeSameAs(result.Caret.SourceRun);
        result.Paragraphs[0].StyleId.Should().Be("First");
        result.Paragraphs[0].Formatting.Should().Be(sources[0].Formatting);
        result.Paragraphs[^1].MarkFormatting.Should().BeSameAs(sources[^1].MarkFormatting);
        if (result.Paragraphs.Count > 1) result.Paragraphs[^1].StyleId.Should().Be("Last");
        Snapshot(sources).Should().Be(before);
        foreach (var run in result.Paragraphs.SelectMany(paragraph => paragraph.Runs))
            sources.SelectMany(paragraph => paragraph.Runs).Should().NotContain(run);
        result.Paragraphs[0].Runs[0].Text = "detached edit";
        Snapshot(sources).Should().Be(before);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("\n")]
    public void OutsideFieldsRetainAtomicRawCacheAndCharacterMetadata(string text)
    {
        var sources = Sources(2);
        var cached = new Run("raw-cache", new RunFormatting { Bold = true })
        { FieldKind = RunFieldKind.PageNumber, FieldLocked = true, FieldCodeVisible = true, StyleId = "FieldStyle" };
        var empty = Run.ComplexFieldRun(" PAGE ", "");
        sources[0].Runs.Insert(0, cached); sources[^1].Runs.Add(empty);
        var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, new(sources[0].Runs[1], 1, 7), Point(sources[^1], 5), text);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        var fields = result.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(StoryParagraphRunEditPlanner.IsAtomic).ToArray();
        fields.Should().HaveCount(2); fields[0].Text.Should().Be("raw-cache"); fields[0].StyleId.Should().Be("FieldStyle");
        fields[0].FieldKind.Should().Be(RunFieldKind.PageNumber); fields[0].FieldLocked.Should().BeTrue();
        fields[0].FieldCodeVisible.Should().BeTrue(); fields[0].Formatting.Should().BeSameAs(cached.Formatting);
        fields[1].ComplexField.Should().BeSameAs(empty.ComplexField); fields[1].Text.Should().BeEmpty();
        Snapshot(sources).Should().Be(before);
    }

    [Theory]
    [InlineData("X", "LXR")]
    [InlineData("\n", "L|R")]
    public void WholeCachedFieldAtAnExplicitEndpointIsConsumedAtomically(string text, string expected)
    {
        var first = new Paragraph("L"); var field = Run.ComplexFieldRun(" PAGE ", "cached-source"); first.Runs.Add(field);
        var last = new Paragraph(); last.Runs.AddRange([new Run("RIGHT"), new Run("R")]);
        Paragraph[] sources = [first, last]; var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, new(field, 1, 0), new(last.Runs[0], 0, 5), text);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        string.Join("|", result.Paragraphs.Select(paragraph => paragraph.PlainText)).Should().Be(expected);
        result.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().NotContain(run => StoryParagraphRunEditPlanner.IsAtomic(run));
        field.Text.Should().Be("cached-source"); Snapshot(sources).Should().Be(before);
    }

    [Theory]
    [InlineData("X", "outside:0,start:1,inside:2,middle:2,middle:2,tail:2,tail:2,outside:3")]
    [InlineData("\n", "outside:0,start:1|inside:0,middle:0,middle:0,tail:0,tail:0,outside:1")]
    public void EveryInteriorBookmarkCollapsesAtTheInsertedEndpointAndOutsideMarkersKeepExactRunOffsets(string text, string expected)
    {
        var first = new Paragraph(); first.Runs.AddRange([new Run("before "), new Run("LEFT")]);
        var middle = new Paragraph(); middle.Runs.AddRange([new Run("M"), Run.PageBreak(), new Run("IDDLE")]);
        var last = new Paragraph(); last.Runs.AddRange([new Run("RIGHT"), new Run(" after")]);
        first.BookmarkNames.Add("FirstLegacy"); middle.BookmarkNames.Add("MiddleLegacy"); last.BookmarkNames.Add("LastLegacy");
        first.BookmarkBoundaries.AddRange([new("outside", BookmarkBoundaryKind.Start, 0, "Outside"),
            new("start", BookmarkBoundaryKind.Start, 1, "AtStart"), new("inside", BookmarkBoundaryKind.End, 2)]);
        middle.BookmarkBoundaries.AddRange([new("middle", BookmarkBoundaryKind.Start, 0, "Interior", ColumnFirst: 1),
            new("middle", BookmarkBoundaryKind.End, 2)]);
        last.BookmarkBoundaries.AddRange([new("tail", BookmarkBoundaryKind.Start, 0, "Tail"),
            new("tail", BookmarkBoundaryKind.End, 1), new("outside", BookmarkBoundaryKind.End, 2)]);
        Paragraph[] sources = [first, middle, last]; var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, new(first.Runs[1], 1, 0), new(last.Runs[0], 0, 5), text);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        string.Join("|", result.Paragraphs.Select(Markers)).Should().Be(expected);
        result.Paragraphs.SelectMany(paragraph => paragraph.BookmarkBoundaries).Should().HaveCount(8);
        result.Paragraphs.SelectMany(paragraph => paragraph.BookmarkBoundaries).Single(marker => marker.Name == "Interior").ColumnFirst.Should().Be(1);
        result.Paragraphs[0].BookmarkNames.Should().Equal("FirstLegacy", "MiddleLegacy", "LastLegacy");
        Snapshot(sources).Should().Be(before);
    }

    [Theory]
    [InlineData("X", "AXB", 3, 2)]
    [InlineData("", "AB", 2, 1)]
    public void ZeroWidthObjectSelectionCannotBeConfusedWithTheAdjacentEmptyField(string text, string expected, int caretRun, int rawCaret)
    {
        var source = new Paragraph(); var field = Run.ComplexFieldRun(" PAGE ", ""); var pageBreak = Run.PageBreak();
        source.Runs.AddRange([new Run("A"), field, pageBreak, new Run("B")]);
        source.BookmarkBoundaries.AddRange([new("object", BookmarkBoundaryKind.Start, 2, "Object"), new("object", BookmarkBoundaryKind.End, 3)]);
        var before = Snapshot([source]);
        var result = StoryParagraphRangeEditPlanner.Plan([source], new(field, 1, 0, true), new(pageBreak, 2, 0, true), text);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        result.Paragraphs.Single().PlainText.Should().Be(expected);
        var runs = result.Paragraphs.Single().Runs; runs[1].ComplexField.Should().BeSameAs(field.ComplexField);
        runs.Should().NotContain(run => run.IsPageBreak);
        result.Caret.RunIndex.Should().Be(caretRun); result.CaretTextOffset.Should().Be(rawCaret);
        Markers(result.Paragraphs.Single()).Should().Be(text.Length == 0 ? "object:2,object:2" : "object:2,object:3");
        Snapshot([source]).Should().Be(before);
    }

    [Fact]
    public void CollapsedInsertionAtAnExactRunBoundaryKeepsEndLeftAndCollapsedPairRight()
    {
        var source = new Paragraph(); source.Runs.AddRange([new Run("A"), Run.PageBreak(), new Run("B")]);
        source.BookmarkBoundaries.AddRange([new("end", BookmarkBoundaryKind.End, 1),
            new("pair", BookmarkBoundaryKind.Start, 1, "Pair"), new("pair", BookmarkBoundaryKind.End, 1)]);
        var point = new StoryParagraphRangePoint(source.Runs[1], 1, 0);
        var result = StoryParagraphRangeEditPlanner.Plan([source], point, point, "X");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        Markers(result.Paragraphs.Single()).Should().Be("end:1,pair:2,pair:2");
        result.Paragraphs.Single().Runs.Select(run => run.IsPageBreak ? "BREAK" : run.Text).Should().Equal("A", "X", "BREAK", "B");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedWrapperOwnersSurviveWhileEqualButForeignWrappersRefuse(bool customXml)
    {
        var sources = Sources(2); var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "Group");
        var xml = new BlockCustomXml("item", "urn:fixture");
        foreach (var paragraph in sources)
            if (customXml) paragraph.BlockCustomXml = xml; else paragraph.BlockContentControl = wrapper;
        var result = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[^1], 5), "\n");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        result.Paragraphs.Should().AllSatisfy(paragraph =>
        {
            paragraph.BlockContentControl.Should().BeSameAs(sources[0].BlockContentControl);
            paragraph.BlockCustomXml.Should().BeSameAs(sources[0].BlockCustomXml);
        });
        if (customXml) sources[^1].BlockCustomXml = xml with { }; else sources[^1].BlockContentControl = wrapper with { };
        var before = Snapshot(sources);
        StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[^1], 5), "X").Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused);
        Snapshot(sources).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CyclicWrapperOwnerRefusesWithoutEditingTheMalformedSourceGraph(bool indirect)
    {
        var sources = Sources(2);
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "Cycle");
        var parent = indirect ? new BlockContentControl(BlockContentControlKind.Group, Tag: "Parent", Parent: wrapper) : wrapper;
        // The constructor cannot author a cycle. Invoke only the public init setter to model
        // malformed external data; no private state or production outcome is substituted.
        typeof(BlockContentControl).GetProperty(nameof(BlockContentControl.Parent))!.SetValue(wrapper, parent);
        foreach (var paragraph in sources) paragraph.BlockContentControl = wrapper;
        sources[0].BookmarkBoundaries.Add(new("source", BookmarkBoundaryKind.Start, 0, "Source"));
        var runs = sources.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
        var texts = sources.Select(paragraph => paragraph.PlainText).ToArray();
        var marks = sources.Select(paragraph => paragraph.MarkFormatting).ToArray();
        var bookmarks = sources[0].BookmarkBoundaries.ToArray();

        var result = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[1], 5), "X");

        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused);
        result.RefusalReason.Should().Contain("cyclic"); result.Paragraphs.Should().BeEmpty();
        wrapper.Parent.Should().BeSameAs(parent); parent.Parent.Should().BeSameAs(wrapper);
        for (var index = 0; index < sources.Length; index++)
        {
            sources[index].BlockContentControl.Should().BeSameAs(wrapper);
            sources[index].Runs.Should().Equal(runs[index]); sources[index].PlainText.Should().Be(texts[index]);
            sources[index].MarkFormatting.Should().BeSameAs(marks[index]);
        }
        sources[0].BookmarkBoundaries.Should().Equal(bookmarks);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("replaced")]
    [InlineData("index")]
    [InlineData("offset")]
    [InlineData("reversed")]
    [InlineData("surrogate")]
    [InlineData("atomic-interior")]
    [InlineData("atomic-side")]
    public void InvalidOrStaleEndpointsNeverRetargetByValue(string kind)
    {
        var source = new Paragraph("a😀bc"); var first = source.Runs[0];
        var start = new StoryParagraphRangePoint(first, 0, 0); var end = new StoryParagraphRangePoint(first, 0, first.Text.Length);
        if (kind == "foreign") start = start with { SourceRun = new Run(first.Text) };
        if (kind == "replaced") source.Runs[0] = new Run(first.Text);
        if (kind == "index") start = start with { RunIndex = 1 };
        if (kind == "offset") start = start with { Offset = 99 };
        if (kind == "reversed") (start, end) = (end, start);
        if (kind == "surrogate") start = start with { Offset = 2 };
        if (kind.StartsWith("atomic", StringComparison.Ordinal))
        {
            var field = Run.ComplexFieldRun(" PAGE ", "cached"); source.Runs.Clear(); source.Runs.Add(field);
            start = new(field, 0, kind == "atomic-interior" ? 2 : 0, kind == "atomic-side"); end = new(field, 0, 6, true);
        }
        var before = Snapshot([source]); var result = StoryParagraphRangeEditPlanner.Plan([source], start, end, "X");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); result.RefusalReason.Should().NotBeNullOrEmpty();
        result.Paragraphs.Should().BeEmpty(); Snapshot([source]).Should().Be(before);
    }

    [Theory]
    [InlineData("section")]
    [InlineData("span")]
    [InlineData("paragraph-revision")]
    [InlineData("run-revision")]
    [InlineData("content-lock")]
    [InlineData("wrapper-lock")]
    [InlineData("invalid-bookmark")]
    public void UnsupportedStructureAndLockedSelectionsAreExplicitRefusals(string kind)
    {
        var sources = Sources(2);
        switch (kind)
        {
            case "section": sources[0].SectionBreak = new Section(new PageSettings()); break;
            case "span": sources[0].SpanningFieldStart = Run.ComplexFieldRun(" TOC ", "cached").ComplexField; break;
            case "paragraph-revision": sources[0].MarkRevision = RevisionKind.Inserted; break;
            case "run-revision": sources[0].Runs[0].Revision = RevisionKind.Inserted; break;
            case "content-lock": sources[0].Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked); break;
            case "wrapper-lock":
                var group = new BlockContentControl(BlockContentControlKind.Group, LockMode: ContentControlLockMode.ContentLocked);
                foreach (var paragraph in sources) paragraph.BlockContentControl = group;
                break;
            case "invalid-bookmark": sources[1].BookmarkBoundaries.Add(new("invalid", BookmarkBoundaryKind.End, 20)); break;
        }
        var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[^1], 5), "X");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); Snapshot(sources).Should().Be(before);
    }

    [Fact]
    public void EditableInlineControlKeepsItsOwnerWhileClearingTextAndControlOnlyLockDoesNotLockItsContents()
    {
        var source = new Paragraph();
        var run = Run.PlainTextControl("selected", tag: "Owner");
        run.Control = run.Control! with { LockMode = ContentControlLockMode.ControlLocked };
        source.Runs.Add(run); var before = Snapshot([source]);
        var result = StoryParagraphRangeEditPlanner.Plan([source], new(run, 0, 0), new(run, 0, 8), "");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        var anchor = result.Paragraphs.Single().Runs.Should().ContainSingle().Which;
        anchor.Text.Should().BeEmpty(); anchor.Control.Should().BeSameAs(run.Control);
        Snapshot([source]).Should().Be(before);
    }

    [Theory]
    [InlineData("different-inline-controls")]
    [InlineData("cross-paragraph-control")]
    [InlineData("control-break")]
    public void StructuredInlineOwnerEditsRemainExplicitlyUnsupported(string kind)
    {
        var source = new Paragraph(); var controlled = Run.PlainTextControl("a", tag: "Owner");
        var tail = new Run("b"); source.Runs.AddRange([controlled, tail]);
        Paragraph[] sources = [source]; var end = new StoryParagraphRangePoint(tail, 1, 1); var text = "X";
        if (kind == "cross-paragraph-control") { sources = [source, new Paragraph("tail")]; end = Point(sources[1], 1); }
        if (kind == "control-break") { tail.Control = controlled.Control; text = "\n"; }
        var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, new(controlled, 0, 0), end, text);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); Snapshot(sources).Should().Be(before);
    }

    [Fact]
    public void LateContentLockIsRecheckedByTheExistingSourceBoundPublisher()
    {
        var sources = Sources(2); var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(sources);
        document.Blocks.Add(table);
        var plan = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[1], 5), "X");
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, LockMode: ContentControlLockMode.ContentLocked);
        foreach (var paragraph in sources) paragraph.BlockContentControl = wrapper;
        var before = Snapshot(sources);
        SourceBoundCellParagraphSpliceCommand.TryCreate(document, 0, [], 0, 0, 0, sources, plan.Paragraphs).Should().BeNull();
        cell.Paragraphs.Should().Equal(sources); Snapshot(sources).Should().Be(before);
    }

    [Fact]
    public void TrackedRangeRetainsSelectedTextAndMarksTheOriginalBoundary()
    {
        var sources = Sources(2); var before = Snapshot(sources);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[^1], 5), "X", trackRevisions: true);
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); result.Paragraphs.Should().HaveCount(2);
        result.Paragraphs.Select(paragraph => paragraph.MarkRevision).Should().Equal(RevisionKind.Deleted, RevisionKind.None);
        string.Concat(result.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Deleted).Select(run => run.Text)).Should().Be("LEFTRIGHT");
        string.Concat(result.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Inserted).Select(run => run.Text)).Should().Be("X");
        Snapshot(sources).Should().Be(before);
    }

    [Fact]
    public void OutsidePendingRunRevisionIsCopiedWithoutLosingItsMetadata()
    {
        var sources = Sources(2); var run = new Run("outside ") { Revision = RevisionKind.Inserted, RevisionAuthor = "Fixture", RevisionDateXml = "2026-01-01T00:00:00Z" };
        sources[0].Runs.Insert(0, run);
        var result = StoryParagraphRangeEditPlanner.Plan(sources, new(sources[0].Runs[1], 1, 7), Point(sources[^1], 5), "X");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        var copied = result.Paragraphs.Single().Runs[0]; copied.Revision.Should().Be(RevisionKind.Inserted);
        copied.RevisionAuthor.Should().Be("Fixture"); copied.RevisionDateXml.Should().Be(run.RevisionDateXml);
    }

    [Fact]
    public void NoopAndRealFormattingChangeAreDistinctOutcomes()
    {
        var source = new Paragraph("literal"); var start = Point(source, 0); var end = Point(source, 7);
        StoryParagraphRangeEditPlanner.Plan([source], start, start, "").Outcome.Should().Be(StoryParagraphRangeEditOutcome.NoChange);
        StoryParagraphRangeEditPlanner.Plan([source], start, end, "literal").Outcome.Should().Be(StoryParagraphRangeEditOutcome.NoChange);
        var changed = StoryParagraphRangeEditPlanner.Plan([source], start, end, "literal", new RunFormatting { Bold = true });
        changed.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); changed.Paragraphs.Single().Runs.Single().Formatting.Bold.Should().BeTrue();
    }

    [Fact]
    public void RunlessParagraphRangeStillHasARealFinalParagraphAndCaret()
    {
        Paragraph[] sources = [new(), new()];
        var result = StoryParagraphRangeEditPlanner.Plan(sources, new(null, 0, 0), new(null, 0, 0), "");
        result.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); result.Paragraphs.Should().ContainSingle();
        result.Paragraphs[0].Runs.Should().BeEmpty(); result.Caret.SourceRun.Should().BeNull(); result.CaretTextOffset.Should().Be(0);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("\n")]
    public void SourceBoundPublicationOwnsOneExactUndoRedoAndRecapturableAcceptedCaret(string text)
    {
        var sources = Sources(2); var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(sources);
        document.Blocks.Add(table); var original = Snapshot(sources);
        var plan = StoryParagraphRangeEditPlanner.Plan(sources, Point(sources[0], 7), Point(sources[^1], 5), text);
        var command = SourceBoundCellParagraphSpliceCommand.TryCreate(document, 0, [], 0, 0, 0, sources, plan.Paragraphs)!;
        command.Should().NotBeNull(); var bus = new DocumentCommandBus(new Context(document)); bus.Execute(command);
        var accepted = cell.Paragraphs.ToArray(); var after = Snapshot(accepted);
        accepted[plan.CaretParagraphIndex].Runs[plan.Caret.RunIndex].Should().NotBeSameAs(plan.Caret.SourceRun);
        bus.Undo().Should().BeTrue(); cell.Paragraphs.Should().Equal(sources); Snapshot(sources).Should().Be(original);
        bus.CanUndo.Should().BeFalse(); bus.Redo().Should().BeTrue(); cell.Paragraphs.Should().Equal(accepted); Snapshot(accepted).Should().Be(after);
        bus.CanRedo.Should().BeFalse();
    }

    private static Paragraph[] Sources(int count)
    {
        var first = new Paragraph("before LEFT") { StyleId = "First", MarkFormatting = new RunFormatting { Bold = true },
            Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 9, SpaceAfterIsSet = true } };
        var last = new Paragraph("RIGHT after") { StyleId = "Last", MarkFormatting = new RunFormatting { Italic = true } };
        return count == 2 ? [first, last] : [first, new Paragraph("MIDDLE") { StyleId = "Middle" }, last];
    }
    private static StoryParagraphRangePoint Point(Paragraph paragraph, int offset) => new(paragraph.Runs[0], 0, offset);
    private static string Snapshot(IReadOnlyList<Paragraph> paragraphs) => JsonSerializer.Serialize(paragraphs);
    private static string Markers(Paragraph paragraph) => string.Join(",", paragraph.BookmarkBoundaries.Select(marker => $"{marker.PairKey}:{marker.RunIndex}"));
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
