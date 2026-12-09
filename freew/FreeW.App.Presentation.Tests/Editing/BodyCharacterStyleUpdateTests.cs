using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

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
