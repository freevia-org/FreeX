using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

// These expectations come from Microsoft's published protection/locked-tracking guidance,
// not from a live Word automation witness. See the local baseline's authority receipt.
public sealed class ReviewResolutionProtectionTests
{
    public enum Restriction { ReadOnly, MarkedFinal, TrackChangesOnly, CommentsOnly, FillingForms }

    [Theory]
    [InlineData(Restriction.ReadOnly, RevisionEntryTarget.Run, true)]
    [InlineData(Restriction.MarkedFinal, RevisionEntryTarget.Run, false)]
    [InlineData(Restriction.TrackChangesOnly, RevisionEntryTarget.ParagraphMark, true)]
    [InlineData(Restriction.CommentsOnly, RevisionEntryTarget.ParagraphMark, false)]
    [InlineData(Restriction.FillingForms, RevisionEntryTarget.ParagraphProperties, true)]
    [InlineData(Restriction.TrackChangesOnly, RevisionEntryTarget.ParagraphProperties, false)]
    public void ProtectedSelectiveResolutionRefusesWithoutRetiringItsOriginalTarget(
        Restriction restriction, RevisionEntryTarget kind, bool accept)
    {
        var f = new Fixture(tracking: false);
        var target = f.Capture(kind); // Capture before the protection changes.
        f.Lock(restriction);
        f.AssertReviewNavigation();
        target.IsCurrent(f.Document).Should().BeTrue("ownership is distinct from permission");
        var source = new SourceState(f);
        var committed = f.Commands.GetCommittedState();
        var changes = 0;
        var receipts = new List<DocumentCommittedTransition>();
        f.Commands.Changed += () => changes++;
        using var observer = f.Commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);

        f.Session.Review.TryResolveRevision(target, ResolutionAction(accept)).Should().BeFalse(
            "protected review must refuse the mutation, including when a target was captured before locking");

        source.AssertUnchanged(f);
        f.Commands.CanUndo.Should().BeFalse();
        f.Commands.CanRedo.Should().BeTrue("refusal must preserve the existing redo branch");
        changes.Should().Be(0);
        receipts.Should().BeEmpty();
        f.Commands.GetCommittedState().Should().Be(committed);
        f.AssertReviewNavigation();
        target.IsCurrent(f.Document).Should().BeTrue();

