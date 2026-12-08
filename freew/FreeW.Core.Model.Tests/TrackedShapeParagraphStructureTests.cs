using System.Text.Json;

namespace FreeW.Core.Model.Tests;

/// <summary>Behavioral baseline against the existing public planner; no future producer API or ambient revision author.</summary>
public sealed class TrackedShapeParagraphStructureTests
{
    [Theory]
    [InlineData(false, RevisionKind.None)] [InlineData(true, RevisionKind.None)]
    [InlineData(false, RevisionKind.Deleted)] [InlineData(true, RevisionKind.Deleted)]
    public void TrackedEnterInsertsOnlyTheNewMarkAndRetainsTheOriginalTailPolicy(bool grouped, RevisionKind priorMark)
    {
        var source = Source("Source", fields: true); SetPriorMark(source, priorMark); var f = Create(grouped, source);
        var before = Snapshot([source]); var point = new StoryParagraphRangePoint(source.Runs[1], 1, 0);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: true);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        plan.Paragraphs.Should().HaveCount(2); plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("A", "BCACHED");
        plan.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
        AssertPriorMark(plan.Paragraphs[1], priorMark); AssertParagraphPolicy(plan.Paragraphs[0], source); AssertParagraphPolicy(plan.Paragraphs[1], source);
        plan.Paragraphs[0].Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
        plan.Paragraphs[1].Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
        plan.Paragraphs[0].BookmarkNames.Should().Equal("SourceName"); plan.Paragraphs[1].BookmarkNames.Should().BeEmpty();
        plan.Paragraphs[0].BookmarkBoundaries.Should().Equal(new BookmarkBoundary("cross", BookmarkBoundaryKind.Start, 0, "Cross"));
        plan.Paragraphs[1].BookmarkBoundaries.Should().Equal(new BookmarkBoundary("cross", BookmarkBoundaryKind.End, 3),
            new BookmarkBoundary("cut", BookmarkBoundaryKind.Start, 0, "Cut"), new BookmarkBoundary("cut", BookmarkBoundaryKind.End, 0));
        AssertFields(plan.Paragraphs); plan.CaretParagraphIndex.Should().Be(1); plan.CaretTextOffset.Should().Be(0);
        Snapshot([source]).Should().Be(before); AssertDetached(plan, [source], mutablePolicy: true); AssertHistory(f, plan);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TrackedBoundaryJoinKeepsBothParagraphsAndMarksOnlyTheEarlierBoundary(bool grouped)
    {
        var first = Source("First"); var last = Source("Last"); SetPriorMark(last, RevisionKind.Deleted); var f = Create(grouped, first, last);
        var before = Snapshot([first, last]);
        var plan = StoryParagraphRangeEditPlanner.Plan([first, last], new(first.Runs[^1], first.Runs.Count - 1, first.Runs[^1].Text.Length),
            new(last.Runs[0], 0, 0), "", trackRevisions: true);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        plan.Paragraphs.Should().HaveCount(2); plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("AB", "AB");
        plan.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Deleted); AssertPriorMark(plan.Paragraphs[1], RevisionKind.Deleted);
        AssertParagraphPolicy(plan.Paragraphs[0], first); AssertParagraphPolicy(plan.Paragraphs[1], last);
        plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().OnlyContain(run => run.Revision == RevisionKind.None);
        plan.CaretParagraphIndex.Should().Be(0); plan.CaretTextOffset.Should().Be(2);
        Snapshot([first, last]).Should().Be(before); AssertDetached(plan, [first, last], mutablePolicy: true); AssertHistory(f, plan);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TrackedSelectedEnterRetainsDeletedTextRatherThanDeletingItPhysically(bool grouped)
    {
        var source = Source("Selected"); source.Runs.Clear(); source.BookmarkNames.Clear(); source.BookmarkBoundaries.Clear();
        source.Runs.Add(new Run("ABCD") { StyleId = "LiteralStyle" }); var f = Create(grouped, source); var before = Snapshot([source]);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], new(source.Runs[0], 0, 1), new(source.Runs[0], 0, 3), "\n", trackRevisions: true);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("A", "BCD");
        plan.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted); plan.Paragraphs[1].MarkRevision.Should().Be(RevisionKind.None);
        string.Concat(plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Deleted).Select(run => run.Text)).Should().Be("BC");
        string.Concat(plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.None).Select(run => run.Text)).Should().Be("AD");
        plan.CaretParagraphIndex.Should().Be(1); plan.CaretTextOffset.Should().Be(0);
        foreach (var paragraph in plan.Paragraphs) AssertParagraphPolicy(paragraph, source);
        Snapshot([source]).Should().Be(before); AssertDetached(plan, [source], mutablePolicy: true); AssertHistory(f, plan);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TrackedMultilineRangeKeepsOldBoundariesAndUnselectedFieldCaches(bool grouped)
    {
        var first = Source("First"); var last = Source("Last", fields: true);
        first.Runs.Clear(); first.Runs.AddRange([new Run("A"), new Run("BCD")]); first.BookmarkNames.Clear(); first.BookmarkBoundaries.Clear();
        last.Runs[0].Text = "EF"; last.Runs[1].Text = "GH"; last.BookmarkNames.Clear(); last.BookmarkBoundaries.Clear();
        var f = Create(grouped, first, last); var before = Snapshot([first, last]);
        var plan = StoryParagraphRangeEditPlanner.Plan([first, last], new(first.Runs[1], 1, 0), new(last.Runs[0], 0, 2), "X\nY", trackRevisions: true);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("AX", "YBCD", "EFGHCACHED");
        plan.Paragraphs.Select(paragraph => paragraph.MarkRevision).Should().Equal(RevisionKind.Inserted, RevisionKind.Deleted, RevisionKind.None);
        string.Concat(plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Deleted).Select(run => run.Text)).Should().Be("BCDEF");
        string.Concat(plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision == RevisionKind.Inserted).Select(run => run.Text)).Should().Be("XY");
        AssertParagraphPolicy(plan.Paragraphs[0], first); AssertParagraphPolicy(plan.Paragraphs[1], first); AssertParagraphPolicy(plan.Paragraphs[2], last);
        AssertFields(plan.Paragraphs); plan.CaretParagraphIndex.Should().Be(1); plan.CaretTextOffset.Should().Be(1);
        Snapshot([first, last]).Should().Be(before); AssertDetached(plan, [first, last], mutablePolicy: true); AssertHistory(f, plan);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void UntrackedSplitStillUsesTheSameRealShapeAuthorityAndHistory(bool grouped)
    {
        var source = Source("Untracked", fields: true); source.ParagraphFormatRevision = null; var f = Create(grouped, source); f.Document.TrackRevisions = false;
        var point = new StoryParagraphRangePoint(source.Runs[1], 1, 0);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: false);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); plan.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("A", "BCACHED");
        plan.Paragraphs.Should().OnlyContain(paragraph => paragraph.MarkRevision == RevisionKind.None); AssertFields(plan.Paragraphs);
        AssertDetached(plan, [source], mutablePolicy: false); AssertHistory(f, plan);
    }

    [Fact]
    public void TrackedEmptyReplacementAtACollapsedBoundaryIsARealNoChange()
    {
        var source = Source("Noop"); var before = Snapshot([source]); var point = new StoryParagraphRangePoint(source.Runs[1], 1, 0);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "", trackRevisions: true);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.NoChange); plan.Paragraphs.Should().BeEmpty(); Snapshot([source]).Should().Be(before);
    }

    private static void AssertParagraphPolicy(Paragraph actual, Paragraph source)
    {
        actual.StyleId.Should().Be(source.StyleId); actual.Formatting.Should().BeEquivalentTo(source.Formatting);
        actual.MarkFormatting.Should().Be(source.MarkFormatting); actual.ParagraphFormatRevision.Should().NotBeNull();
        actual.ParagraphFormatRevision!.Author.Should().Be("Prior format author"); actual.ParagraphFormatRevision.DateXml.Should().Be("2025-01-02T03:04:05Z");
        actual.ParagraphFormatRevision.PreviousStyle.Should().NotBeNull(); actual.ParagraphFormatRevision.PreviousStyle!.StyleId.Should().BeNull();
        actual.ParagraphFormatRevision.PreviousParagraphFormatting.Should().BeEquivalentTo(source.ParagraphFormatRevision!.PreviousParagraphFormatting);
    }
    private static void SetPriorMark(Paragraph source, RevisionKind kind)
    {
        source.MarkRevision = kind; source.MarkRevisionAuthor = kind == RevisionKind.None ? null : "Prior mark author";
        source.MarkRevisionDateXml = kind == RevisionKind.None ? null : "2025-02-03T04:05:06Z";
    }
    private static void AssertPriorMark(Paragraph actual, RevisionKind kind)
    {
        actual.MarkRevision.Should().Be(kind); actual.MarkRevisionAuthor.Should().Be(kind == RevisionKind.None ? null : "Prior mark author");
        actual.MarkRevisionDateXml.Should().Be(kind == RevisionKind.None ? null : "2025-02-03T04:05:06Z");
    }
    private static void AssertFields(IReadOnlyList<Paragraph> paragraphs)
    {
        var fields = paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.ComplexField is not null).ToArray();
        fields.Should().HaveCount(2); fields[0].ComplexField!.Instruction.Should().Be(" PAGE "); fields[0].Text.Should().Be("CACHED");
        fields[0].FieldLocked.Should().BeTrue(); fields[0].FieldCodeVisible.Should().BeTrue(); fields[0].StyleId.Should().Be("FieldStyle");
        fields[1].ComplexField!.Instruction.Should().Be(" DATE "); fields[1].Text.Should().BeEmpty();
        fields.Should().OnlyContain(run => run.Revision == RevisionKind.None);
    }
    private static void AssertDetached(StoryParagraphRangeEditPlan plan, IReadOnlyList<Paragraph> sources, bool mutablePolicy)
    {
        foreach (var paragraph in plan.Paragraphs)
        {
            sources.Should().NotContain(paragraph);
            foreach (var run in paragraph.Runs) sources.SelectMany(source => source.Runs).Should().NotContain(run);
            if (!mutablePolicy) continue;
            foreach (var source in sources)
            {
                paragraph.Formatting.TabStops.Should().NotBeSameAs(source.Formatting.TabStops);
                paragraph.ParagraphFormatRevision!.PreviousParagraphFormatting.TabStops.Should().NotBeSameAs(source.ParagraphFormatRevision!.PreviousParagraphFormatting.TabStops);
            }
        }
    }
    private static void AssertHistory(Fixture f, StoryParagraphRangeEditPlan plan)
    {
        var target = ShapeTextSourceTarget.ForHeaderFooter(f.Document, 0, true, StoryHeaderFooterSlot.Header, 0, f.Anchor, 1, f.Grouped ? [0] : []);
        target.IsCurrent.Should().BeTrue(); var originalParagraphs = f.Shape.TextParagraphs.ToArray(); var originalRuns = originalParagraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
        var before = Snapshot(originalParagraphs); var expected = Snapshot(plan.Paragraphs); var mirror = f.Drawing.Text;
        var context = new Context(f.Document); var bus = new DocumentCommandBus(context); var beforeIdentity = bus.GetCommittedState().Identity;
        var command = new ReplaceSourceBoundShapeTextParagraphsCommand(target, plan.Paragraphs);
        // The accepted command owns its payload independently of both live source and caller proposal.
        plan.Paragraphs[0].Runs[0].Text = "caller mutation"; Snapshot(originalParagraphs).Should().Be(before);
        bus.Execute(command); Snapshot(f.Shape.TextParagraphs).Should().Be(expected); AssertOuter();
        bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().Equal(originalParagraphs); Snapshot(f.Shape.TextParagraphs).Should().Be(before);
        for (var index = 0; index < originalParagraphs.Length; index++) originalParagraphs[index].Runs.Should().Equal(originalRuns[index]);
        f.Drawing.Text.Should().Be(mirror); bus.GetCommittedState().Identity.Should().Be(beforeIdentity);
        context.RevisionAuthor = "Later author"; f.Document.TrackRevisions = !f.Document.TrackRevisions; bus.RecordExternalMutation();
        bus.Redo().Should().BeTrue(); Snapshot(f.Shape.TextParagraphs).Should().Be(expected); AssertOuter();
        void AssertOuter()
        {
            target.IsCurrent.Should().BeTrue(); f.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(f.Body); f.Body.PlainText.Should().Be("BODY");
            f.Document.Header!.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Anchor); f.Anchor.Runs.Should().Equal(f.Literal, f.Drawing);
            f.Literal.Text.Should().Be("ANCHOR"); f.Drawing.Text.Should().Be(f.Grouped ? string.Empty : f.Shape.PlainText);
        }
    }
    private static Paragraph Source(string style, bool fields = false)
    {
        var paragraph = new Paragraph { StyleId = style, Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 24, TabStops = new List<TabStop> { new(18) } },
            ParagraphFormatRevision = new(ParagraphFormatting.Default with { SpaceAfterPt = 7, TabStops = new List<TabStop> { new(36) } }, "Prior format author", "2025-01-02T03:04:05Z")
                { PreviousStyle = new(null) }, MarkFormatting = new RunFormatting { FontSizePt = 9 } };
        paragraph.Runs.AddRange([new Run("A", new RunFormatting { Bold = true }) { StyleId = "LiteralStyle" }, new Run("B") { StyleId = "LiteralStyle" }]);
        if (fields)
        {
            var cached = Run.ComplexFieldRun(" PAGE ", "CACHED"); cached.FieldLocked = true; cached.FieldCodeVisible = true; cached.StyleId = "FieldStyle";
            paragraph.Runs.AddRange([cached, Run.ComplexFieldRun(" DATE ", "")]);
        }
        paragraph.BookmarkNames.Add("SourceName"); paragraph.BookmarkBoundaries.AddRange([new("cross", BookmarkBoundaryKind.Start, 0, "Cross"),
            new("cross", BookmarkBoundaryKind.End, paragraph.Runs.Count), new("cut", BookmarkBoundaryKind.Start, 1, "Cut"), new("cut", BookmarkBoundaryKind.End, 1)]);
        return paragraph;
    }
    private static Fixture Create(bool grouped, params Paragraph[] paragraphs)
    {
        var shape = new Shape(ShapeKind.TextBox, 120, 80); shape.TextParagraphs.AddRange(paragraphs); Run drawing;
        if (grouped)
        {
            var group = new DrawingGroup(); group.Children.AddRange([shape, new Shape(ShapeKind.Rectangle, 10, 10)]); group.ChildOffsets.AddRange([(0, 0), (140, 0)]);
            drawing = Run.FromDrawingGroup(group);
        }
        else drawing = Run.FromShape(shape);
        var literal = new Run("ANCHOR"); var anchor = new Paragraph(); anchor.Runs.AddRange([literal, drawing]); var body = new Paragraph("BODY");
        var document = new TextDocument { TrackRevisions = true, Header = new HeaderFooter { Paragraphs = { anchor } } }; document.Blocks.Add(body);
        return new(document, shape, anchor, literal, drawing, body, grouped);
    }
    private static string Snapshot(IEnumerable<Paragraph> paragraphs) => JsonSerializer.Serialize(paragraphs.Select(paragraph => new
    {
        paragraph.StyleId, paragraph.Formatting, paragraph.ParagraphFormatRevision, paragraph.MarkFormatting,
        paragraph.MarkRevision, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml,
        Names = paragraph.BookmarkNames.ToArray(), Marks = paragraph.BookmarkBoundaries.Select(marker => new { marker.PairKey, marker.Kind, marker.RunIndex, marker.Name }).ToArray(),
        Runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.Revision, run.RevisionAuthor, run.RevisionDateXml,
            run.FieldKind, run.FieldLocked, run.FieldCodeVisible, run.ComplexField }).ToArray()
    }).ToArray());
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor { get; set; } = "Initial author";
    }
    private sealed record Fixture(TextDocument Document, Shape Shape, Paragraph Anchor, Run Literal, Run Drawing, Paragraph Body, bool Grouped);
}
