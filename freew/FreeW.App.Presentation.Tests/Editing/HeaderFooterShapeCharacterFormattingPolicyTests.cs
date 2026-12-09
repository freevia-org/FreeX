using System.Text.Json;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class HeaderFooterShapeCharacterFormattingPolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcceptedClearRetainsTheOriginalGraphAndInverseWhileTrackedRedoRefuses(bool grouped)
    {
        using var f = new Fixture(grouped); var original = f.Paragraph.Runs.ToArray();
        var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState();
        f.Target.IsCurrent.Should().BeTrue(); f.Apply().Should().BeTrue();
        // Initial preparation and the existing shared binding may both read the author.
        // Freeze actual acceptance counts; replay must not invoke any provider again.
        var authorCallsAfterApply = f.AuthorCalls;
        var dateCallsAfterApply = f.DateCalls; var vetoCallsAfterApply = f.VetoCalls;
        authorCallsAfterApply.Should().BeGreaterThan(0);
        dateCallsAfterApply.Should().Be(1); vetoCallsAfterApply.Should().Be(1);
        f.Paragraph.PlainText.Should().Be("LEFTTAILRIGHT"); f.Paragraph.Runs[1].StyleId.Should().BeNull();
        f.Paragraph.Runs[1].Formatting.Should().Be(RunFormatting.Default); f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
        var accepted = f.Open.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
        f.View.Commands.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        var after = Snapshot(f.Document); var acceptedRuns = f.Paragraph.Runs.ToArray(); f.AssertOwners();
        f.Paragraph.BookmarkBoundaries.Select(x => x.RunIndex).Should().Equal(0, 3);

        f.Document.TrackRevisions = true; // Undo is the accepted inverse, not new tracked formatting.
        f.View.Commands.Undo().Should().BeTrue(); SameRuns(f.Paragraph, original); Snapshot(f.Document).Should().Be(before);
        f.Open.GetCommittedState().Identity.Should().Be(initial.Identity);
        Action redo = () => f.View.Commands.Redo(); redo.Should().Throw<InvalidOperationException>();
        SameRuns(f.Paragraph, original); f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeTrue();
        f.Open.GetCommittedState().Identity.Should().Be(initial.Identity); Snapshot(f.Document).Should().Be(before);
        f.Document.TrackRevisions = false; f.View.Commands.Redo().Should().BeTrue();
        SameRuns(f.Paragraph, acceptedRuns); Snapshot(f.Document).Should().Be(after);
        f.Open.GetCommittedState().Identity.Should().Be(accepted.Identity); f.AssertOwners();
        f.AuthorCalls.Should().Be(authorCallsAfterApply);
        f.DateCalls.Should().Be(dateCallsAfterApply); f.VetoCalls.Should().Be(vetoCallsAfterApply);
        f.Transitions.Select(x => x.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        f.Faults.Should().BeEmpty();
    }

    [Theory]
    [InlineData("readonly")]
    [InlineData("tracking")]
    [InlineData("track-only")]
    [InlineData("final")]
    [InlineData("forms")]
    public void UnavailableHfFormattingRefusesBeforeAnyProviderOrHistory(string policy)
    {
        using var f = new Fixture();
        if (policy == "readonly") f.Document.Protection = new(ProtectionMode.ReadOnly);
        if (policy == "tracking") f.Document.TrackRevisions = true;
        if (policy == "track-only") f.Document.Protection = new(ProtectionMode.TrackChangesOnly);
        if (policy == "final") f.Document.MarkedAsFinal = true;
        if (policy == "forms") f.Document.Protection = new(ProtectionMode.FillingForms);
        var before = Snapshot(f.Document); var state = f.Open.GetCommittedState(); var runs = f.Paragraph.Runs.ToArray();
        f.Apply().Should().BeFalse(); SameRuns(f.Paragraph, runs); Snapshot(f.Document).Should().Be(before);
        f.AuthorCalls.Should().Be(0); f.DateCalls.Should().Be(0); f.VetoCalls.Should().Be(0);
        f.Open.GetCommittedState().Should().Be(state); f.View.Commands.CanUndo.Should().BeFalse();
        f.View.Commands.CanRedo.Should().BeFalse(); f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty(); f.AssertOwners();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectedContentLockRefusesButAnUnselectedLockedSiblingIsRetained(bool selected)
    {
        using var f = new Fixture(grouped: true);
        var locked = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        f.Paragraph.Runs[selected ? 1 : 2].Control = locked;
        var before = Snapshot(f.Document); var original = f.Paragraph.Runs.ToArray(); var initial = f.Open.GetCommittedState();
        f.Apply().Should().Be(!selected);
        if (selected)
        {
            f.AuthorCalls.Should().Be(0); f.DateCalls.Should().Be(0); f.VetoCalls.Should().Be(0);
            f.Open.GetCommittedState().Should().Be(initial); f.View.Commands.CanUndo.Should().BeFalse();
        }
        else
        {
            f.Paragraph.Runs[1].StyleId.Should().BeNull(); f.Paragraph.Runs[2].Control.Should().BeSameAs(locked);
            f.View.Commands.Undo().Should().BeTrue(); SameRuns(f.Paragraph, original);
            f.View.Commands.Redo().Should().BeTrue(); f.Paragraph.Runs[2].Control.Should().BeSameAs(locked);
            f.Paragraph.Runs[1].StyleId.Should().BeNull(); f.View.Commands.Undo().Should().BeTrue();
        }
        SameRuns(f.Paragraph, original); Snapshot(f.Document).Should().Be(before); f.AssertOwners(); f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void AuthorCannotAdoptAnEqualReplacementRunGroupChildOrStoryAttachment()
    {
        foreach (var replace in new[] { "run", "group", "story" })
        {
            using var f = new Fixture(grouped: replace == "group"); var initial = f.Open.GetCommittedState();
            var before = Snapshot(f.Document); var selected = f.Paragraph.Runs[1];
            f.BeforeAuthor = () =>
            {
                if (replace == "run") f.Paragraph.Runs[1] = RevisionEditPlanner.CloneRunWithText(selected, selected.Text);
                else if (replace == "group")
                {
                    var cloned = DocumentModelCloner.CloneParagraph(f.Anchor, RevisionClonePolicy.Preserve);
                    f.Group!.Children[1] = cloned.Runs[1].DrawingGroup!.Children[1];
                }
                else f.Document.FinalSectionHeadersFooters.Header = new HeaderFooter { Paragraphs = { f.Anchor } };
            };
            f.Apply().Should().BeFalse(replace); f.AuthorCalls.Should().Be(1);
            f.DateCalls.Should().Be(0, "a refused author must not invoke the next provider"); f.VetoCalls.Should().Be(0);
            selected.StyleId.Should().Be("CaseUnderline"); Snapshot(f.Document).Should().Be(before);
            f.Open.GetCommittedState().Should().Be(initial); f.View.Commands.CanUndo.Should().BeFalse();
            f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty();
        }
    }

    [Fact]
    public void DateOrInvocationCannotPublishAfterTheirOwnMutationRebindOrRefusal()
    {
        foreach (var change in new[] { "date", "veto", "mutation", "rebind" })
        {
            using var f = new Fixture(); var initial = f.Open.GetCommittedState();
            var before = Snapshot(f.Document); var expected = before;
            var foreign = TextDocument.CreateEmpty(); var otherBefore = Snapshot(foreign);
            var audit = new DocumentEditingSession(); using var auditLease = f.Open.AttachBodyView(audit);
            if (change == "date") f.BeforeDate = () =>
            {
                f.Paragraph.Runs[1].Formatting = new RunFormatting { Italic = true };
                expected = Snapshot(f.Document);
            };
            f.OnVeto = () =>
            {
                if (change == "mutation") f.Paragraph.Runs[1].Formatting = new RunFormatting { Italic = true };
                if (change == "rebind") f.View.LoadDocument(foreign);
                expected = Snapshot(f.Document); return change != "veto";
            };
            f.Apply().Should().BeFalse(change); f.AuthorCalls.Should().Be(1); f.DateCalls.Should().Be(1);
            f.VetoCalls.Should().Be(change == "date" ? 0 : 1);
            Snapshot(f.Document).Should().Be(expected); Snapshot(foreign).Should().Be(otherBefore);
            f.Paragraph.Runs[1].StyleId.Should().Be("CaseUnderline"); f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
            audit.Commands.CanUndo.Should().BeFalse(); audit.Commands.CanRedo.Should().BeFalse();
            f.Open.GetCommittedState().Should().Be(initial); f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty();
        }
    }

    [Fact]
    public void ExactDefaultClearNoopPreservesAnExistingRedoAndImplicitMark()
    {
        using var f = new Fixture(styled: false); var original = f.Paragraph.Runs.ToArray();
        var textPlan = StoryParagraphRunEditPlanner.PlanReplace(f.Paragraph, 4, 8, [new Run("PAST")]); textPlan.Should().NotBeNull();
        f.View.Commands.Execute(new EditShapeTextParagraphCommand(f.Target, 0, f.Paragraph, textPlan!));
        f.View.Commands.Undo().Should().BeTrue(); SameRuns(f.Paragraph, original);
        var before = Snapshot(f.Document); var state = f.Open.GetCommittedState(); var transitions = f.Transitions.Count;
        f.Apply().Should().BeTrue(); SameRuns(f.Paragraph, original); Snapshot(f.Document).Should().Be(before);
        f.Open.GetCommittedState().Should().Be(state); f.Transitions.Should().HaveCount(transitions);
        f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeTrue(); f.Paragraph.MarkFormatting.Should().BeNull();
        f.View.Commands.Redo().Should().BeTrue(); f.Paragraph.PlainText.Should().Be("LEFTPASTRIGHT");
        f.VetoCalls.Should().Be(1); f.Faults.Should().BeEmpty();
    }

    private static void SameRuns(Paragraph paragraph, IReadOnlyList<Run> runs)
    {
        paragraph.Runs.Should().HaveCount(runs.Count);
        for (var index = 0; index < runs.Count; index++) paragraph.Runs[index].Should().BeSameAs(runs[index]);
    }
    // Policy flags are intentionally outside this payload snapshot, so accepted inverse/redo
    // tests can independently change tracking without disguising any canonical graph mutation.
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Blocks = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters, Styles = document.Styles.ToArray() });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; } = TextDocument.CreateEmpty();
        internal Paragraph Paragraph { get; } = new();
        internal Paragraph Anchor { get; } = new();
        internal Shape Shape { get; }
        internal DrawingGroup? Group { get; }
        internal Run Drawing { get; }
        internal HeaderFooter Story { get; }
        internal ShapeTextSourceTarget Target { get; }
        internal OpenDocumentEditingSession Open { get; }
        internal DocumentEditingSession View { get; }
        private readonly DocumentEditingViewLease _lease;
        private readonly IDisposable _observe;
        private readonly DocumentStyle _style;
        private readonly Paragraph _body;
        internal Action? BeforeAuthor, BeforeDate;
        internal Func<bool>? OnVeto;
        internal int AuthorCalls, DateCalls, VetoCalls;
        internal List<DocumentCommittedTransition> Transitions { get; } = [];
        internal List<DocumentCommittedObserverFault> Faults { get; } = [];

        internal Fixture(bool grouped = false, bool styled = true)
        {
            Document.Blocks.Clear(); Document.Styles.Clear();
            _style = new DocumentStyle { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character,
                Run = new RunFormatting { Underline = true } }; Document.Styles.Add(_style.Id, _style);
            _body = new Paragraph("BODY_TRAP"); Document.Blocks.Add(_body);
            Paragraph.Runs.AddRange([new Run("LEFT"), new Run("TAIL") { StyleId = styled ? _style.Id : null }, new Run("RIGHT")]);
            Paragraph.BookmarkNames.Add("All"); Paragraph.BookmarkBoundaries.Add(new("all", BookmarkBoundaryKind.Start, 0, "All"));
            Paragraph.BookmarkBoundaries.Add(new("all", BookmarkBoundaryKind.End, 3));
            Shape = new Shape(ShapeKind.TextBox, 220, 100); Shape.TextParagraphs.Add(Paragraph);
            if (grouped)
            {
                Group = new DrawingGroup { WidthPt = 260, HeightPt = 120 };
                Group.Children.Add(new Shape(ShapeKind.Rectangle, 10, 10)); Group.Children.Add(Shape);
                Group.ChildOffsets.Add((0, 0)); Group.ChildOffsets.Add((20, 10)); Drawing = Run.FromDrawingGroup(Group);
            }
            else Drawing = Run.FromShape(Shape);
            Anchor.Runs.AddRange([new Run("ANCHOR"), Drawing]); Story = new HeaderFooter { Paragraphs = { Anchor } };
            if (grouped) Document.FinalSectionHeadersFooters.Footer = Story; else Document.FinalSectionHeadersFooters.Header = Story;
            Open = new OpenDocumentEditingSession(Document);
            View = new DocumentEditingSession(() => { AuthorCalls++; BeforeAuthor?.Invoke(); return "Reviewer"; },
                () => { DateCalls++; BeforeDate?.Invoke(); return "2026-01-02T03:04:05Z"; });
            _lease = Open.AttachBodyView(View);
            Target = ShapeTextSourceTarget.ForHeaderFooter(Document, 0, true,
                grouped ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header, 0, Anchor, 1, grouped ? [1] : null);
            _observe = Open.ObserveCommittedTransitions(Transitions.Add, Faults.Add);
        }
        internal bool Apply() => View.TryClearHeaderFooterShapeLiteralCharacterFormatting(Target, 0, Paragraph, 4, 8,
            () => { VetoCalls++; return OnVeto?.Invoke() ?? true; });
        internal void AssertOwners()
        {
            Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(_body); _body.PlainText.Should().Be("BODY_TRAP");
            Target.Shape.Should().BeSameAs(Shape); Target.AnchorRun.Should().BeSameAs(Drawing);
            Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(Paragraph);
            Story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(Anchor); Anchor.Runs[1].Should().BeSameAs(Drawing);
            Document.Styles[_style.Id].Should().BeSameAs(_style); Document.Styles.Should().ContainSingle();
        }
        public void Dispose() { _observe.Dispose(); _lease.Dispose(); Open.Dispose(); }
    }
}
