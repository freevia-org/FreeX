using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class BodyCharacterStyleUpdateTests
{
    [Fact]
    public void ExplicitUpdatesPreserveSetAndClearAuthoredLinksWithoutChangingText()
    {
        var (session, document, paragraph, original) = Source("Strong");
        session.TryApplyRunFormatting([Range(1, 3)], value => value with { Bold = true }, default(CharacterStyleUpdate))
            .Should().BeTrue();
        paragraph.Runs.Select(run => run.StyleId).Should().OnlyContain(value => value == "Strong");
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        session.TryApplyRunFormatting([Range(1, 3)], value => value, CharacterStyleUpdate.Set("Emphasis"))
            .Should().BeTrue();
        paragraph.Runs.Select(run => run.StyleId).Should().Equal("Strong", "Emphasis", "Strong");
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        session.TryApplyRunFormatting([Range(1, 3)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        paragraph.Runs.Select(run => run.StyleId).Should().Equal("Strong", null, "Strong");
        paragraph.PlainText.Should().Be("abcd"); document.Blocks[0].Should().BeSameAs(paragraph);
        session.Commands.NextUndoMutationKind.Should().Be(DocumentCommandMutationKind.BodyFormatting);
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.Redo().Should().BeTrue();
        paragraph.Runs.Select(run => run.StyleId).Should().Equal("Strong", null, "Strong");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void StyleOnlyClearTracksTheActualPriorLinkAndReplaysExactOwners(bool track, bool suppress)
    {
        var (session, document, paragraph, original) = Source("Strong");
        document.TrackRevisions = track; document.DoNotTrackFormatting = suppress;
        original[0].Formatting.Should().BeSameAs(RunFormatting.Default);
        session.TryApplyRunFormatting([Range(0, 4)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        var accepted = paragraph.Runs.Single(); accepted.StyleId.Should().BeNull();
        accepted.Formatting.Should().Be(RunFormatting.Default);
        if (track && !suppress)
        {
            accepted.FormatRevision.Should().NotBeNull();
            accepted.FormatRevision!.PreviousStyleId.Should().Be("Strong");
            accepted.FormatRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
            accepted.FormatRevision.Author.Should().Be("Editor");
            accepted.FormatRevision.DateXml.Should().Be("2026-01-02T03:04:05Z");
        }
        else accepted.FormatRevision.Should().BeNull();
        original[0].StyleId.Should().Be("Strong"); original[0].FormatRevision.Should().BeNull();
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        session.Commands.Redo().Should().BeTrue(); paragraph.Runs.Single().Should().BeSameAs(accepted);
        accepted.StyleId.Should().BeNull(); session.Commands.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void AValidClearNoOpKeepsRedoAndDoesNotMaterializeAnImplicitMark()
    {
        var (session, _, paragraph, original) = Source(null);
        session.TryApplyRunFormatting([Range(0, 4)], value => value with { Bold = true }).Should().BeTrue();
        session.Commands.Undo().Should().BeTrue();
        session.TryApplyRunFormatting([Range(0, 4)], [0], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        paragraph.Runs.Should().Equal(original); paragraph.MarkFormatting.Should().BeNull();
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        session.TryApplyRunFormatting([Range(1, 3)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        paragraph.Runs.Should().Equal(original); paragraph.MarkFormatting.Should().BeNull();
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        session.Commands.Redo().Should().BeTrue(); paragraph.Runs.Single().Formatting.Bold.Should().BeTrue();
    }

    [Fact]
    public void TransformCannotRetargetAnEqualReplacementParagraphOrAReboundSession()
    {
        var (session, document, paragraph, original) = Source("Strong");
        var replacement = new Paragraph(); replacement.Runs.Add(new Run("abcd") { StyleId = "Strong" });
        session.TryApplyRunFormatting([Range(0, 4)], value =>
        {
            document.Blocks[0] = replacement;
            return RunFormatting.Default;
        }, CharacterStyleUpdate.Clear).Should().BeFalse();
        paragraph.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong");
        replacement.Runs.Single().StyleId.Should().Be("Strong"); session.Commands.CanUndo.Should().BeFalse();
        document.Blocks[0] = paragraph;
        var other = TextDocument.CreateEmpty();
        session.TryApplyRunFormatting([Range(0, 4)], value =>
        {
            session.LoadDocument(other);
            return RunFormatting.Default;
        }, CharacterStyleUpdate.Clear).Should().BeFalse();
        session.Document.Should().BeSameAs(other); session.Commands.CanUndo.Should().BeFalse();
        paragraph.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong");
    }

    [Fact]
    public void InvalidOrProtectedRequestsDoNotPartiallyClearAnEarlierRange()
    {
        var (session, document, paragraph, original) = Source("Strong");
        session.TryApplyRunFormatting([Range(0, 2), Range(2, 99)], _ => RunFormatting.Default,
            CharacterStyleUpdate.Clear).Should().BeFalse();
        paragraph.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong");
        document.Protection = new(ProtectionMode.ReadOnly);
        session.TryApplyRunFormatting([Range(0, 4)], _ => RunFormatting.Default,
            CharacterStyleUpdate.Clear).Should().BeFalse();
        document.Protection = ProtectionSettings.Unprotected; document.MarkedAsFinal = true;
        session.TryApplyRunFormatting([Range(0, 4)], _ => RunFormatting.Default,
            CharacterStyleUpdate.Clear).Should().BeFalse();
        paragraph.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong");
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(2, 3)]
    [InlineData(1, 2)]
    public void SplitSurrogateEndpointsRefuseWithoutChangingTextOrHistory(int start, int end)
    {
        var (session, _, paragraph, original) = Source("Strong");
        original[0].Text = "A\U0001F600B";
        session.TryApplyRunFormatting([Range(start, end)], _ => RunFormatting.Default,
            CharacterStyleUpdate.Clear).Should().BeFalse();
        paragraph.PlainText.Should().Be("A\U0001F600B"); paragraph.Runs.Should().Equal(original);
        original[0].StyleId.Should().Be("Strong"); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.CanRedo.Should().BeFalse();
        // Both actual scalar boundaries remain a valid selected character-style edit.
        session.TryApplyRunFormatting([Range(1, 3)], _ => RunFormatting.Default,
            CharacterStyleUpdate.Clear).Should().BeTrue();
        paragraph.PlainText.Should().Be("A\U0001F600B");
        paragraph.Runs.Select(run => run.Text).Should().Equal("A", "\U0001F600", "B");
        paragraph.Runs.Select(run => run.StyleId).Should().Equal("Strong", null, "Strong");
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        original[0].Text.Should().Be("A\U0001F600B"); original[0].StyleId.Should().Be("Strong");
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void EmptySelectedMarkAndLaterStyledTextClearTogetherWithoutInventingAnEmptyRun()
    {
        var (session, document, tail, original) = Source("Strong");
        var mark = RunFormatting.Default with { Bold = true };
        var empty = new Paragraph { MarkFormatting = mark };
        document.Blocks.Insert(0, empty);
        var ranges = new[] { Range(0, 0), new DocumentTextRange(new(1, 0), new(1, 4)) };
        session.TryApplyRunFormatting(ranges, [0], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        document.Blocks.Should().Equal(empty, tail); empty.Runs.Should().BeEmpty();
        empty.MarkFormatting.Should().Be(RunFormatting.Default); tail.Runs.Single().StyleId.Should().BeNull();
        session.Commands.Undo().Should().BeTrue();
        empty.MarkFormatting.Should().BeSameAs(mark); empty.Runs.Should().BeEmpty();
        tail.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong");
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.Redo().Should().BeTrue();
        empty.MarkFormatting.Should().Be(RunFormatting.Default); empty.Runs.Should().BeEmpty();
        tail.Runs.Single().StyleId.Should().BeNull();
    }

    [Fact]
    public void ExplicitMarkOnlySelectionUsesRawMarkHistoryAndUnselectedCollapsedRangeStillRefuses()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var mark = RunFormatting.Default with { Italic = true };
        var paragraph = new Paragraph { MarkFormatting = mark }; document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.TryApplyRunFormatting([Range(0, 0)], [0], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        paragraph.MarkFormatting.Should().Be(RunFormatting.Default); paragraph.Runs.Should().BeEmpty();
        session.Commands.Undo().Should().BeTrue(); paragraph.MarkFormatting.Should().BeSameAs(mark);
        session.TryApplyRunFormatting([Range(0, 0)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeFalse();
        paragraph.MarkFormatting.Should().BeSameAs(mark); paragraph.Runs.Should().BeEmpty();
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        session.Commands.Redo().Should().BeTrue(); paragraph.MarkFormatting.Should().Be(RunFormatting.Default);
        paragraph.Runs.Should().BeEmpty();
    }

    [Fact]
    public void FinalUnmarkedZeroLengthEndpointDoesNotRefuseTheEarlierSelectedTextAndMark()
    {
        var (session, document, paragraph, original) = Source("Strong");
        var mark = RunFormatting.Default with { Italic = true }; paragraph.MarkFormatting = mark;
        var next = new Paragraph(); var nextRun = new Run("next") { StyleId = "Emphasis" };
        next.Runs.Add(nextRun); document.Blocks.Add(next);
        var ranges = new[] { Range(0, 4), new DocumentTextRange(new(1, 0), new(1, 0)) };
        session.TryApplyRunFormatting(ranges, [0], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        paragraph.Runs.Single().StyleId.Should().BeNull(); paragraph.MarkFormatting.Should().Be(RunFormatting.Default);
        next.Runs.Should().ContainSingle().Which.Should().BeSameAs(nextRun);
        nextRun.Text.Should().Be("next"); nextRun.StyleId.Should().Be("Emphasis"); next.MarkFormatting.Should().BeNull();
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        paragraph.MarkFormatting.Should().BeSameAs(mark); session.Commands.CanUndo.Should().BeFalse();
        next.Runs.Single().Should().BeSameAs(nextRun); nextRun.StyleId.Should().Be("Emphasis");
        session.Commands.Redo().Should().BeTrue(); paragraph.Runs.Single().StyleId.Should().BeNull();
        next.Runs.Single().Should().BeSameAs(nextRun); nextRun.StyleId.Should().Be("Emphasis");
    }

    [Fact]
    public void PartialStyleOnlyClearPreservesFullBookmarkOffsetsAndExactHistoryBoundaries()
    {
        var (session, document, paragraph, original) = Source("Strong");
        var start = new BookmarkBoundary("all", BookmarkBoundaryKind.Start, 0, "All");
        var end = new BookmarkBoundary("all", BookmarkBoundaryKind.End, 1);
        paragraph.BookmarkBoundaries.AddRange([start, end]); paragraph.BookmarkNames.Add("All");
        AssertRange(paragraph); AssertExport();
        session.TryApplyRunFormatting([Range(1, 3)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        paragraph.Runs.Select(run => run.Text).Should().Equal("a", "bc", "d");
        paragraph.Runs.Select(run => run.StyleId).Should().Equal("Strong", null, "Strong");
        var acceptedRuns = paragraph.Runs.ToArray(); var acceptedBoundaries = paragraph.BookmarkBoundaries.ToArray();
        paragraph.BookmarkBoundaries.Select(value => value.RunIndex).Should().Equal(0, 3);
        AssertRange(paragraph); AssertExport();
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        paragraph.BookmarkBoundaries.Should().Equal(start, end);
        paragraph.BookmarkBoundaries[0].Should().BeSameAs(start); paragraph.BookmarkBoundaries[1].Should().BeSameAs(end);
        original[0].StyleId.Should().Be("Strong"); AssertRange(paragraph); AssertExport();
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.Redo().Should().BeTrue();
        paragraph.Runs.Should().Equal(acceptedRuns); paragraph.BookmarkBoundaries.Should().Equal(acceptedBoundaries);
        for (var index = 0; index < acceptedBoundaries.Length; index++)
            paragraph.BookmarkBoundaries[index].Should().BeSameAs(acceptedBoundaries[index]);
        AssertRange(paragraph); AssertExport(); session.Commands.CanRedo.Should().BeFalse();

        static void AssertRange(Paragraph source)
        {
            source.PlainText.Should().Be("abcd"); source.BookmarkBoundaries.Should().HaveCount(2);
            source.BookmarkNames.Should().Equal("All");
            source.BookmarkBoundaries.Select(value => value.PairKey).Should().Equal("all", "all");
            source.BookmarkBoundaries.Select(value => value.Kind).Should().Equal(BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End);
            var offsets = source.BookmarkBoundaries.Select(boundary => source.Runs.Take(boundary.RunIndex).Sum(run => run.Text.Length)).ToArray();
            offsets.Should().Equal(0, 4); source.PlainText[offsets[0]..offsets[1]].Should().Be("abcd");
        }
        void AssertExport()
        {
            var runs = paragraph.Runs.ToArray(); var boundaries = paragraph.BookmarkBoundaries.ToArray();
            using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
            var fresh = DocxReader.Read(bytes); var loaded = fresh.Paragraphs.Single();
            loaded.BookmarkNames.Should().Equal("All");
            loaded.BookmarkBoundaries.Select(value => value.Kind).Should().Equal(BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End);
            var offsets = loaded.BookmarkBoundaries.Select(boundary => loaded.Runs.Take(boundary.RunIndex).Sum(run => run.Text.Length)).ToArray();
            offsets.Should().Equal(0, 4); loaded.PlainText[offsets[0]..offsets[1]].Should().Be("abcd");
            paragraph.Runs.Should().Equal(runs); paragraph.BookmarkBoundaries.Should().Equal(boundaries);
        }
    }

    [Fact]
    public void RequiredRunTrackingOverridesSuppressionWithoutChangingDocumentPolicy()
    {
        var (session, document, paragraph, original) = Source("Strong");
        var protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
        document.Protection = protection; document.TrackRevisions = false; document.DoNotTrackFormatting = true;
        session.TryApplyRunFormatting([Range(0, 4)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        var accepted = paragraph.Runs.Single(); accepted.StyleId.Should().BeNull();
        accepted.FormatRevision.Should().NotBeNull(); accepted.FormatRevision!.PreviousStyleId.Should().Be("Strong");
        accepted.FormatRevision.PreviousFormatting.Should().Be(RunFormatting.Default);
        document.Protection.Should().BeSameAs(protection); document.TrackRevisions.Should().BeFalse();
        document.DoNotTrackFormatting.Should().BeTrue(); original[0].StyleId.Should().Be("Strong");
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        session.Commands.Redo().Should().BeTrue(); paragraph.Runs.Single().Should().BeSameAs(accepted);
        accepted.FormatRevision.Should().NotBeNull(); document.TrackRevisions.Should().BeFalse();
        document.DoNotTrackFormatting.Should().BeTrue();
    }

    [Fact]
    public void AcceptedUntrackedPayloadCannotRedoUnderNewRequiredTrackingPolicy()
    {
        var (session, document, paragraph, original) = Source("Strong");
        session.TryApplyRunFormatting([Range(0, 4)], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeTrue();
        var accepted = paragraph.Runs.Single(); accepted.StyleId.Should().BeNull(); accepted.FormatRevision.Should().BeNull();
        session.Commands.Undo().Should().BeTrue(); paragraph.Runs.Should().Equal(original);
        var protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
        document.Protection = protection; document.TrackRevisions = true; document.DoNotTrackFormatting = true;
        Action redo = () => session.Commands.Redo(); redo.Should().Throw<InvalidOperationException>();
        paragraph.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong"); original[0].FormatRevision.Should().BeNull();
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
        document.Protection.Should().BeSameAs(protection); document.TrackRevisions.Should().BeTrue();
        document.DoNotTrackFormatting.Should().BeTrue();
        document.Protection = ProtectionSettings.Unprotected;
        session.Commands.Redo().Should().BeTrue(); paragraph.Runs.Single().Should().BeSameAs(accepted);
        accepted.StyleId.Should().BeNull(); accepted.FormatRevision.Should().BeNull("Redo must not recompute the accepted payload");
        document.TrackRevisions.Should().BeTrue(); document.DoNotTrackFormatting.Should().BeTrue();
    }

    [Fact]
    public void RequiredTrackingRefusesAnUnrepresentableMarkChangeBeforeAnyRunClear()
    {
        var (session, document, paragraph, original) = Source("Strong");
        document.Protection = new(ProtectionMode.TrackChangesOnly); document.TrackRevisions = true;
        var mark = RunFormatting.Default with { Italic = true }; paragraph.MarkFormatting = mark;
        session.TryApplyRunFormatting([Range(0, 4)], [0], _ => RunFormatting.Default, CharacterStyleUpdate.Clear)
            .Should().BeFalse();
        paragraph.Runs.Should().Equal(original); original[0].StyleId.Should().Be("Strong");
        original[0].FormatRevision.Should().BeNull(); paragraph.MarkFormatting.Should().BeSameAs(mark);
        paragraph.PlainText.Should().Be("abcd"); session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeFalse();
        document.Protection.Mode.Should().Be(ProtectionMode.TrackChangesOnly); document.TrackRevisions.Should().BeTrue();
        document.DoNotTrackFormatting.Should().BeFalse();
    }

    private static DocumentTextRange Range(int start, int end) => new(new(0, start), new(0, end));
    private static (DocumentEditingSession Session, TextDocument Document, Paragraph Paragraph, Run[] Runs) Source(string? style)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var paragraph = new Paragraph(); paragraph.Runs.Add(new Run("abcd", RunFormatting.Default) { StyleId = style });
        document.Blocks.Add(paragraph);
        var session = new DocumentEditingSession(() => "Editor", () => "2026-01-02T03:04:05Z");
        session.LoadDocument(document);
        return (session, document, paragraph, paragraph.Runs.ToArray());
    }
}
