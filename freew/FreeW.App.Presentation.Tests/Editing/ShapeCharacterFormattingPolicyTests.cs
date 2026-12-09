using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ShapeCharacterFormattingPolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrackedStyleOnlyClearAndPublicRejectRestoreCompleteShapeProperties(bool grouped)
    {
        using var f = new Fixture(grouped: grouped, track: true);
        var original = f.Paragraph.Runs.ToArray(); var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState();
        original[1].Formatting.Should().BeSameAs(RunFormatting.Default); original[1].StyleId.Should().Be("CaseUnderline");
        DocumentRunFormattingResolver.Resolve(f.Document, f.Paragraph, original[1]).Underline.Should().BeTrue();
        f.AssertEnvelope(); Export(f, cleared: false, pending: false);

        f.Apply(4, 8, _ => RunFormatting.Default, CharacterStyleUpdate.Clear).Should().BeTrue();
        var selected = f.Paragraph.Runs.Single(run => run.Text == "TAIL"); var revision = selected.FormatRevision;
        selected.StyleId.Should().BeNull(); selected.Formatting.Should().Be(RunFormatting.Default);
        revision.Should().NotBeNull(); revision!.PreviousStyleId.Should().Be("CaseUnderline");
        revision.PreviousFormatting.Should().BeSameAs(RunFormatting.Default);
        revision.Author.Should().Be("Reviewer"); revision.DateXml.Should().Be("2026-01-02T03:04:05Z");
        f.View.Commands.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        var cleared = Snapshot(f.Document); var clearIdentity = f.Open.GetCommittedState().Identity;
        clearIdentity.Should().NotBe(initial.Identity); f.AssertEnvelope(); Export(f, cleared: true, pending: true);
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);

        var entry = f.View.Review.ListRevisions().Should().ContainSingle().Which;
        entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(selected);
        var target = f.View.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        f.View.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeTrue();
        selected.StyleId.Should().Be("CaseUnderline"); selected.Formatting.Should().Be(RunFormatting.Default);
        selected.FormatRevision.Should().BeNull(); f.View.Review.ListRevisions().Should().BeEmpty();
        var rejected = Snapshot(f.Document); var rejectedIdentity = f.Open.GetCommittedState().Identity;
        rejectedIdentity.Should().NotBe(clearIdentity); f.AssertEnvelope(); Export(f, cleared: false, pending: false);

        f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(cleared);
        f.Paragraph.Runs[1].Should().BeSameAs(selected); selected.StyleId.Should().BeNull();
        selected.FormatRevision.Should().BeSameAs(revision); f.Open.GetCommittedState().Identity.Should().Be(clearIdentity);
        f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        SameRuns(f.Paragraph, original); f.Open.GetCommittedState().Identity.Should().Be(initial.Identity);
        f.View.Commands.CanUndo.Should().BeFalse(); Export(f, cleared: false, pending: false);
        f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(cleared);
        f.Paragraph.Runs[1].Should().BeSameAs(selected); selected.FormatRevision.Should().BeSameAs(revision);
        f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(rejected);
        f.Open.GetCommittedState().Identity.Should().Be(rejectedIdentity); f.View.Commands.CanRedo.Should().BeFalse();
        f.VetoCalls.Should().Be(1, "history replays accepted values without retaining an invocation callback");
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Redo);
        f.Faults.Should().BeEmpty(); f.AssertEnvelope(); Export(f, cleared: false, pending: false);
    }

    [Fact]
    public void PartialClearKeepsIndependentBookmarkOffsetsAndExactAcceptedHistory()
    {
        using var f = new Fixture(single: true, bookmark: true);
        var original = f.Paragraph.Runs.ToArray(); var boundaries = f.Paragraph.BookmarkBoundaries.ToArray();
        var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState(); Bookmark(f.Paragraph); BookmarkExport();
        f.Apply(1, 3, _ => RunFormatting.Default, CharacterStyleUpdate.Clear).Should().BeTrue();
        f.Paragraph.Runs.Select(run => run.Text).Should().Equal("a", "bc", "d");
        f.Paragraph.Runs.Select(run => run.StyleId).Should().Equal("CaseUnderline", null, "CaseUnderline");
        f.Paragraph.BookmarkBoundaries.Select(value => value.RunIndex).Should().Equal(0, 3);
        var acceptedRuns = f.Paragraph.Runs.ToArray(); var acceptedBoundaries = f.Paragraph.BookmarkBoundaries.ToArray();
        var accepted = f.Open.GetCommittedState(); var after = Snapshot(f.Document);
        accepted.Identity.Should().NotBe(initial.Identity); Bookmark(f.Paragraph); BookmarkExport(); f.AssertEnvelope();
        f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before); SameRuns(f.Paragraph, original);
        f.Paragraph.BookmarkBoundaries.Should().Equal(boundaries);
        for (var index = 0; index < boundaries.Length; index++) f.Paragraph.BookmarkBoundaries[index].Should().BeSameAs(boundaries[index]);
        f.Open.GetCommittedState().Identity.Should().Be(initial.Identity); BookmarkExport();
        f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after); SameRuns(f.Paragraph, acceptedRuns);
        f.Paragraph.BookmarkBoundaries.Should().Equal(acceptedBoundaries);
        for (var index = 0; index < acceptedBoundaries.Length; index++) f.Paragraph.BookmarkBoundaries[index].Should().BeSameAs(acceptedBoundaries[index]);
        f.Open.GetCommittedState().Identity.Should().Be(accepted.Identity); Bookmark(f.Paragraph); BookmarkExport(); f.AssertEnvelope();
        f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo); f.Faults.Should().BeEmpty();

        void BookmarkExport()
        {
            var snapshot = Snapshot(f.Document);
            using var bytes = new MemoryStream(); DocxWriter.Write(f.Document, bytes); bytes.Position = 0;
            string wirePairKey;
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
            {
                using var part = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(part);
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var start = xml.Descendants(w + "bookmarkStart").Should().ContainSingle().Which;
                var end = xml.Descendants(w + "bookmarkEnd").Should().ContainSingle().Which;
                ((string?)start.Attribute(w + "name")).Should().Be("All");
                var id = start.Attribute(w + "id"); id.Should().NotBeNull(); wirePairKey = id!.Value;
                int.TryParse(wirePairKey, NumberStyles.None, CultureInfo.InvariantCulture, out var numericId).Should().BeTrue();
                numericId.Should().BeGreaterThan(0);
                ((string?)end.Attribute(w + "id")).Should().Be(wirePairKey);
                xml.Descendants().Where(node => node.Name == w + "bookmarkStart" || node.Name == w + "bookmarkEnd")
                    .Select(node => node.Name.LocalName).Should().Equal("bookmarkStart", "bookmarkEnd");
            }
            // PairKey is the writer's newly allocated OOXML w:id, not the source's opaque "all" key.
            bytes.Position = 0; var fresh = DocxReader.Read(bytes); Bookmark(ShapeParagraph(fresh, false), wirePairKey);
            Bookmark(f.Paragraph); // Export must retain the canonical key and original source span.
            Snapshot(f.Document).Should().Be(snapshot);
        }
    }

    [Fact]
    public void PartialExactNoOpPreservesRawSeamsImplicitMarkAndExistingRedo()
    {
        using var f = new Fixture(single: true, styled: false); var original = f.Paragraph.Runs.ToArray();
        f.Apply(0, 4, raw => raw with { Bold = true }, CharacterStyleUpdate.Preserve).Should().BeTrue();
        f.View.Commands.Undo().Should().BeTrue(); SameRuns(f.Paragraph, original);
        var before = Snapshot(f.Document); var state = f.Open.GetCommittedState(); var transitionCount = f.Transitions.Count;
        f.Paragraph.MarkFormatting.Should().BeNull(); f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeTrue();
        f.Apply(1, 3, _ => RunFormatting.Default, CharacterStyleUpdate.Clear).Should().BeTrue();
        SameRuns(f.Paragraph, original); f.Paragraph.Runs.Should().ContainSingle(); f.Paragraph.MarkFormatting.Should().BeNull();
        Snapshot(f.Document).Should().Be(before); f.Open.GetCommittedState().Should().Be(state);
        f.Transitions.Should().HaveCount(transitionCount); f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeTrue();
        f.View.Commands.Redo().Should().BeTrue(); f.Paragraph.Runs.Single().Formatting.Bold.Should().BeTrue();
        f.Paragraph.Runs.Single().StyleId.Should().BeNull(); f.Paragraph.MarkFormatting.Should().BeNull();
        f.AssertEnvelope(); f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void ProviderCannotAdoptEqualReplacementRunShapeOrGroupPath()
    {
        foreach (var replacement in new[] { "run", "shape", "path" })
        {
            using var f = new Fixture(grouped: replacement == "path", track: true);
            var original = f.Paragraph.Runs.ToArray(); var before = Snapshot(f.Document); var state = f.Open.GetCommittedState();
            f.ShapeTarget.IsCurrent.Should().BeTrue();
            f.BeforeAuthor = () =>
            {
                if (replacement == "run") f.Paragraph.Runs[1] = RevisionEditPlanner.CloneRunWithText(original[1], original[1].Text);
                else
                {
                    var equal = DocumentModelCloner.CloneParagraph(f.Anchor, RevisionClonePolicy.Preserve).Runs[1];
                    if (replacement == "shape") f.Drawing.Shape = equal.Shape;
                    else f.Group!.Children[1] = equal.DrawingGroup!.Children[1];
                }
            };
            f.Apply(4, 8, _ => RunFormatting.Default, CharacterStyleUpdate.Clear).Should().BeFalse(replacement);
            f.AuthorCalls.Should().Be(1); f.DateCalls.Should().Be(1);
            f.TransformCalls.Should().Be(0, "original source must be rechecked after providers and before transforming detached values");
            f.VetoCalls.Should().Be(0); Snapshot(f.Document).Should().Be(before);
            original[1].StyleId.Should().Be("CaseUnderline"); original[1].FormatRevision.Should().BeNull();
            ShapeParagraph(f.Document, replacement == "path").Runs[1].StyleId.Should().Be("CaseUnderline");
            f.Open.GetCommittedState().Should().Be(state); f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeFalse();
            f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty(); f.AssertDormant();
        }
    }

    [Fact]
    public void InvocationVetoCannotAuthorizeItsOwnMutationOrReboundSession()
    {
        foreach (var action in new[] { "veto", "mutation", "rebind" })
        {
            using var f = new Fixture(track: true); var before = Snapshot(f.Document); var state = f.Open.GetCommittedState();
            var audit = new DocumentEditingSession(); using var auditLease = f.Open.AttachBodyView(audit);
            var other = TextDocument.CreateEmpty(); other.Blocks.Clear(); other.Blocks.Add(new Paragraph("OTHER"));
            var otherBefore = Snapshot(other); var expected = before;
            f.OnVeto = () =>
            {
                if (action == "mutation") f.Paragraph.Runs[1].Formatting = RunFormatting.Default with { Italic = true };
                if (action == "rebind") f.View.LoadDocument(other);
                expected = Snapshot(f.Document); return action != "veto";
            };
            f.Apply(4, 8, _ => RunFormatting.Default, CharacterStyleUpdate.Clear).Should().BeFalse(action);
            f.AuthorCalls.Should().Be(1); f.DateCalls.Should().Be(1); f.TransformCalls.Should().Be(1); f.VetoCalls.Should().Be(1);
            Snapshot(f.Document).Should().Be(expected, "refusal must not erase the callback's external mutation or publish prepared values");
            f.Paragraph.Runs[1].StyleId.Should().Be("CaseUnderline"); f.Paragraph.Runs[1].FormatRevision.Should().BeNull();
            f.Paragraph.Runs[1].Formatting.Italic.Should().Be(action == "mutation");
            Snapshot(other).Should().Be(otherBefore); f.Open.GetCommittedState().Should().Be(state);
            audit.Commands.CanUndo.Should().BeFalse(); audit.Commands.CanRedo.Should().BeFalse(); auditLease.IsCurrent.Should().BeTrue();
            if (action == "rebind") { f.View.Document.Should().BeSameAs(other); f.Lease.IsCurrent.Should().BeFalse(); }
            else { f.View.Document.Should().BeSameAs(f.Document); f.Lease.IsCurrent.Should().BeTrue(); }
            f.Transitions.Should().BeEmpty(); f.Faults.Should().BeEmpty(); f.AssertDormant();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectedLockedLiteralRefusesWhileAnUnselectedLockedSiblingIsRetained(bool selectedLocked)
    {
        using var f = new Fixture(); var locked = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var lockedRun = f.Paragraph.Runs[selectedLocked ? 1 : 2]; lockedRun.Control = locked;
        var original = f.Paragraph.Runs.ToArray(); var before = Snapshot(f.Document); var initial = f.Open.GetCommittedState();
        f.Apply(4, 8, _ => RunFormatting.Default, CharacterStyleUpdate.Clear).Should().Be(!selectedLocked);
        if (selectedLocked)
        {
            f.AuthorCalls.Should().Be(0); f.DateCalls.Should().Be(0); f.TransformCalls.Should().Be(0); f.VetoCalls.Should().Be(0);
            SameRuns(f.Paragraph, original); Snapshot(f.Document).Should().Be(before); f.Open.GetCommittedState().Should().Be(initial);
            f.View.Commands.CanUndo.Should().BeFalse(); f.View.Commands.CanRedo.Should().BeFalse(); f.Transitions.Should().BeEmpty();
        }
        else
        {
            f.Paragraph.Runs[1].StyleId.Should().BeNull(); f.Paragraph.Runs[1].Control.Should().BeNull();
            f.Paragraph.Runs[2].Control.Should().BeSameAs(locked); f.Paragraph.Runs[2].Formatting.Should().BeSameAs(original[2].Formatting);
            var accepted = f.Open.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity); var after = Snapshot(f.Document);
            f.View.Commands.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before); SameRuns(f.Paragraph, original);
            f.Open.GetCommittedState().Identity.Should().Be(initial.Identity);
            f.View.Commands.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
            f.Open.GetCommittedState().Identity.Should().Be(accepted.Identity); f.Paragraph.Runs[2].Control.Should().BeSameAs(locked);
            f.Transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        }
        f.AssertEnvelope(); f.Faults.Should().BeEmpty(); lockedRun.Control.Should().BeSameAs(locked);
    }

    private static void SameRuns(Paragraph paragraph, IReadOnlyList<Run> expected)
    {
        paragraph.Runs.Should().HaveCount(expected.Count);
        for (var index = 0; index < expected.Count; index++) paragraph.Runs[index].Should().BeSameAs(expected[index]);
    }

    private static void Bookmark(Paragraph paragraph, string pairKey = "all")
    {
        paragraph.PlainText.Should().Be("abcd"); paragraph.BookmarkNames.Should().Equal("All");
        paragraph.BookmarkBoundaries.Select(value => value.PairKey).Should().Equal(pairKey, pairKey);
        paragraph.BookmarkBoundaries.Select(value => value.Kind).Should().Equal(BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End);
        var offsets = paragraph.BookmarkBoundaries.Select(value => paragraph.Runs.Take(value.RunIndex).Sum(run => run.Text.Length)).ToArray();
        offsets.Should().Equal(0, 4); paragraph.PlainText[offsets[0]..offsets[1]].Should().Be("abcd");
    }

    private static void Export(Fixture f, bool cleared, bool pending)
    {
        var before = Snapshot(f.Document); var fresh = Reopen(f.Document); var paragraph = ShapeParagraph(fresh, f.Grouped);
        paragraph.PlainText.Should().Be("LEFTTAILRIGHT"); var run = paragraph.Runs.Single(value => value.Text == "TAIL");
        run.StyleId.Should().Be(cleared ? null : "CaseUnderline"); run.Formatting.Italic.Should().BeFalse(); run.Formatting.Underline.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(fresh, paragraph, run).Underline.Should().Be(!cleared);
        if (pending)
        {
            run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be("CaseUnderline");
            run.FormatRevision.PreviousFormatting.Italic.Should().BeFalse(); run.FormatRevision.PreviousFormatting.Underline.Should().BeFalse();
            run.FormatRevision.Author.Should().Be("Reviewer"); run.FormatRevision.DateXml.Should().Be("2026-01-02T03:04:05Z");
        }
        else run.FormatRevision.Should().BeNull();
        ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be("BODY_TRAP");
        fresh.Styles["CaseUnderline"].Run.Underline.Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
    }

    private static TextDocument Reopen(TextDocument document)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0; return DocxReader.Read(bytes);
    }

    private static Paragraph ShapeParagraph(TextDocument document, bool grouped)
    {
        var drawing = ((Paragraph)document.Blocks[1]).Runs[1];
        var shape = grouped ? drawing.DrawingGroup!.Children[1].Should().BeOfType<Shape>().Which : drawing.Shape!;
        shape.Should().NotBeNull(); return shape.TextParagraphs.Should().ContainSingle().Which;
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun,
        document.DefaultParagraph, document.TrackRevisions, document.DoNotTrackFormatting, document.Protection,
    });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; } = new();
        internal OpenDocumentEditingSession Open { get; }
        internal DocumentEditingSession View { get; }
        internal DocumentEditingViewLease Lease { get; }
        internal ShapeTextSourceTarget ShapeTarget { get; }
        internal Shape Shape { get; }
        internal Paragraph Paragraph { get; }
        internal Paragraph Anchor { get; }
        internal Run Drawing { get; }
        internal DrawingGroup? Group { get; }
        internal bool Grouped { get; }
        internal Action? BeforeAuthor { get; set; }
        internal Func<bool>? OnVeto { get; set; }
        internal int AuthorCalls, DateCalls, TransformCalls, VetoCalls;
        internal List<DocumentCommittedTransition> Transitions { get; } = [];
        internal List<DocumentCommittedObserverFault> Faults { get; } = [];
        private readonly IDisposable _observe;
        private readonly Paragraph _body;
        private readonly Run _bodyRun, _anchorPrefix;
        private readonly string _bodyBefore, _catalog;
        private readonly KeyValuePair<string, DocumentStyle>[] _styles;
        private readonly ParagraphFormatting _paragraphFormatting;
        private readonly RunFormatting? _mark;

        internal Fixture(bool grouped = false, bool track = false, bool single = false, bool styled = true, bool bookmark = false)
        {
            Grouped = grouped; Document.TrackRevisions = track;
            var raw = new RunFormatting { FontFamily = "Carlito", FontSizePt = 12, LanguageTag = "en-US", ColorHex = "#235F91" };
            Document.DefaultRun = raw; Document.Styles["Normal"] = new DocumentStyle
                { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = raw };
            Document.Styles["CaseUnderline"] = new DocumentStyle
                { Id = "CaseUnderline", Name = "Case Underline", Type = StyleType.Character, Run = new() { Underline = true } };
            _bodyRun = new("BODY_TRAP", raw with { Bold = true }); _body = new Paragraph { StyleId = "Normal", Runs = { _bodyRun } };
            Paragraph = new Paragraph { StyleId = "Normal" };
            if (single) Paragraph.Runs.Add(new Run("abcd", RunFormatting.Default) { StyleId = styled ? "CaseUnderline" : null });
            else Paragraph.Runs.AddRange([new Run("LEFT", raw), new Run("TAIL", RunFormatting.Default) { StyleId = "CaseUnderline" },
                new Run("RIGHT", raw with { Italic = true })]);
            if (bookmark)
            {
                Paragraph.BookmarkNames.Add("All"); Paragraph.BookmarkBoundaries.Add(new("all", BookmarkBoundaryKind.Start, 0, "All"));
                Paragraph.BookmarkBoundaries.Add(new("all", BookmarkBoundaryKind.End, 1));
            }
            Shape = new Shape(ShapeKind.TextBox, 220, 100, "#FFFFFF"); Shape.TextParagraphs.Add(Paragraph);
            if (grouped)
            {
                Group = new DrawingGroup { WidthPt = 300, HeightPt = 140 };
                Group.Children.Add(new Shape(ShapeKind.Rectangle, 20, 20, "#FFFFFF")); Group.Children.Add(Shape);
                Group.ChildOffsets.Add((0, 0)); Group.ChildOffsets.Add((40, 20)); Drawing = Run.FromDrawingGroup(Group);
            }
            else Drawing = Run.FromShape(Shape);
            _anchorPrefix = new Run("ANCHOR", raw); Anchor = new Paragraph { StyleId = "Normal", Runs = { _anchorPrefix, Drawing } };
            Document.Blocks.Add(_body); Document.Blocks.Add(Anchor);
            Open = new OpenDocumentEditingSession(Document);
            View = new DocumentEditingSession(() => { AuthorCalls++; BeforeAuthor?.Invoke(); return "Reviewer"; },
                () => { DateCalls++; return "2026-01-02T03:04:05Z"; });
            Lease = Open.AttachBodyView(View); ShapeTarget = ShapeTextSourceTarget.ForBody(Document, 1, Anchor, 1, grouped ? [1] : null);
            ShapeTarget.IsCurrent.Should().BeTrue(); Open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            _paragraphFormatting = Paragraph.Formatting; _mark = Paragraph.MarkFormatting;
            _bodyBefore = JsonSerializer.Serialize(_body); _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(_styles);
            _observe = Open.ObserveCommittedTransitions(Transitions.Add, Faults.Add);
        }

        internal bool Apply(int from, int to, Func<RunFormatting, RunFormatting> transform, CharacterStyleUpdate update) =>
            View.TryApplyShapeLiteralCharacterFormatting(ShapeTarget, 0, Paragraph, from, to,
                raw => { TransformCalls++; return transform(raw); }, update,
                () => { VetoCalls++; return OnVeto?.Invoke() ?? true; });

        internal void AssertDormant()
        {
            Open.Document.Should().BeSameAs(Document); Document.Blocks[0].Should().BeSameAs(_body); _body.Runs.Single().Should().BeSameAs(_bodyRun);
            JsonSerializer.Serialize(_body).Should().Be(_bodyBefore); Document.Blocks[1].Should().BeSameAs(Anchor);
            Anchor.Runs[0].Should().BeSameAs(_anchorPrefix); _anchorPrefix.Text.Should().Be("ANCHOR"); Anchor.Runs[1].Should().BeSameAs(Drawing);
            JsonSerializer.Serialize(Document.Styles.ToArray()).Should().Be(_catalog);
            foreach (var style in _styles) Document.Styles[style.Key].Should().BeSameAs(style.Value);
        }

        internal void AssertEnvelope()
        {
            AssertDormant(); Lease.IsCurrent.Should().BeTrue(); View.Document.Should().BeSameAs(Document);
            if (Grouped) { Drawing.DrawingGroup.Should().BeSameAs(Group); Group!.Children[1].Should().BeSameAs(Shape); Drawing.Text.Should().BeEmpty(); }
            else { Drawing.Shape.Should().BeSameAs(Shape); Drawing.Text.Should().Be(Paragraph.PlainText); }
            Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(Paragraph);
            Paragraph.Formatting.Should().BeSameAs(_paragraphFormatting); Paragraph.MarkFormatting.Should().BeSameAs(_mark);
        }

        public void Dispose() { _observe.Dispose(); Lease.Dispose(); Open.Dispose(); }
    }
}