        f.Unlock();
        AssertAcceptedRoundTrip(f, () => f.Session.Review.TryResolveRevision(target, ResolutionAction(accept)),
            () => f.AssertSelectiveResolution(kind, accept));
    }

    [Theory]
    [InlineData(Restriction.ReadOnly, false)]
    [InlineData(Restriction.ReadOnly, true)]
    [InlineData(Restriction.MarkedFinal, false)]
    [InlineData(Restriction.MarkedFinal, true)]
    [InlineData(Restriction.TrackChangesOnly, false)]
    [InlineData(Restriction.TrackChangesOnly, true)]
    [InlineData(Restriction.CommentsOnly, false)]
    [InlineData(Restriction.CommentsOnly, true)]
    [InlineData(Restriction.FillingForms, false)]
    [InlineData(Restriction.FillingForms, true)]
    public void ProtectedBulkResolutionLeavesAllThreeRevisionRolesAndHistoryUntouched(
        Restriction restriction, bool accept)
    {
        var f = new Fixture(tracking: true);
        var targets = f.Session.Review.ListRevisions().Select(entry => f.Session.Review.ResolveRevisionTarget(entry)!).ToArray();
        targets.Should().HaveCount(3);
        f.Lock(restriction);
        f.AssertReviewNavigation();
        targets.Should().OnlyContain(target => target.IsCurrent(f.Document));
        var source = new SourceState(f);
        var committed = f.Commands.GetCommittedState();
        var changes = 0;
        var receipts = new List<DocumentCommittedTransition>();
        f.Commands.Changed += () => changes++;
        using var observer = f.Commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);

        f.Session.Review.TryResolveAllRevisions(ResolutionAction(accept)).Should().BeFalse(
            "bulk resolution must not bypass the same protection that blocks selective review");

        source.AssertUnchanged(f);
        f.Commands.CanUndo.Should().BeFalse();
        f.Commands.CanRedo.Should().BeTrue();
        changes.Should().Be(0);
        receipts.Should().BeEmpty();
        f.Commands.GetCommittedState().Should().Be(committed);
        targets.Should().OnlyContain(target => target.IsCurrent(f.Document));
        f.AssertReviewNavigation();

        f.Unlock();
        AssertAcceptedRoundTrip(f, () => f.Session.Review.TryResolveAllRevisions(ResolutionAction(accept)),
            () => f.AssertAllResolved(accept));
    }

    [Theory]
    [InlineData(RevisionEntryTarget.Run, false)]
    [InlineData(RevisionEntryTarget.Run, true)]
    [InlineData(RevisionEntryTarget.ParagraphMark, false)]
    [InlineData(RevisionEntryTarget.ParagraphMark, true)]
    [InlineData(RevisionEntryTarget.ParagraphProperties, false)]
    [InlineData(RevisionEntryTarget.ParagraphProperties, true)]
    public void TurningTrackingOffDoesNotPreventReviewOfAnyAlreadyPendingRole(RevisionEntryTarget kind, bool accept)
    {
        var f = new Fixture(tracking: false);
        f.Document.TrackRevisions.Should().BeFalse();
        f.AssertReviewNavigation();
        var target = f.Capture(kind);
        AssertAcceptedRoundTrip(f, () => f.Session.Review.TryResolveRevision(target, ResolutionAction(accept)),
            () => f.AssertSelectiveResolution(kind, accept));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnprotectedBulkReviewResolvesTheMixedRolesWithoutRequiringTrackingToStop(bool accept)
    {
        var f = new Fixture(tracking: true);
        f.AssertReviewNavigation();
        AssertAcceptedRoundTrip(f, () => f.Session.Review.TryResolveAllRevisions(ResolutionAction(accept)),
            () => f.AssertAllResolved(accept));
        f.Document.TrackRevisions.Should().BeTrue();
    }

    private static RevisionResolutionAction ResolutionAction(bool accept) =>
        accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject;

    private static void AssertAcceptedRoundTrip(Fixture f, Func<bool> resolve, Action assertResolved)
    {
        var beforeSource = new SourceState(f);
        var before = f.Commands.GetCommittedState();
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        before.Identity.Should().NotBeNull();
        var changes = 0;
        var receipts = new List<DocumentCommittedTransition>();
        f.Commands.Changed += () => changes++;
        using var observer = f.Commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);

        resolve().Should().BeTrue("the same fixture and captured source must be resolvable when unprotected");
        assertResolved();
        f.Commands.CanUndo.Should().BeTrue();
        f.Commands.CanRedo.Should().BeFalse();
        var after = f.Commands.GetCommittedState();
        after.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        after.Identity.Should().NotBe(before.Identity);
        after.ChangeSequence.Should().BeGreaterThan(before.ChangeSequence);
        var resolvedSource = new SourceState(f);

        f.Commands.Undo().Should().BeTrue();
        beforeSource.AssertUnchanged(f);
        var undone = f.Commands.GetCommittedState();
        undone.Availability.Should().Be(before.Availability);
        undone.Identity.Should().Be(before.Identity);
        undone.ChangeSequence.Should().BeGreaterThan(after.ChangeSequence);
        f.Commands.Redo().Should().BeTrue();
        resolvedSource.AssertUnchanged(f);
        assertResolved();
        var redone = f.Commands.GetCommittedState();
        redone.Availability.Should().Be(after.Availability);
        redone.Identity.Should().Be(after.Identity);
        redone.ChangeSequence.Should().BeGreaterThan(undone.ChangeSequence);
        changes.Should().Be(3);
        receipts.Should().HaveCount(3);
    }

    private sealed class Fixture
    {
        internal readonly TextDocument Document = new();
        internal readonly Paragraph RunParagraph = new("Run source");
        internal readonly Paragraph MarkParagraph = new("Mark source");
        internal readonly Paragraph Continuation = new("Continuation source");
        internal readonly Paragraph PropertiesParagraph = new("Properties source");
        internal readonly Paragraph Other = new("Unrelated source");
        internal readonly DocumentEditingSession Session = new(() => "Review source");
        internal readonly FormatRevision RunRevision;
        internal readonly ParagraphFormatRevision PropertiesRevision;
        internal DocumentCommandBus Commands => Session.Commands;

        internal Fixture(bool tracking)
        {
            BuiltInStyles.EnsureSeeded(Document, "Heading1").Should().NotBeNull();
            Document.Styles.Should().ContainKey("Normal");
            var run = RunParagraph.Runs.Single();
            var previous = run.Formatting;
            run.Formatting = previous with { Bold = true };
            RunRevision = new(previous, "Run source", "2026-01-01T00:00:00Z");
            run.FormatRevision = RunRevision;
            MarkParagraph.MarkRevision = RevisionKind.Inserted;
            MarkParagraph.MarkRevisionAuthor = "Mark source";
            MarkParagraph.MarkRevisionDateXml = "2026-01-02T00:00:00Z";
            PropertiesParagraph.StyleId = "Heading1";
            var priorParagraph = PropertiesParagraph.Formatting;
            PropertiesParagraph.Formatting = priorParagraph with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
            PropertiesRevision = new(priorParagraph, "Properties source", "2026-01-03T00:00:00Z")
                { PreviousStyle = new("Normal") };
            PropertiesParagraph.ParagraphFormatRevision = PropertiesRevision;
            Document.Blocks.AddRange([RunParagraph, MarkParagraph, Continuation, PropertiesParagraph, Other]);
            Session.LoadDocument(Document);
            // A real preexisting redo detects no-op history pollution/truncation on a refused review.
            Commands.Execute(new SetParagraphFormattingCommand(4, Other.Formatting with { SpaceBeforePt = 12, SpaceBeforeIsSet = true }));
            Commands.Undo().Should().BeTrue();
            Commands.CanUndo.Should().BeFalse();
            Commands.CanRedo.Should().BeTrue();
            Document.TrackRevisions = tracking;
            AssertReviewNavigation();
        }

        internal RevisionTargetDecision Capture(RevisionEntryTarget kind)
        {
            var entry = Session.Review.ListRevisions().Single(entry => entry.Target == kind);
            var target = Session.Review.ResolveRevisionTarget(entry);
            target.Should().NotBeNull();
            target!.IsCurrent(Document).Should().BeTrue();
            return target;
        }

        internal void AssertReviewNavigation()
        {
            var entries = Session.Review.ListRevisions();
            entries.Select(entry => entry.Target).Should().Equal(
                RevisionEntryTarget.Run, RevisionEntryTarget.ParagraphMark, RevisionEntryTarget.ParagraphProperties);
            foreach (var entry in entries)
            {
                var target = Session.Review.ResolveRevisionTarget(entry);
                target.Should().NotBeNull();
                target!.IsCurrent(Document).Should().BeTrue();
                var navigated = Session.Review.ResolveRevisionTargetAtOrAfterTopLevelBlock(target.TopLevelBlockIndex);
                navigated.Should().NotBeNull();
                RevisionList.IsSameTarget(navigated!.Entry, entry).Should().BeTrue();
            }
        }

        internal void Lock(Restriction restriction)
        {
            Document.MarkedAsFinal = restriction == Restriction.MarkedFinal;
            Document.Protection = new ProtectionSettings(restriction switch
            {
                Restriction.ReadOnly => ProtectionMode.ReadOnly,
                Restriction.TrackChangesOnly => ProtectionMode.TrackChangesOnly,
                Restriction.CommentsOnly => ProtectionMode.CommentsOnly,
                Restriction.FillingForms => ProtectionMode.FillingForms,
                Restriction.MarkedFinal => ProtectionMode.None,
                _ => throw new ArgumentOutOfRangeException(nameof(restriction))
            });
            Session.Review.RestrictEditingPolicy.Protection.Should().BeSameAs(Document.Protection);
            Session.Review.RestrictEditingPolicy.IsMarkedAsFinal.Should().Be(Document.MarkedAsFinal);
            if (restriction == Restriction.TrackChangesOnly)
                Session.Review.RestrictEditingPolicy.ShouldForceTrackChanges.Should().BeTrue();
        }

        internal void Unlock()
        {
            Document.Protection = ProtectionSettings.Unprotected;
            Document.MarkedAsFinal = false;
        }

        internal void AssertSelectiveResolution(RevisionEntryTarget kind, bool accept)
        {
            AssertResolvedRole(kind, accept);
            if (kind != RevisionEntryTarget.Run)
                RunParagraph.Runs.Single().FormatRevision.Should().BeSameAs(RunRevision);
            if (kind != RevisionEntryTarget.ParagraphMark)
            {
                MarkParagraph.MarkRevision.Should().Be(RevisionKind.Inserted);
                Document.Blocks.Should().Contain(MarkParagraph);
                Continuation.PlainText.Should().Be("Continuation source");
            }
            if (kind != RevisionEntryTarget.ParagraphProperties)
            {
                PropertiesParagraph.ParagraphFormatRevision.Should().BeSameAs(PropertiesRevision);
                PropertiesParagraph.StyleId.Should().Be("Heading1");
            }
            Session.Review.ListRevisions().Should().HaveCount(2);
            Other.PlainText.Should().Be("Unrelated source");
        }

        internal void AssertAllResolved(bool accept)
        {
            foreach (var kind in new[] { RevisionEntryTarget.Run, RevisionEntryTarget.ParagraphMark, RevisionEntryTarget.ParagraphProperties })
                AssertResolvedRole(kind, accept);
            TrackChanges.HasRevisions(Document).Should().BeFalse();
            Session.Review.ListRevisions().Should().BeEmpty();
            Other.PlainText.Should().Be("Unrelated source");
        }

        private void AssertResolvedRole(RevisionEntryTarget kind, bool accept)
        {
            switch (kind)
            {
                case RevisionEntryTarget.Run:
                    RunParagraph.Runs.Single().FormatRevision.Should().BeNull();
                    RunParagraph.Runs.Single().Formatting.Bold.Should().Be(accept);
                    RunParagraph.PlainText.Should().Be("Run source");
                    break;
                case RevisionEntryTarget.ParagraphMark when accept:
                    MarkParagraph.MarkRevision.Should().Be(RevisionKind.None);
                    Document.Blocks.Should().Contain(MarkParagraph);
                    Continuation.PlainText.Should().Be("Continuation source");
                    break;
                case RevisionEntryTarget.ParagraphMark:
                    Document.Blocks.Should().NotContain(MarkParagraph);
                    Continuation.PlainText.Should().Be("Mark sourceContinuation source");
                    break;
                case RevisionEntryTarget.ParagraphProperties:
                    PropertiesParagraph.ParagraphFormatRevision.Should().BeNull();
                    PropertiesParagraph.StyleId.Should().Be(accept ? "Heading1" : "Normal");
                    PropertiesParagraph.Formatting.SpaceAfterPt.Should().Be(
                        accept ? 24 : PropertiesRevision.PreviousParagraphFormatting.SpaceAfterPt);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }

    private sealed class SourceState
    {
        private readonly TextDocument _document;
        private readonly ProtectionSettings _protection;
        private readonly Block[] _blocks;
        private readonly Dictionary<string, DocumentStyle> _catalog;
        private readonly (Paragraph Paragraph, ParagraphFormatting Formatting, ParagraphFormatRevision? Revision,
            Run[] Runs, RunFormatting[] RunFormatting, FormatRevision?[] RunRevisions)[] _paragraphs;
        private readonly string _payload;

        internal SourceState(Fixture f)
        {
            _document = f.Document;
            _protection = f.Document.Protection;
            _blocks = f.Document.Blocks.ToArray();
            _catalog = f.Document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
            _paragraphs = f.Document.Blocks.Cast<Paragraph>().Select(paragraph =>
                (paragraph, paragraph.Formatting, paragraph.ParagraphFormatRevision, paragraph.Runs.ToArray(),
                    paragraph.Runs.Select(run => run.Formatting).ToArray(), paragraph.Runs.Select(run => run.FormatRevision).ToArray())).ToArray();
            _payload = Payload(f.Document);
        }

        internal void AssertUnchanged(Fixture f)
        {
            f.Session.Document.Should().BeSameAs(_document);
            f.Document.Protection.Should().BeSameAs(_protection);
            SameObjects(f.Document.Blocks, _blocks);
            f.Document.Styles.Keys.Should().BeEquivalentTo(_catalog.Keys);
            foreach (var pair in _catalog) f.Document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            foreach (var (paragraph, formatting, revision, runs, runFormatting, runRevisions) in _paragraphs)
            {
                paragraph.Formatting.Should().BeSameAs(formatting);
                paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
                SameObjects(paragraph.Runs, runs);
                for (var index = 0; index < runs.Length; index++)
                {
                    runs[index].Formatting.Should().BeSameAs(runFormatting[index]);
                    runs[index].FormatRevision.Should().BeSameAs(runRevisions[index]);
                }
            }
            var payload = Payload(f.Document);
            string.Equals(payload, _payload, StringComparison.Ordinal).Should().BeTrue(
                "the full source payload must remain identical (SHA256 {0} → {1})", Digest(_payload), Digest(payload));
        }

        // TextDocument.Blocks is List<Block>; explicitly include runtime block types so the
        // default serializer cannot omit Paragraph's text/mark/properties payload through that base.
        private static string Payload(TextDocument document) =>
            JsonSerializer.Serialize(new { Document = document, Body = document.Blocks.Cast<object>().ToArray() });
        private static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        private static void SameObjects<T>(IEnumerable<T> actual, IReadOnlyList<T> expected) where T : class
        {
            var items = actual.ToArray();
            items.Should().HaveCount(expected.Count);
            for (var index = 0; index < items.Length; index++) items[index].Should().BeSameAs(expected[index]);
        }
    }
}
