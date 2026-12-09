using System.Text.Json;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class HeaderFooterShapeGeneralFormattingPolicyTests
{
    [Theory]
    [InlineData("ordinary", false)]
    [InlineData("tracked", true)]
    [InlineData("suppressed", false)]
    [InlineData("forced", true)]
    public void OneComposedPatchCapturesCompletePriorPropertiesUnderTheOriginalPolicy(string policy, bool tracked)
    {
        using var f = new Fixture(grouped: policy == "forced");
        f.Document.TrackRevisions = policy is "tracked" or "suppressed";
        f.Document.DoNotTrackFormatting = policy is "suppressed" or "forced";
        if (policy == "forced") f.Document.Protection = new(ProtectionMode.TrackChangesOnly);
        var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState(); var raw = f.Paragraph.Runs[1].Formatting;
        var preparation = f.Capture(); preparation.Should().NotBeNull();
        f.AuthorCalls.Should().Be(0); f.DateCalls.Should().Be(0); f.VetoCalls.Should().Be(0);
        Snapshot(f.Document).Should().Be(before); f.View.IsHeaderFooterShapeCharacterFormattingCurrent(preparation!).Should().BeTrue();
        var transformCalls = 0;
        f.Apply(preparation!, value =>
        {
            transformCalls++;
            return value.WithCharacterSpacingPt(1.25) with { FontFamily = "Cambria", FontSizePt = 16, Italic = true, ColorHex = "#123456" };
        }).Should().BeTrue();
        transformCalls.Should().Be(1); f.VetoCalls.Should().Be(1);
        var selected = f.Paragraph.Runs.Single(run => run.Text == "TAIL");
        selected.StyleId.Should().Be("CaseUnderline"); selected.Formatting.FontFamily.Should().Be("Cambria");
        selected.Formatting.FontSizePt.Should().Be(16); selected.Formatting.Italic.Should().BeTrue();
        selected.Formatting.ColorHex.Should().Be("#123456"); selected.Formatting.CharacterSpacingPt.Should().Be(1.25);
        if (tracked)
        {
            selected.FormatRevision.Should().NotBeNull(); selected.FormatRevision!.PreviousFormatting.Should().Be(raw);
            selected.FormatRevision.PreviousStyleId.Should().Be("CaseUnderline"); selected.FormatRevision.Author.Should().Be("Reviewer");
            selected.FormatRevision.DateXml.Should().Be("2026-01-02T03:04:05Z");
        }
        else selected.FormatRevision.Should().BeNull();
        f.Transitions.Select(x => x.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
        f.View.Commands.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        var accepted = Snapshot(f.Document); var state = f.Open.GetCommittedState(); var authorCalls = f.AuthorCalls;
        f.AssertEnvelope(); Export(f, selected.FormatRevision is not null);
        f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before); f.View.Commands.CanUndo.Should().BeFalse();
        f.Open.GetCommittedState().Identity.Should().Be(initial.Identity);
        f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(accepted);
        f.Open.GetCommittedState().Identity.Should().Be(state.Identity); f.AuthorCalls.Should().Be(authorCalls); f.DateCalls.Should().Be(1); f.VetoCalls.Should().Be(1);
        if (tracked)
        {
            var entry = f.View.Review.ListRevisions().Should().ContainSingle().Which;
            var target = f.View.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
            if (policy == "forced")
            {
                // Track-only permits tracked formatting, not accepting/rejecting its revisions.
                f.View.Review.CanResolveRevisions.Should().BeFalse();
                var beforeProtectedReject = f.Open.GetCommittedState();
                beforeProtectedReject.Identity.Should().Be(state.Identity);
                f.View.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeFalse();
                Snapshot(f.Document).Should().Be(accepted); f.Open.GetCommittedState().Should().Be(beforeProtectedReject);
                f.Document.Protection.Mode.Should().Be(ProtectionMode.TrackChangesOnly);
                f.AuthorCalls.Should().Be(authorCalls); f.DateCalls.Should().Be(1); f.VetoCalls.Should().Be(1);
                f.Transitions.Select(x => x.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                    DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
            }
            else
            {
                f.View.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeTrue();
                Snapshot(f.Document).Should().Be(before); f.Paragraph.Runs[1].StyleId.Should().Be("CaseUnderline");
                f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
                var callsAfterReject = f.AuthorCalls;
                f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(accepted);
                f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
                f.AuthorCalls.Should().Be(callsAfterReject);
            }
        }
        f.AssertEnvelope(); f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void RepeatedTrackedPatchesKeepTheEarliestRawStyleSnapshot()
    {
        using var f = new Fixture(); f.Document.TrackRevisions = true;
        var raw = f.Paragraph.Runs[1].Formatting;
        f.Apply(f.Capture()!, value => value with { Italic = true }).Should().BeTrue();
        var first = f.Paragraph.Runs[1].FormatRevision; first.Should().NotBeNull();
        var secondPreparation = f.Capture(); secondPreparation.Should().NotBeNull();
        f.Apply(secondPreparation!, value => value with { ColorHex = "#234567", FontSizePt = 18 }).Should().BeTrue();
        f.Paragraph.Runs[1].FormatRevision.Should().BeSameAs(first);
        first!.PreviousFormatting.Should().Be(raw); first.PreviousStyleId.Should().Be("CaseUnderline");
        f.View.Commands.Undo().Should().BeTrue(); f.Paragraph.Runs[1].Formatting.Italic.Should().BeTrue();
        f.Paragraph.Runs[1].Formatting.ColorHex.Should().BeNull(); f.Paragraph.Runs[1].FormatRevision.Should().BeSameAs(first);
        f.View.Commands.Undo().Should().BeTrue(); f.Paragraph.Runs[1].Formatting.Should().Be(raw); f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
        f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.Redo().Should().BeTrue(); f.View.Commands.Redo().Should().BeTrue();
        f.Paragraph.Runs[1].FormatRevision.Should().BeSameAs(first); f.AssertEnvelope(); f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void AcceptedTrackedFontReplayDoesNotAdoptALaterTrackingDecision()
    {
        using var f = new Fixture(grouped: true); f.Document.TrackRevisions = true;
        f.Apply(f.Capture()!, value => value with { Italic = true }).Should().BeTrue();
        var revision = f.Paragraph.Runs[1].FormatRevision; revision.Should().NotBeNull();
        var after = Snapshot(f.Document); var calls = f.AuthorCalls;
        f.Document.TrackRevisions = false; f.Document.DoNotTrackFormatting = true;
        f.View.Commands.Undo().Should().BeTrue(); f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
        f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
        f.Paragraph.Runs[1].FormatRevision.Should().BeSameAs(revision); f.AuthorCalls.Should().Be(calls);
        f.DateCalls.Should().Be(1); f.VetoCalls.Should().Be(1); f.AssertEnvelope(); f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void CapturedPreparationCannotAdoptPolicySourceOrSessionDrift()
    {
        foreach (var change in new[] { "tracking", "suppression", "run", "paragraph", "session" })
        {
            using var f = new Fixture(); var prep = f.Capture(); prep.Should().NotBeNull();
            var initial = f.Open.GetCommittedState(); var foreign = TextDocument.CreateEmpty();
            if (change == "tracking") f.Document.TrackRevisions = true;
            if (change == "suppression") f.Document.DoNotTrackFormatting = true;
            if (change == "run") f.Paragraph.Runs[1] = RevisionEditPlanner.CloneRunWithText(f.Paragraph.Runs[1], "TAIL");
            if (change == "paragraph") f.Shape.TextParagraphs[0] = DocumentModelCloner.CloneParagraph(f.Paragraph, RevisionClonePolicy.Preserve);
            if (change == "session") f.View.LoadDocument(foreign);
            var afterChange = Snapshot(f.Document); var foreignBefore = Snapshot(foreign);
            f.View.IsHeaderFooterShapeCharacterFormattingCurrent(prep!).Should().BeFalse(change);
            var transformed = false; f.Apply(prep!, value => { transformed = true; return value with { Italic = true }; }).Should().BeFalse(change);
            transformed.Should().BeFalse(); f.AuthorCalls.Should().Be(0); f.DateCalls.Should().Be(0); f.VetoCalls.Should().Be(0);
            Snapshot(f.Document).Should().Be(afterChange); Snapshot(foreign).Should().Be(foreignBefore);
            f.Open.GetCommittedState().Should().Be(initial); f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty();
        }
    }

    [Fact]
    public void EveryProviderTransformAndVetoBoundaryRechecksTheOriginalSource()
    {
        foreach (var boundary in new[] { "author", "date", "transform", "veto" })
        {
            using var f = new Fixture(); var prep = f.Capture(); prep.Should().NotBeNull();
            var initial = f.Open.GetCommittedState(); var expected = Snapshot(f.Document);
            void ChangeSource() { f.Paragraph.Runs[1].Formatting = new RunFormatting { Hidden = true }; expected = Snapshot(f.Document); }
            if (boundary == "author") f.BeforeAuthor = ChangeSource;
            if (boundary == "date") f.BeforeDate = ChangeSource;
            if (boundary == "veto") f.OnVeto = () => { ChangeSource(); return true; };
            var transforms = 0;
            f.Apply(prep!, value => { transforms++; if (boundary == "transform") ChangeSource(); return value with { Italic = true }; }).Should().BeFalse(boundary);
            f.AuthorCalls.Should().Be(1); f.DateCalls.Should().Be(boundary == "author" ? 0 : 1);
            transforms.Should().Be(boundary is "author" or "date" ? 0 : 1); f.VetoCalls.Should().Be(boundary == "veto" ? 1 : 0);
            Snapshot(f.Document).Should().Be(expected); f.Paragraph.Runs[1].StyleId.Should().Be("CaseUnderline");
            f.Paragraph.Runs[1].FormatRevision.Should().BeNull(); f.Open.GetCommittedState().Should().Be(initial);
            f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectedLocksRefuseButUnselectedLockedLiteralSurvives(bool selectedLocked)
    {
        using var f = new Fixture(); var control = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        f.Paragraph.Runs[selectedLocked ? 1 : 2].Control = control;
        var before = Snapshot(f.Document); var prep = f.Capture();
        if (selectedLocked)
        {
            prep.Should().BeNull(); f.AuthorCalls.Should().Be(0); f.Transitions.Should().BeEmpty();
            f.View.Commands.CanUndo.Should().BeFalse();
        }
        else
        {
            prep.Should().NotBeNull(); f.Apply(prep!, value => value with { ColorHex = "#345678" }).Should().BeTrue();
            f.Paragraph.Runs[2].Control.Should().BeSameAs(control); f.View.Commands.Undo().Should().BeTrue();
            Snapshot(f.Document).Should().Be(before); f.View.Commands.Redo().Should().BeTrue();
            f.Paragraph.Runs[2].Control.Should().BeSameAs(control); f.View.Commands.Undo().Should().BeTrue();
        }
        Snapshot(f.Document).Should().Be(before); f.AssertEnvelope(); f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void TrackedNoopDoesNotCreateRevisionOrConsumeExistingRedo()
    {
        using var f = new Fixture(); var plan = StoryParagraphRunEditPlanner.PlanReplace(f.Paragraph, 4, 8, [new Run("PAST")]);
        plan.Should().NotBeNull(); f.View.Commands.Execute(new EditShapeTextParagraphCommand(f.Target, 0, f.Paragraph, plan!));
        f.View.Commands.Undo().Should().BeTrue(); var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState();
        f.Document.TrackRevisions = true; var count = f.Transitions.Count;
        f.Apply(f.Capture()!, value => value).Should().BeTrue();
        Snapshot(f.Document).Should().Be(before); f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
        f.Open.GetCommittedState().Should().Be(initial); f.Transitions.Should().HaveCount(count);
        f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeTrue();
        f.View.Commands.Redo().Should().BeTrue(); f.Paragraph.PlainText.Should().Be("LEFTPASTRIGHT");
        f.VetoCalls.Should().Be(1); f.Faults.Should().BeEmpty();
    }

    private static void Export(Fixture f, bool tracked)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(f.Document, stream); stream.Position = 0;
        var reopened = DocxReader.Read(stream); var story = f.Group is null ? reopened.FinalSectionHeadersFooters.Header : reopened.FinalSectionHeadersFooters.Footer;
        story.Should().NotBeNull(); var drawing = story!.Paragraphs.Single().Runs[1];
        var shape = f.Group is null ? drawing.Shape : drawing.DrawingGroup!.Children[1] as Shape;
        shape.Should().NotBeNull(); var paragraph = shape!.TextParagraphs.Single();
        paragraph.PlainText.Should().Be("LEFTTAILRIGHT"); var selected = paragraph.Runs.Single(x => x.Text == "TAIL");
        selected.StyleId.Should().Be("CaseUnderline"); selected.Formatting.ColorHex.Should().Be("#123456");
        selected.Formatting.FontFamily.Should().Be("Cambria"); selected.Formatting.FontSizePt.Should().Be(16);
        if (tracked) { selected.FormatRevision.Should().NotBeNull(); selected.FormatRevision!.PreviousStyleId.Should().Be("CaseUnderline"); }
        else selected.FormatRevision.Should().BeNull();
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Blocks = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters, Styles = document.Styles.ToArray() });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; } = TextDocument.CreateEmpty();
        internal Paragraph Paragraph { get; } = new();
        internal Paragraph Anchor { get; } = new();
        internal Shape Shape { get; }
        internal DrawingGroup? Group { get; }
        internal HeaderFooter Story { get; }
        internal ShapeTextSourceTarget Target { get; }
        internal OpenDocumentEditingSession Open { get; }
        internal DocumentEditingSession View { get; }
        private readonly DocumentEditingViewLease _lease;
        private readonly IDisposable _observe;
        private readonly Run _drawing;
        private readonly Paragraph _body;
        private readonly DocumentStyle _style;
        internal Action? BeforeAuthor, BeforeDate;
        internal Func<bool>? OnVeto;
        internal int AuthorCalls, DateCalls, VetoCalls;
        internal List<DocumentCommittedTransition> Transitions { get; } = [];
        internal List<DocumentCommittedObserverFault> Faults { get; } = [];
        internal Fixture(bool grouped = false)
        {
            Document.Blocks.Clear(); Document.Styles.Clear();
            _style = new DocumentStyle { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character,
                Run = new RunFormatting { Underline = true } }; Document.Styles.Add(_style.Id, _style);
            _body = new Paragraph("BODY_TRAP"); Document.Blocks.Add(_body);
            Paragraph.Runs.AddRange([new Run("LEFT"), new Run("TAIL") { StyleId = _style.Id }, new Run("RIGHT")]);
            Shape = new Shape(ShapeKind.TextBox, 220, 100); Shape.TextParagraphs.Add(Paragraph);
            if (grouped)
            {
                Group = new DrawingGroup { WidthPt = 260, HeightPt = 120 };
                Group.Children.Add(new Shape(ShapeKind.Rectangle, 10, 10)); Group.Children.Add(Shape);
                Group.ChildOffsets.Add((0, 0)); Group.ChildOffsets.Add((20, 10)); _drawing = Run.FromDrawingGroup(Group);
            }
            else _drawing = Run.FromShape(Shape);
            Anchor.Runs.AddRange([new Run("ANCHOR"), _drawing]); Story = new HeaderFooter { Paragraphs = { Anchor } };
            if (grouped) Document.FinalSectionHeadersFooters.Footer = Story; else Document.FinalSectionHeadersFooters.Header = Story;
            Open = new OpenDocumentEditingSession(Document);
            View = new DocumentEditingSession(() => { AuthorCalls++; BeforeAuthor?.Invoke(); return "Reviewer"; },
                () => { DateCalls++; BeforeDate?.Invoke(); return "2026-01-02T03:04:05Z"; });
            _lease = Open.AttachBodyView(View);
            Target = ShapeTextSourceTarget.ForHeaderFooter(Document, 0, true,
                grouped ? StoryHeaderFooterSlot.Footer : StoryHeaderFooterSlot.Header, 0, Anchor, 1, grouped ? [1] : null);
            _observe = Open.ObserveCommittedTransitions(Transitions.Add, Faults.Add);
        }
        internal ShapeCharacterFormattingPreparation? Capture() => View.CaptureHeaderFooterShapeCharacterFormatting(Target, 0, Paragraph, 4, 8);
        internal bool Apply(ShapeCharacterFormattingPreparation prep, Func<RunFormatting, RunFormatting> transform) =>
            View.TryApplyHeaderFooterShapeCharacterFormatting(prep, transform, CharacterStyleUpdate.Preserve,
                () => { VetoCalls++; return OnVeto?.Invoke() ?? true; });
        internal void AssertEnvelope()
        {
            Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(_body); _body.PlainText.Should().Be("BODY_TRAP");
            Story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(Anchor); Anchor.Runs[1].Should().BeSameAs(_drawing);
            Target.Shape.Should().BeSameAs(Shape); Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(Paragraph);
            Document.Styles[_style.Id].Should().BeSameAs(_style); Paragraph.PlainText.Should().Be("LEFTTAILRIGHT");
        }
        public void Dispose() { _observe.Dispose(); _lease.Dispose(); Open.Dispose(); }
    }
}
