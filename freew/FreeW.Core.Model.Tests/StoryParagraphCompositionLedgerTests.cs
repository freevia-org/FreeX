using System.Text.Json;
using Ledger = FreeW.Core.Model.StoryParagraphCompositionLedger;

namespace FreeW.Core.Model.Tests;

// Model controls, not physical IME/Word proof. Reference verdicts remain failed for the inactive
// markedRange sentinel. These measured text/selection vectors do not waive that independent mismatch.
public sealed class StoryParagraphCompositionLedgerTests
{
    private const string InitialText = "0123456789ABCDEFGHIJ";
    private static readonly Ledger.TypingStyle Plain = new(RunFormatting.Default);

    [Theory]
    [InlineData(4, 3, "X", 9, 2, "0123X789ABCDEFGHIJ")]
    [InlineData(4, 3, "LONGER", 14, 2, "0123LONGER789ABCDEFGHIJ")]
    [InlineData(10, 2, "X", 11, 0, "0123456789XCDEFGHIJ")]
    [InlineData(10, 2, "LONGER", 16, 0, "0123456789LONGERCDEFGHIJ")]
    [InlineData(11, 2, "X", 12, 0, "0123456789AXDEFGHIJ")]
    [InlineData(11, 2, "LONGER", 17, 0, "0123456789ALONGERDEFGHIJ")]
    [InlineData(15, 3, "X", 11, 2, "0123456789ABCDEXIJ")]
    [InlineData(15, 3, "LONGER", 11, 2, "0123456789ABCDELONGERIJ")]
    public void MeasuredExplicitInsertVectorsKeepSelectionSeparateFromEditEnd(int start, int length,
        string text, int selectedStart, int selectedLength, string expected)
    {
        var source = Paragraph(InitialText); var before = Snapshot(source);
        var ledger = Create(source, new(11, 2));
        var original = ledger.Current;
        var result = ledger.InsertFinal(0, text, Plain, new(start, length));
        result.Status.Should().Be(Ledger.OperationStatus.Accepted);
        result.State.State.Should().Be(Ledger.Phase.Accepted);
        result.State.Text.Should().Be(expected);
        result.State.Selection.Should().Be(new Ledger.TextRange(selectedStart, selectedLength));
        result.State.LastEditEnd.Should().Be(start + text.Length);
        result.State.Mark.Should().BeNull();
        original.Text.Should().Be(InitialText); original.Selection.Should().Be(new Ledger.TextRange(11, 2));
        Snapshot(source).Should().Be(before, "a sealed candidate has not executed a canonical command");
    }

    [Fact]
    public void MeasuredEqualLengthExplicitInsertPreservesTheUnrelatedSelection()
    {
        var ledger = Create(Paragraph(InitialText), new(11, 2));
        var result = ledger.InsertFinal(0, "COM", Plain, new(4, 3));
        result.Status.Should().Be(Ledger.OperationStatus.Accepted);
        result.State.Text.Should().Be("0123COM789ABCDEFGHIJ");
        result.State.Selection.Should().Be(new Ledger.TextRange(11, 2));
        result.State.LastEditEnd.Should().Be(7);
    }

