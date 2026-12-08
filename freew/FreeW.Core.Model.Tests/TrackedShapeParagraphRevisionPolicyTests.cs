namespace FreeW.Core.Model.Tests;

public sealed class TrackedShapeParagraphRevisionPolicyTests
{
    private const string Author = "Accepted author";
    private const string Date = "2026-03-04T05:06:07Z";

    [Theory]
    [InlineData(RevisionKind.Inserted)] [InlineData(RevisionKind.Deleted)]
    public void ExplicitSplitStampBelongsToTheNewBoundaryAndSurvivesAcceptedReplay(RevisionKind prior)
    {
        var source = new Paragraph("AB") { MarkRevision = prior, MarkRevisionAuthor = "Prior author", MarkRevisionDateXml = "2025-01-02T03:04:05Z" };
        var point = new StoryParagraphRangePoint(source.Runs[0], 0, 1);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); AssertPlan(plan.Paragraphs);
        source.MarkRevision.Should().Be(prior); source.PlainText.Should().Be("AB");
        var shape = new Shape(ShapeKind.TextBox, 120, 80); shape.TextParagraphs.Add(source);
        var drawing = Run.FromShape(shape); var anchor = new Paragraph(); anchor.Runs.Add(drawing);
        var document = new TextDocument { TrackRevisions = true, Header = new HeaderFooter { Paragraphs = { anchor } } }; document.Blocks.Add(new Paragraph("BODY"));
        var context = new Context(document); var bus = new DocumentCommandBus(context);
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true, StoryHeaderFooterSlot.Header, 0, anchor, 0);
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(target, plan.Paragraphs)); AssertPlan(shape.TextParagraphs);
        bus.Undo().Should().BeTrue(); shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(source); source.MarkRevision.Should().Be(prior);
        context.RevisionAuthor = "Later author"; document.TrackRevisions = false; bus.RecordExternalMutation();
        bus.Redo().Should().BeTrue(); AssertPlan(shape.TextParagraphs);
        void AssertPlan(IReadOnlyList<Paragraph> paragraphs)
        {
            paragraphs.Should().HaveCount(2); paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
            paragraphs[0].MarkRevisionAuthor.Should().Be(Author); paragraphs[0].MarkRevisionDateXml.Should().Be(Date);
            paragraphs[1].MarkRevision.Should().Be(prior); paragraphs[1].MarkRevisionAuthor.Should().Be("Prior author"); paragraphs[1].MarkRevisionDateXml.Should().Be("2025-01-02T03:04:05Z");
            paragraphs.SelectMany(paragraph => paragraph.Runs).Should().OnlyContain(run => run.Revision == RevisionKind.None);
        }
    }

    [Theory]
    [InlineData("join")] [InlineData("range")] [InlineData("multiline")]
    public void ExplicitStampIsUsedOnlyForTheNewDeletionInsertionAndBoundary(string operation)
    {
        var first = new Paragraph("ABCD"); var last = new Paragraph("EFGH");
        var start = operation == "join" ? new StoryParagraphRangePoint(first.Runs[0], 0, 4) : new StoryParagraphRangePoint(first.Runs[0], 0, 1);
        var end = new StoryParagraphRangePoint(last.Runs[0], 0, operation == "join" ? 0 : 2);
        var replacement = operation == "join" ? "" : operation == "range" ? "X" : "X\nY";
        var plan = StoryParagraphRangeEditPlanner.Plan([first, last], start, end, replacement, trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        var marks = plan.Paragraphs.Where(paragraph => paragraph.MarkRevision != RevisionKind.None).ToArray();
        marks.Should().HaveCount(operation == "multiline" ? 2 : 1); marks.Should().OnlyContain(paragraph => paragraph.MarkRevisionAuthor == Author && paragraph.MarkRevisionDateXml == Date);
        if (operation != "join")
        {
            var runs = plan.Paragraphs.SelectMany(paragraph => paragraph.Runs).Where(run => run.Revision != RevisionKind.None).ToArray();
            runs.Should().NotBeEmpty(); runs.Should().OnlyContain(run => run.RevisionAuthor == Author && run.RevisionDateXml == Date);
            string.Concat(runs.Where(run => run.Revision == RevisionKind.Deleted).Select(run => run.Text)).Should().Be("BCDEF");
            string.Concat(runs.Where(run => run.Revision == RevisionKind.Inserted).Select(run => run.Text)).Should().Be(operation == "range" ? "X" : "XY");
        }
        first.PlainText.Should().Be("ABCD"); last.PlainText.Should().Be("EFGH"); first.MarkRevision.Should().Be(RevisionKind.None);
    }

    [Theory]
    [InlineData("Prior author")] [InlineData("Other author")]
    public void APendingInsertedBoundaryCannotBeOverwrittenWithADeletedMark(string author)
    {
        var first = new Paragraph("AB") { MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Prior author", MarkRevisionDateXml = "2025-01-02T03:04:05Z" };
        var last = new Paragraph("CD"); var runs = first.Runs.ToArray();
        var plan = StoryParagraphRangeEditPlanner.Plan([first, last], new(first.Runs[0], 0, 2), new(last.Runs[0], 0, 0), "", trackRevisions: true, revisionAuthor: author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); plan.RefusalReason.Should().Contain("inserted paragraph mark");
        first.Runs.Should().Equal(runs); first.MarkRevision.Should().Be(RevisionKind.Inserted); first.MarkRevisionAuthor.Should().Be("Prior author");
        first.MarkRevisionDateXml.Should().Be("2025-01-02T03:04:05Z"); last.PlainText.Should().Be("CD");
    }

    [Fact]
    public void AnAlreadyDeletedBoundaryIsNoChangeWithoutRestampingItsOldAuthor()
    {
        var first = new Paragraph("AB") { MarkRevision = RevisionKind.Deleted, MarkRevisionAuthor = "Prior author", MarkRevisionDateXml = "2025-01-02T03:04:05Z" };
        var last = new Paragraph("CD");
        var plan = StoryParagraphRangeEditPlanner.Plan([first, last], new(first.Runs[0], 0, 2), new(last.Runs[0], 0, 0), "", trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.NoChange); plan.Paragraphs.Should().BeEmpty();
        first.MarkRevisionAuthor.Should().Be("Prior author"); first.MarkRevisionDateXml.Should().Be("2025-01-02T03:04:05Z");
    }

    [Fact]
    public void DeletingTheSameAuthorsUnacceptedTextWithdrawsOnlyThatText()
    {
        var source = new Paragraph("ABCD"); source.Runs[0].Revision = RevisionKind.Inserted; source.Runs[0].RevisionAuthor = Author; source.Runs[0].RevisionDateXml = "2025-01-02T03:04:05Z";
        var plan = StoryParagraphRangeEditPlanner.Plan([source], new(source.Runs[0], 0, 1), new(source.Runs[0], 0, 3), "", trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); plan.Paragraphs.Single().PlainText.Should().Be("AD");
        plan.Paragraphs.Single().Runs.Should().OnlyContain(run => run.Revision == RevisionKind.Inserted && run.RevisionAuthor == Author && run.RevisionDateXml == "2025-01-02T03:04:05Z");
        source.PlainText.Should().Be("ABCD"); source.Runs[0].Revision.Should().Be(RevisionKind.Inserted); plan.CaretTextOffset.Should().Be(1);
    }

    [Theory]
    [InlineData(null)] [InlineData("Other author")]
    public void UnknownOrOtherAuthorsPendingTextIsNotConvertedToANewDeletion(string? author)
    {
        var source = new Paragraph("ABCD"); source.Runs[0].Revision = RevisionKind.Inserted; source.Runs[0].RevisionAuthor = author is null ? null : "Prior author";
        var plan = StoryParagraphRangeEditPlanner.Plan([source], new(source.Runs[0], 0, 1), new(source.Runs[0], 0, 3), "", trackRevisions: true, revisionAuthor: author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); plan.RefusalReason.Should().Contain("pending insertion");
        source.PlainText.Should().Be("ABCD"); source.Runs[0].Revision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void ExactRunBoundaryKeepsEmptyFieldAndObjectOnTheirAuthoredSides()
    {
        var source = new Paragraph("A"); var field = Run.ComplexFieldRun(" PAGE ", ""); var pageBreak = Run.PageBreak(); source.Runs.AddRange([field, pageBreak, new Run("B")]);
        var point = new StoryParagraphRangePoint(field, 1, 0, AfterAtomic: true); var original = source.Runs.ToArray(); var before = source.PlainText;
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); plan.Paragraphs.Should().HaveCount(2);
        plan.Paragraphs[0].Runs.Should().ContainSingle(run => run.ComplexField != null).Which.ComplexField!.Instruction.Should().Be(" PAGE ");
        plan.Paragraphs[0].Runs.Should().NotContain(run => run.IsPageBreak); plan.Paragraphs[1].Runs.Should().ContainSingle(run => run.IsPageBreak);
        plan.Paragraphs[1].Runs.Should().NotContain(run => run.ComplexField != null); source.Runs.Should().Equal(original); source.PlainText.Should().Be(before);
        plan.Caret.AfterAtomic.Should().BeFalse(); plan.Caret.SourceRun.Should().BeSameAs(plan.Paragraphs[1].Runs[0]);
    }

    [Fact]
    public void SelectedWholeFieldNeedsAnAtomicRevisionPlanInsteadOfRawTextSplicing()
    {
        var source = new Paragraph("A"); var field = Run.ComplexFieldRun(" PAGE ", "CACHE"); source.Runs.AddRange([field, new Run("B")]); var original = source.Runs.ToArray();
        var plan = StoryParagraphRangeEditPlanner.Plan([source], new(field, 1, 0), new(field, 1, 5, AfterAtomic: true), "", trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); plan.RefusalReason.Should().Contain("atomic"); source.Runs.Should().Equal(original); field.Text.Should().Be("CACHE");
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void StructuralOwnerGuardsRefuseWithoutChangingTheLiveSource(bool spanning)
    {
        var source = new Paragraph("AB");
        if (spanning) source.SpanningFieldStart = new ComplexField(" IF ");
        else source.BlockContentControl = new(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var point = new StoryParagraphRangePoint(source.Runs[0], 0, 1); var original = source.Runs.ToArray();
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: true, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Refused); source.Runs.Should().Equal(original); source.PlainText.Should().Be("AB");
    }

    [Fact]
    public void OmittedRevisionArgumentsDoNotInventAnAuthorOrClock()
    {
        var source = new Paragraph("AB"); var point = new StoryParagraphRangePoint(source.Runs[0], 0, 1);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: true);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned); plan.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
        plan.Paragraphs[0].MarkRevisionAuthor.Should().BeNull(); plan.Paragraphs[0].MarkRevisionDateXml.Should().BeNull();
    }

    [Fact]
    public void UntrackedCallsDoNotApplyExplicitRevisionStampArguments()
    {
        var source = new Paragraph("AB"); var point = new StoryParagraphRangePoint(source.Runs[0], 0, 1);
        var plan = StoryParagraphRangeEditPlanner.Plan([source], point, point, "\n", trackRevisions: false, revisionAuthor: Author, revisionDateXml: Date);
        plan.Outcome.Should().Be(StoryParagraphRangeEditOutcome.Planned);
        plan.Paragraphs.Should().OnlyContain(paragraph => paragraph.MarkRevision == RevisionKind.None && paragraph.MarkRevisionAuthor == null && paragraph.MarkRevisionDateXml == null);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor { get; set; } = "Ambient author must not be used";
    }
}
