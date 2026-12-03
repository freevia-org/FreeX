using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class NoteReferenceMarkEditingTests
{
    private static readonly RunFormatting MarkerFormatting = new() { FontSizePt = 7, ColorHex = "#B02020" };
    private static readonly RunFormatting LiteralFormatting = new() { FontSizePt = 12, ColorHex = "#235F91" };
    private static readonly RunFormatting MarkFormatting = new()
    {
        FontSizePt = 20, TextEffects = new RunTextEffects().WithContextualAlternates(true),
    };

    [Theory]
    [InlineData(NoteReferenceMarkKind.Footnote)]
    [InlineData(NoteReferenceMarkKind.Endnote)]
    public void CanonicalAndRevisionClonersKeepMarkerIdentityFormattingStyleAndOrder(NoteReferenceMarkKind kind)
    {
        var source = ParagraphWithMarker(kind, 1);
        var marker = MarkerIn(source);
        marker.Revision = RevisionKind.Inserted;
        marker.RevisionAuthor = "Review";
        var originalRuns = source.Runs.ToArray();
        foreach (var policy in new[] { RevisionClonePolicy.Preserve, RevisionClonePolicy.Strip })
        {
            var clone = DocumentModelCloner.CloneParagraph(source, policy);
            clone.Should().NotBeSameAs(source);
            clone.PlainText.Should().Be("AB");
            clone.Runs.Should().HaveCount(3);
            var copied = MarkerIn(clone);
            copied.Should().BeSameAs(clone.Runs[1]).And.NotBeSameAs(marker);
            AssertMarker(copied, kind);
            copied.Revision.Should().Be(policy == RevisionClonePolicy.Preserve ? RevisionKind.Inserted : RevisionKind.None);
            var sidecarClone = CloneNoteParagraph(source, kind, policy);
            sidecarClone.Should().NotBeSameAs(source);
            AssertMarker(MarkerIn(sidecarClone), kind);
            MarkerIn(sidecarClone).Should().NotBeSameAs(marker);
            copied.StyleId = "ChangedCloneStyle";
            copied.Formatting = LiteralFormatting;
            source.Runs.Should().Equal(originalRuns);
            AssertMarker(marker, kind);
        }
        var revisionCopy = RevisionEditPlanner.CloneRunWithText(marker, string.Empty);
        revisionCopy.Should().NotBeSameAs(marker);
        AssertMarker(revisionCopy, kind);
        revisionCopy.Revision.Should().Be(RevisionKind.Inserted);
    }

    [Theory]
    [InlineData(NoteReferenceMarkKind.Footnote, 0)]
    [InlineData(NoteReferenceMarkKind.Endnote, 1)]
    [InlineData(NoteReferenceMarkKind.Footnote, 2)]
    [InlineData(NoteReferenceMarkKind.Endnote, 2)]
    public void SplitAtTheMarkerCutKeepsExactlyOneMarkerOnTheExistingTailBoundary(
        NoteReferenceMarkKind kind, int cut)
    {
        var source = ParagraphWithMarker(kind, cut);
        var original = source.Runs.ToArray();
        var reference = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        var referenceTail = RevisionEditPlanner.SplitParagraph(reference, cut);
        var split = StoryParagraphRunEditPlanner.PlanSplit(source, cut);

        split.Should().NotBeNull();
        split!.Select(paragraph => paragraph.PlainText).Should().Equal("AB"[..cut], "AB"[cut..]);
        split[0].Runs.Should().NotContain(run => run.NoteReferenceMark.HasValue);
        MarkerIn(split[1]).Should().BeSameAs(split[1].Runs[0]);
        AssertMarker(MarkerIn(split[1]), kind);
        split.SelectMany(paragraph => paragraph.Runs).Count(run => run.NoteReferenceMark.HasValue).Should().Be(1);
        split[0].Runs.Select(run => run.NoteReferenceMark).Should().Equal(reference.Runs.Select(run => run.NoteReferenceMark));
        split[1].Runs.Select(run => run.NoteReferenceMark).Should().Equal(referenceTail.Runs.Select(run => run.NoteReferenceMark));
        source.Runs.Should().Equal(original);
        source.PlainText.Should().Be("AB");
        AssertMarker(MarkerIn(source), kind);
    }

    [Theory]
    [InlineData(NoteReferenceMarkKind.Footnote, false)]
    [InlineData(NoteReferenceMarkKind.Endnote, false)]
    [InlineData(NoteReferenceMarkKind.Footnote, true)]
    public void MarkerOnlyTypingUsesTheAuthoredParagraphMarkLikeAnOrdinaryEmptyParagraph(
        NoteReferenceMarkKind kind, bool emptyLiteral)
    {
        var source = new Paragraph { MarkFormatting = MarkFormatting, StyleId = "NoteTextStyle" };
        source.Runs.Add(NewMarker(kind));
        if (emptyLiteral) source.Runs.Add(new Run(string.Empty, LiteralFormatting));
        var original = source.Runs.ToArray();
        var ordinary = new Paragraph { MarkFormatting = MarkFormatting, StyleId = "NoteTextStyle" };
        if (emptyLiteral) ordinary.Runs.Add(new Run(string.Empty, LiteralFormatting));
        var expected = StoryParagraphRunEditPlanner.TypingRun(ordinary, 0, "X");
        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");

        ParagraphMarkFormatting.IsOrdinaryEmpty(source).Should().BeFalse();
        ParagraphMarkFormatting.CanUseRawSeedForTyping(source).Should().BeTrue();
        ParagraphMarkFormatting.CanUseRawSeedForTyping(ordinary).Should().BeTrue();
        ParagraphMarkFormatting.GetRawSeed(source).Should().BeSameAs(MarkFormatting);
        expected.Formatting.Should().BeSameAs(MarkFormatting);
        typed.Formatting.Should().BeSameAs(expected.Formatting);
        RunContextualAlternatesCodec.Read(typed.Formatting.TextEffects?.ContextualAlternates).Should().BeTrue();
        typed.NoteReferenceMark.Should().BeNull();
        typed.StyleId.Should().BeNull();
        var plan = StoryParagraphRunEditPlanner.PlanReplace(source, 0, 0, [typed]);
        plan.Should().NotBeNull();
        source.Runs.Should().Equal(original);
        AssertMarker(MarkerIn(source), kind);
        plan!.ApplyTo(source);
        source.PlainText.Should().Be("X");
        // Existing generic policy inserts literal text before zero-width runs at the cut.
        source.Runs[0].Text.Should().Be("X");
        source.Runs[0].NoteReferenceMark.Should().BeNull();
        source.Runs[0].Formatting.Should().BeSameAs(MarkFormatting);
        AssertMarker(MarkerIn(source), kind);
        source.MarkFormatting.Should().BeSameAs(MarkFormatting);
    }

    [Fact]
    public void MarkerFormattingIsNotATypingSeedWithoutAnAuthoredParagraphMark()
    {
        var source = new Paragraph();
        source.Runs.Add(NewMarker(NoteReferenceMarkKind.Endnote));
        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");
        typed.Formatting.Should().BeSameAs(RunFormatting.Default);
        typed.StyleId.Should().BeNull(); typed.NoteReferenceMark.Should().BeNull();
        ParagraphMarkFormatting.CanUseRawSeedForTyping(source).Should().BeTrue();
        ParagraphMarkFormatting.GetRawSeed(source).Should().BeSameAs(RunFormatting.Default);
        AssertMarker(MarkerIn(source), NoteReferenceMarkKind.Endnote);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void NoteMarkerDoesNotMakeAnEmptyFieldControlOrImageEligibleForTheParagraphMarkSeed(int payload)
    {
        var source = new Paragraph { MarkFormatting = MarkFormatting };
        source.Runs.Add(NewMarker(NoteReferenceMarkKind.Endnote));
        var other = payload switch
        {
            0 => Run.ComplexFieldRun(" DATE ", string.Empty),
            1 => new Run(string.Empty, LiteralFormatting)
                { Control = new ContentControl(ContentControlKind.PlainText), StyleId = "ControlStyle" },
            _ => Run.FromImage(new InlineImage(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="), 1, 1)),
        };
        source.Runs.Add(other);
        var original = source.Runs.ToArray();
        ParagraphMarkFormatting.CanUseRawSeedForTyping(source).Should().BeFalse();
        var typed = StoryParagraphRunEditPlanner.TypingRun(source, 0, "X");
        typed.Formatting.Should().BeSameAs(payload == 1 ? LiteralFormatting : RunFormatting.Default);
        typed.StyleId.Should().Be(payload == 1 ? "ControlStyle" : null);
        typed.Control.Should().BeSameAs(other.Control); typed.NoteReferenceMark.Should().BeNull();
        source.Runs.Should().Equal(original);
        source.Runs[1].Should().BeSameAs(other);
        AssertMarker(MarkerIn(source), NoteReferenceMarkKind.Endnote);
    }

    [Theory]
    [InlineData(NoteReferenceMarkKind.Footnote)]
    [InlineData(NoteReferenceMarkKind.Endnote)]
    public void FormattingAndDeletionOfVisibleTextDoNotReformatMarkOrTrackTheEmptyMarker(NoteReferenceMarkKind kind)
    {
        foreach (var trackChanges in new[] { false, true })
        {
            var source = ParagraphWithMarker(kind, 1);
            var original = source.Runs.ToArray();
            var preview = DocumentModelCloner.CloneParagraphTextRange(source, 0, 2, RevisionClonePolicy.Preserve,
                formatting => formatting with { Underline = true }, preserveUnselectedText: true);
            AssertMarker(MarkerIn(preview), kind);
            preview.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.Formatting.Underline);
            source.Runs.Should().Equal(original);
            RevisionEditPlanner.ApplyFormattingRange(source, 0, 2,
                formatting => formatting with { Bold = true }).Should().BeTrue();
            AssertMarker(MarkerIn(source), kind);
            source.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.Formatting.Bold);
            TextElementDeletionPlanner.Apply(source, new(0, 2), trackChanges, "Review", "2026-12-03T00:00:00Z");
            var marker = MarkerIn(source);
            AssertMarker(marker, kind);
            marker.Revision.Should().Be(RevisionKind.None);
            marker.FormatRevision.Should().BeNull();
            if (trackChanges)
                source.Runs.Where(run => run.Text.Length > 0).Should().HaveCount(2)
                    .And.OnlyContain(run => run.Revision == RevisionKind.Deleted && run.RevisionAuthor == "Review");
            else
            {
                source.PlainText.Should().BeEmpty();
                source.Runs.Should().ContainSingle().Which.Should().BeSameAs(marker);
            }
            source.MarkFormatting.Should().BeSameAs(MarkFormatting);
        }
    }

    private static Paragraph ParagraphWithMarker(NoteReferenceMarkKind kind, int at)
    {
        var paragraph = new Paragraph { MarkFormatting = MarkFormatting, StyleId = "NoteTextStyle" };
        if (at > 0) paragraph.Runs.Add(new Run("AB"[..at], LiteralFormatting));
        paragraph.Runs.Add(NewMarker(kind));
        if (at < 2) paragraph.Runs.Add(new Run("AB"[at..], LiteralFormatting));
        return paragraph;
    }

    private static Run NewMarker(NoteReferenceMarkKind kind) => new(string.Empty, MarkerFormatting)
    { NoteReferenceMark = kind, StyleId = "ReferenceStyle" };

    private static Run MarkerIn(Paragraph paragraph) =>
        Assert.Single(paragraph.Runs, run => run.NoteReferenceMark.HasValue);

    private static void AssertMarker(Run marker, NoteReferenceMarkKind kind)
    {
        marker.Text.Should().BeEmpty(); marker.NoteReferenceMark.Should().Be(kind);
        marker.Formatting.Should().BeSameAs(MarkerFormatting); marker.StyleId.Should().Be("ReferenceStyle");
        marker.FootnoteId.Should().BeNull(); marker.EndnoteId.Should().BeNull();
    }

    private static Paragraph CloneNoteParagraph(Paragraph source, NoteReferenceMarkKind kind, RevisionClonePolicy policy)
    {
        if (kind == NoteReferenceMarkKind.Footnote)
        {
            var note = new Footnote(1); note.Content.Add(source);
            return Assert.Single(DocumentModelCloner.CloneFootnote(note, policy).Content);
        }
        var endnote = new Endnote(1); endnote.Content.Add(source);
        return Assert.Single(DocumentModelCloner.CloneEndnote(endnote, policy).Content);
    }
}
