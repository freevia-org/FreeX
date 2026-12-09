using System.Text.Json;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class HeaderFooterShapeCurrentRevisionTargetTests
{
    [Fact]
    public void GroupedFooterPointChoosesItsContainingRunAndNeverWrapsToBodyOrEarlierRevisions()
    {
        using var f = new Fixture(); var initial = f.Open.GetCommittedState(); var before = Snapshot(f.Document);
        var bodyRevision = f.Body.Runs[0].FormatRevision; var earlier = f.Paragraph.Runs[1].FormatRevision;
        var later = f.Later.Runs[0].FormatRevision; var pending = f.TargetRun.FormatRevision!;
        var runs = f.Paragraph.Runs.ToArray(); var changes = 0; f.Open.Changed += () => changes++;
        f.View.Review.CanResolveRevisions.Should().BeTrue();
        f.View.Review.ResolveRevisionTargetAtOrAfterHeaderFooterShapePoint(f.Target, 1, f.Later,
            new(f.Later.Runs[0], 0, f.Later.PlainText.Length)).Should().BeNull("Current cannot wrap out of its textbox point");
        var target = f.Resolve(); target.Should().NotBeNull();
        target!.Entry.Paragraph.Should().BeSameAs(f.Paragraph); target.Entry.Run.Should().BeSameAs(f.TargetRun);
        Snapshot(f.Document).Should().Be(before); changes.Should().Be(0); f.Open.GetCommittedState().Should().Be(initial);
        f.View.Review.TryResolveRevision(target, RevisionResolutionAction.Reject).Should().BeTrue();
        f.TargetRun.FormatRevision.Should().BeNull(); f.TargetRun.StyleId.Should().Be("Prior");
        f.TargetRun.Formatting.Should().Be(pending.PreviousFormatting); Unrelated();
        var accepted = f.Open.GetCommittedState(); var after = Snapshot(f.Document); changes.Should().Be(1);
        f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        f.TargetRun.FormatRevision.Should().BeSameAs(pending); f.Paragraph.Runs.Should().Equal(runs); Unrelated();
        f.Open.GetCommittedState().Identity.Should().Be(initial.Identity);
        f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after); Unrelated();
        f.Open.GetCommittedState().Identity.Should().Be(accepted.Identity); changes.Should().Be(3);

        void Unrelated()
        {
            f.Body.Runs[0].FormatRevision.Should().BeSameAs(bodyRevision);
            f.Paragraph.Runs[1].FormatRevision.Should().BeSameAs(earlier); f.Later.Runs[0].FormatRevision.Should().BeSameAs(later);
            f.Document.FinalSectionHeadersFooters.Footer.Should().BeSameAs(f.Story);
            f.Target.Shape.Should().BeSameAs(f.Shape); f.Group.Children[1].Should().BeSameAs(f.Shape);
            f.Shape.TextParagraphs.Should().Equal(f.Paragraph, f.Later);
        }
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("stale-group")]
    [InlineData("aliased-run")]
    public void UnavailableOriginalFooterRunRefusesWithoutChoosingAnotherPendingRevision(string change)
    {
        using var f = new Fixture(); var pending = f.TargetRun.FormatRevision;
        if (change == "locked") f.TargetRun.Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        if (change == "stale-group")
        {
            var copy = DocumentModelCloner.CloneParagraph(f.Anchor, RevisionClonePolicy.Preserve);
            f.Group.Children[1] = copy.Runs[1].DrawingGroup!.Children[1];
        }
        if (change == "aliased-run") f.Body.Runs[0] = f.TargetRun;
        var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState(); var changes = 0;
        f.Open.Changed += () => changes++;
        f.View.Review.CanResolveRevisions.Should().BeTrue();
        f.Resolve().Should().BeNull(change); Snapshot(f.Document).Should().Be(before);
        f.TargetRun.FormatRevision.Should().BeSameAs(pending); f.Open.GetCommittedState().Should().Be(initial);
        f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeFalse(); changes.Should().Be(0);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document = TextDocument.CreateEmpty();
        internal readonly Paragraph Body, Anchor, Paragraph, Later;
        internal readonly Run TargetRun;
        internal readonly Shape Shape;
        internal readonly DrawingGroup Group;
        internal readonly HeaderFooter Story;
        internal readonly ShapeTextSourceTarget Target;
        internal readonly OpenDocumentEditingSession Open;
        internal readonly DocumentEditingSession View;
        private readonly DocumentEditingViewLease _lease;
        internal Fixture()
        {
            Document.Blocks.Clear(); Document.Styles.Clear();
            foreach (var id in new[] { "Current", "Prior" }) Document.Styles[id] = new DocumentStyle
                { Id = id, Name = id, Type = StyleType.Character, Run = RunFormatting.Default };
            Run Pending(string text) => new(text, new RunFormatting { Bold = true })
            {
                StyleId = "Current", FormatRevision = new(new RunFormatting { Italic = true }, "Reviewer", "2026-01-02T03:04:05Z")
                    { PreviousStyleId = "Prior" }
            };
            Body = new Paragraph { Runs = { Pending("BODY_TRAP") } }; Document.Blocks.Add(Body);
            var earlier = Pending("OLD"); earlier.Formatting = earlier.Formatting with { Underline = true };
            TargetRun = Pending("TAIL"); Paragraph = new Paragraph { Runs = { new Run("LEFT"), earlier, TargetRun } };
            Later = new Paragraph { Runs = { Pending("LATER") } };
            Shape = new Shape(ShapeKind.TextBox, 220, 100); Shape.TextParagraphs.AddRange([Paragraph, Later]);
            Group = new DrawingGroup { WidthPt = 260, HeightPt = 120 };
            Group.Children.Add(new Shape(ShapeKind.Rectangle, 10, 10)); Group.Children.Add(Shape);
            Group.ChildOffsets.Add((0, 0)); Group.ChildOffsets.Add((20, 10));
            Anchor = new Paragraph { Runs = { new Run("ANCHOR"), Run.FromDrawingGroup(Group) } };
            Story = new HeaderFooter { Paragraphs = { Anchor } }; Document.Footer = Story;
            Open = new OpenDocumentEditingSession(Document); View = new DocumentEditingSession(); _lease = Open.AttachBodyView(View);
            Target = ShapeTextSourceTarget.ForHeaderFooter(Document, 0, true, StoryHeaderFooterSlot.Footer, 0, Anchor, 1, [1]);
        }
        internal RevisionTargetDecision? Resolve() => View.Review.ResolveRevisionTargetAtOrAfterHeaderFooterShapePoint(
            Target, 0, Paragraph, new(TargetRun, 2, 1));
        public void Dispose() { _lease.Dispose(); Open.Dispose(); }
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Blocks = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters, Styles = document.Styles.ToArray() });
}