    [Fact]
    public void InitialAndRepeatedMarksUseTheNewMarksUtf16SelectionWithoutChangingSource()
    {
        var source = Paragraph(InitialText); var before = Snapshot(source);
        var ledger = Create(source, new(8, 3));
        var first = ledger.SetMarked(0, "m\U0001F603n", new(3, 0), Plain);
        first.Status.Should().Be(Ledger.OperationStatus.Updated);
        first.State.Text.Should().Be("01234567m\U0001F603nBCDEFGHIJ");
        first.State.Mark.Should().Be(new Ledger.TextRange(8, 4));
        first.State.Selection.Should().Be(new Ledger.TextRange(11, 0));
        var second = ledger.SetMarked(1, "q\U0001F603rs", new(1, 2), Plain);
        second.Status.Should().Be(Ledger.OperationStatus.Updated);
        second.State.Text.Should().Be("01234567q\U0001F603rsBCDEFGHIJ");
        second.State.Mark.Should().Be(new Ledger.TextRange(8, 5));
        second.State.Selection.Should().Be(new Ledger.TextRange(9, 2));
        first.State.Text.Should().Be("01234567m\U0001F603nBCDEFGHIJ");
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void ExplicitMarkRelocationAddressesCurrentStorageAndRetainsOldVirtualText()
    {
        var source = Paragraph(InitialText); var before = Snapshot(source);
        var ledger = Create(source, new(8, 3));
        ledger.SetMarked(0, "abcd", new(1, 0), Plain).Status.Should().Be(Ledger.OperationStatus.Updated);
        var result = ledger.SetMarked(1, "Z", new(0, 0), Plain, new(1, 2));
        result.Status.Should().Be(Ledger.OperationStatus.Updated);
        result.State.Text.Should().Be("0Z34567abcdBCDEFGHIJ");
        result.State.Mark.Should().Be(new Ledger.TextRange(1, 1));
        result.State.Selection.Should().Be(new Ledger.TextRange(1, 0));
        result.State.Pieces.Where(piece => piece.InsertedVersion == 1).Select(piece => piece.Text)
            .Should().Equal(new[] { "abcd" }, because: "the former mark is still virtual ordinary content");
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void ExplicitMarkWithoutAnOldMarkUsesTheAbsoluteReplacementNotTheUnrelatedSelection()
    {
        var ledger = Create(Paragraph(InitialText), new(11, 2));
        var result = ledger.SetMarked(0, "UV", new(1, 1), Plain, new(4, 3));
        result.Status.Should().Be(Ledger.OperationStatus.Updated);
        result.State.Text.Should().Be("0123UV789ABCDEFGHIJ");
        result.State.Mark.Should().Be(new Ledger.TextRange(4, 2));
        result.State.Selection.Should().Be(new Ledger.TextRange(5, 1));
    }

    [Fact]
    public void FinalInsertionReplacesTheActiveMarkOnceAndSealsOnlyDetachedData()
    {
        var source = Paragraph(InitialText); var before = Snapshot(source);
        var ledger = Create(source, new(8, 3));
        ledger.SetMarked(0, "temp", new(2, 0), Plain);
        var result = ledger.InsertFinal(1, "DONE", Plain);
        result.Status.Should().Be(Ledger.OperationStatus.Accepted);
        result.State.Text.Should().Be("01234567DONEBCDEFGHIJ");
        result.State.Selection.Should().Be(new Ledger.TextRange(12, 0)); result.State.Mark.Should().BeNull();
        ledger.InsertFinal(1, "DONE", Plain).Status.Should().Be(Ledger.OperationStatus.Stale);
        var repeated = ledger.InsertFinal(2, "DONE", Plain);
        repeated.Status.Should().Be(Ledger.OperationStatus.Refused);
        repeated.Refusal.Should().Be(Ledger.RefusalReason.Completed);
        ledger.Current.Should().BeSameAs(result.State); Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void AcceptRetainsTheWholeRelocatedLedgerAndRepeatedAcceptDoesNotAdvanceIt()
    {
        var ledger = Create(Paragraph(InitialText), new(8, 3));
        ledger.SetMarked(0, "abcd", new(1, 0), Plain);
        ledger.SetMarked(1, "Z", new(0, 0), Plain, new(1, 2));
        var accepted = ledger.Accept(2);
        accepted.Status.Should().Be(Ledger.OperationStatus.Accepted);
        accepted.State.Text.Should().Be("0Z34567abcdBCDEFGHIJ");
        accepted.State.Mark.Should().BeNull(); accepted.State.Selection.Should().Be(new Ledger.TextRange(2, 0));
        var repeated = ledger.Accept(3);
        repeated.Status.Should().Be(Ledger.OperationStatus.NoChange);
        repeated.State.Should().BeSameAs(accepted.State); repeated.State.Version.Should().Be(3);
    }

    [Fact]
    public void MeasuredUnmarkAcceptsTextAndMovesSelectionToTheEndOfTheMark()
    {
        var ledger = Create(Paragraph(InitialText), new(8, 3));
        var pending = ledger.SetMarked(0, "accept", new(2, 1), Plain);
        var accepted = ledger.Accept(1);
        accepted.State.Text.Should().Be(pending.State.Text);
        accepted.State.Selection.Should().Be(new Ledger.TextRange(14, 0)); accepted.State.Mark.Should().BeNull();
        pending.State.Selection.Should().Be(new Ledger.TextRange(10, 1));
    }

    [Fact]
    public void CancelRestoresOriginalDetachedSelectionAndRemovesAllOldAndCurrentVirtualPieces()
    {
        var source = Paragraph(InitialText); var before = Snapshot(source);
        var ledger = Create(source, new(8, 3));
        ledger.SetMarked(0, "abcd", new(1, 0), Plain);
        var pending = ledger.SetMarked(1, "Z", new(0, 0), Plain, new(1, 2));
        var canceled = ledger.Cancel(2);
        canceled.Status.Should().Be(Ledger.OperationStatus.Canceled);
        canceled.State.Text.Should().Be(InitialText); canceled.State.Mark.Should().BeNull();
        canceled.State.Selection.Should().Be(new Ledger.TextRange(8, 3));
        canceled.State.Pieces.Should().OnlyContain(piece => piece.InsertedVersion == null);
        ledger.Cancel(3).Status.Should().Be(Ledger.OperationStatus.NoChange);
        ledger.SetMarked(3, "LATE", new(0, 0), Plain).Refusal.Should().Be(Ledger.RefusalReason.Completed);
        pending.State.Text.Should().Be("0Z34567abcdBCDEFGHIJ"); Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(4, 6)]
    [InlineData(8, 2)]
    public void MixedRawStylesMatchIndependentExistingRunPlansAtEitherInsertionSite(int start, int length)
    {
        var source = StyledParagraph(); var before = Snapshot(source);
        var end = start + length;
        var typing = StoryParagraphRunEditPlanner.TypingRun(source, start, "WIDE");
        var expected = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        StoryParagraphRunEditPlanner.PlanReplace(source, start, end, [typing])!.ApplyTo(expected);
        var ledger = Create(source, new(start, length));
        var result = ledger.SetMarked(0, "WIDE", new(4, 0), Policy(typing));
        result.Status.Should().Be(Ledger.OperationStatus.Updated);
        CharacterPolicies(result.State.ToParagraph()).Should().Equal(CharacterPolicies(expected));
        result.State.ParagraphStyleId.Should().Be(source.StyleId);
        result.State.MarkFormatting.Should().Be(source.MarkFormatting);
        result.State.ParagraphFormatting.Should().BeEquivalentTo(source.Formatting);
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void ANewMarkUsesExplicitTypingPolicyAtItsMovedVirtualSiteWithoutReformattingOldPieces()
    {
        var source = StyledParagraph(); var before = Snapshot(source);
        var expected = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        var firstRun = StoryParagraphRunEditPlanner.TypingRun(expected, 4, "abcd");
        StoryParagraphRunEditPlanner.PlanReplace(expected, 4, 10, [firstRun])!.ApplyTo(expected);
        var movedRun = StoryParagraphRunEditPlanner.TypingRun(expected, 1, "Z");
        var ledger = Create(source, new(4, 6));
        ledger.SetMarked(0, "abcd", new(1, 0), Policy(firstRun));
        var result = ledger.SetMarked(1, "Z", new(0, 0), Policy(movedRun), new(1, 2));
        StoryParagraphRunEditPlanner.PlanReplace(expected, 1, 3, [movedRun])!.ApplyTo(expected);
        CharacterPolicies(result.State.ToParagraph()).Should().Equal(CharacterPolicies(expected));
        result.State.Pieces.Where(piece => piece.InsertedVersion == 1).Should().OnlyContain(piece =>
            piece.Formatting == firstRun.Formatting && piece.StyleId == firstRun.StyleId);
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void InputAndMaterializedMutableDataCannotAlterFrozenSnapshotsOrRawStyleMetadata()
    {
        var source = StyledParagraph(); var before = Snapshot(source);
        var ledger = Create(source, new(4, 6)); var original = ledger.Current;
        var originalTabs = source.Formatting.TabStops.ToArray();
        var originalRun = source.Runs[0]; var originalPolicy = originalRun.Formatting;
        source.Runs[0].Text = "FOREIGN"; source.Runs[0].StyleId = "Foreign";
        ((TabStop[])source.Formatting.TabStops)[0] = new(99, TabStopAlignment.Right);
        original.Text.Should().Be("LEFTtargetRIGHT"); original.Pieces[0].Formatting.Should().Be(originalPolicy);
        original.Pieces[0].StyleId.Should().Be("LeftRaw"); original.ParagraphFormatting.TabStops.Should().Equal(originalTabs);
        var materialized = original.ToParagraph(); materialized.Runs[0].Text = "CALLER";
        materialized.Runs[0].Formatting = RunFormatting.Default; materialized.Runs[0].StyleId = null;
        ((TabStop[])materialized.Formatting.TabStops)[0] = new(77, TabStopAlignment.Center);
        original.Text.Should().Be("LEFTtargetRIGHT"); original.Pieces[0].Formatting.Should().Be(originalPolicy);
        original.ParagraphFormatting.TabStops.Should().Equal(originalTabs);
        Action replacePiece = () => ((IList<Ledger.Piece>)original.Pieces)[0] = original.Pieces[0] with { Text = "MUTATE" };
        replacePiece.Should().Throw<NotSupportedException>();
        Action replaceTab = () => ((IList<TabStop>)original.ParagraphFormatting.TabStops)[0] = new(44, TabStopAlignment.Left);
        replaceTab.Should().Throw<NotSupportedException>();
        Snapshot(original.ToParagraph()).Should().Be(before);
        // A detached ledger cannot validate this foreign edit; a future live adapter must refuse it.
        Snapshot(source).Should().NotBe(before);
    }

    [Theory]
    [InlineData(12, 2)] // Right overlap: not in the reference matrix.
    [InlineData(10, 4)] // Contains the selection.
    [InlineData(8, 3)]  // Touches selected start.
    [InlineData(13, 2)] // Touches selected end.
    [InlineData(4, 0)]  // Explicit zero-length insertion.
    public void UnmeasuredExplicitInsertTransformsRefuseWithoutChangingTheState(int start, int length)
    {
        var ledger = Create(Paragraph(InitialText), new(11, 2)); var before = ledger.Current;
        var result = ledger.InsertFinal(0, "X", Plain, new(start, length));
        result.Status.Should().Be(Ledger.OperationStatus.Refused);
        result.Refusal.Should().Be(Ledger.RefusalReason.UnsupportedTransition);
        result.State.Should().BeSameAs(before); ledger.Current.Should().BeSameAs(before);
    }

    [Fact]
    public void ExplicitInsertionWithAnActiveMarkIsDistinctFromMeasuredUnspecifiedFinalInput()
    {
        var ledger = Create(Paragraph(InitialText), new(8, 3));
        ledger.SetMarked(0, "abcd", new(1, 0), Plain); var before = ledger.Current;
        var result = ledger.InsertFinal(1, "X", Plain, new(1, 2));
        result.Refusal.Should().Be(Ledger.RefusalReason.UnsupportedTransition);
        ledger.Current.Should().BeSameAs(before);
    }

    [Theory]
    [InlineData("high-surrogate", 0, 0)]
    [InlineData("low-surrogate", 0, 0)]
    [InlineData("pair-interior", 2, 0)]
    [InlineData("combining-interior", 2, 0)]
    [InlineData("negative-range", -1, 0)]
    [InlineData("overflow-range", 0, 2147483647)]
    [InlineData("structural-text", 0, 0)]
    public void UnsafeMarkedInputRefusesAtomically(string inputCase, int selectedStart, int selectedLength)
    {
        // Construct malformed UTF16 here, never through an attribute's UTF8 serialization.
        var text = inputCase switch
        {
            "high-surrogate" => "A\uD83DB", "low-surrogate" => "A\uDE00B",
            "pair-interior" => "A\U0001F600B", "combining-interior" => "Ae\u0301B",
            "structural-text" => "A\nB", _ => "AB",
        };
        var ledger = Create(Paragraph(InitialText), new(8, 3));
        ledger.SetMarked(0, "SAFE", new(4, 0), Plain); var before = ledger.Current;
        var result = ledger.SetMarked(1, text, new(selectedStart, selectedLength), Plain);
        result.Status.Should().Be(Ledger.OperationStatus.Refused); result.State.Should().BeSameAs(before);
        ledger.Current.Should().BeSameAs(before); ledger.Current.Version.Should().Be(1);
    }

    [Fact]
    public void StaleVersionAndCurrentButInvalidRequestRemainDistinguishableWithoutPublishing()
    {
        var ledger = Create(Paragraph(InitialText), new(8, 3));
        ledger.SetMarked(0, "SAFE", new(4, 0), Plain); var before = ledger.Current;
        var stale = ledger.SetMarked(0, "LATE", new(0, 0), Plain);
        stale.Status.Should().Be(Ledger.OperationStatus.Stale); stale.Refusal.Should().BeNull();
        var refused = ledger.SetMarked(1, "BAD", new(0, 0), Plain, new(int.MaxValue, 1));
        refused.Status.Should().Be(Ledger.OperationStatus.Refused);
        refused.Refusal.Should().Be(Ledger.RefusalReason.InvalidRange);
        stale.State.Should().BeSameAs(before); refused.State.Should().BeSameAs(before);
    }

    [Theory]
    [InlineData("field")]
    [InlineData("comment")]
    [InlineData("bookmark")]
    [InlineData("revision")]
    [InlineData("paragraph-mark-revision")]
    [InlineData("control")]
    public void UnsupportedSourceModelsAreRefusedWithoutLosingTheirPayload(string kind)
    {
        var source = Paragraph(InitialText);
        switch (kind)
        {
            case "field": source.Runs[0].FieldKind = RunFieldKind.PageNumber; break;
            case "comment": source.Runs[0].CommentId = 7; break;
            case "bookmark": source.BookmarkNames.Add("SyntheticBookmark"); break;
            case "revision": source.Runs[0].Revision = RevisionKind.Inserted; break;
            case "paragraph-mark-revision": source.MarkRevision = RevisionKind.Deleted; break;
            case "control": source.Runs[0].Control = new(ContentControlKind.RichText); break;
        }
        var before = Snapshot(source);
        Ledger.Create(source, new(8, 3)).Should().BeNull(); Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void EmptyLiteralParagraphCanPrepareAndCancelWithoutInventingCanonicalContent()
    {
        var source = new Paragraph { StyleId = "EmptyRaw", MarkFormatting = new() { Bold = true } };
        var before = Snapshot(source); var ledger = Create(source, new(0, 0));
        var style = new Ledger.TypingStyle(source.MarkFormatting!, "PendingRaw");
        ledger.SetMarked(0, "X", new(1, 0), style).State.Text.Should().Be("X");
        var canceled = ledger.Cancel(1);
        canceled.State.ToParagraph().Runs.Should().BeEmpty(); canceled.State.Text.Should().BeEmpty();
        canceled.State.MarkFormatting.Should().Be(source.MarkFormatting); Snapshot(source).Should().Be(before);
    }

    private static Ledger Create(Paragraph source, Ledger.TextRange selection)
    {
        var ledger = Ledger.Create(source, selection); ledger.Should().NotBeNull(); return ledger!;
    }
    private static Paragraph Paragraph(string text) => new() { Runs = { new(text) } };
    private static Ledger.TypingStyle Policy(Run run) => new(run.Formatting, run.StyleId,
        run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip);
    private static Paragraph StyledParagraph() => new()
    {
        StyleId = "BodyRaw", MarkFormatting = new() { Italic = true, ExplicitlyOff = RunToggleOverrides.Bold },
        Formatting = ParagraphFormatting.Default with { TabStops = new[] { new TabStop(36, TabStopAlignment.Decimal) }, RtlIsSet = true },
        Runs =
        {
            new("LEFTtar", new() { ColorHex = "#123456", ThemeColor = new("accent2", "123456", ShadeHex: "BF"),
                ExplicitlyOff = RunToggleOverrides.Bold, FontSizePt = 11.375,
                TextEffects = new() { ContextualAlternates = "<raw/>" } })
                { StyleId = "LeftRaw", HyperlinkUrl = "https://example.invalid/left", HyperlinkTooltip = "Synthetic", FieldLocked = true },
            new("getRIGHT", new() { ColorHex = "#654321", Italic = true })
                { StyleId = "RightRaw", HyperlinkAnchor = "SyntheticAnchor", FieldCodeVisible = true },
        },
    };
    private static IEnumerable<object> CharacterPolicies(Paragraph paragraph) => paragraph.Runs.SelectMany(run =>
        run.Text.Select(character => (object)new { character, run.Formatting, run.StyleId,
            run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip, run.FieldLocked, run.FieldCodeVisible }));
    private static string Snapshot(Paragraph paragraph) => JsonSerializer.Serialize(paragraph);
}
