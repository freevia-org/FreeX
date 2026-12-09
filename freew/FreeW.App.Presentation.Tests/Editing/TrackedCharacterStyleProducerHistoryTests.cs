using System.Text.Json;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class TrackedCharacterStyleProducerHistoryTests
{
    [Fact]
    public void CanonicalStyleOnlyApplicationTracksTheAbsentPriorLinkAndRejectHistoryRestoresBothRoles()
    {
        var raw = new RunFormatting { FontFamily = "Carlito", FontSizePt = 12, Bold = true };
        var original = new Run("BODY", raw); var paragraph = new Paragraph { Runs = { original } };
        var document = new TextDocument { TrackRevisions = true }; document.Blocks.Add(paragraph);
        document.Styles["StyleOnlyBold"] = new DocumentStyle
            { Id = "StyleOnlyBold", Name = "Style Only Bold", Type = StyleType.Character, Run = new() { Bold = true } };
        using var owner = new OpenDocumentEditingSession(document); var view = new DocumentEditingSession();
        using var lease = owner.AttachBodyView(view);
        var initial = owner.GetCommittedState().Identity;
        var range = new DocumentTextRange(new DocumentTextPosition(0, 0), new DocumentTextPosition(0, 4));
        var applied = view.ApplyNamedStyle("StyleOnlyBold", new NamedStyleApplicationTarget([range], [0], HasTextSelection: true));
        applied.Should().NotBeNull(); applied!.ModelChanged.Should().BeTrue();
        var styled = paragraph.Runs.Single(); styled.Formatting.Should().Be(raw); styled.StyleId.Should().Be("StyleOnlyBold");
        styled.FormatRevision.Should().NotBeNull(); styled.FormatRevision!.PreviousStyleId.Should().BeNull();
        styled.FormatRevision.PreviousFormatting.Should().Be(raw); var revision = styled.FormatRevision;
        var styledIdentity = owner.GetCommittedState().Identity; styledIdentity.Should().NotBe(initial);
        var target = view.Review.ResolveRevisionTarget(view.Review.ListRevisions().Should().ContainSingle().Which);
        target.Should().NotBeNull(); view.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeTrue();
        var rejectedIdentity = owner.GetCommittedState().Identity;
        paragraph.Runs.Single().StyleId.Should().BeNull(); paragraph.Runs[0].Formatting.Should().Be(raw);
        paragraph.Runs[0].FormatRevision.Should().BeNull();

        view.Commands.Undo().Should().BeTrue(); paragraph.Runs[0].StyleId.Should().Be("StyleOnlyBold");
        paragraph.Runs[0].FormatRevision.Should().BeSameAs(revision); owner.GetCommittedState().Identity.Should().Be(styledIdentity);
        view.Commands.Undo().Should().BeTrue(); paragraph.Runs.Single().Should().BeSameAs(original);
        original.StyleId.Should().BeNull(); original.FormatRevision.Should().BeNull(); original.Formatting.Should().BeSameAs(raw);
        owner.GetCommittedState().Identity.Should().Be(initial);
        view.Commands.Redo().Should().BeTrue(); paragraph.Runs[0].StyleId.Should().Be("StyleOnlyBold");
        paragraph.Runs[0].FormatRevision.Should().BeSameAs(revision);
        view.Commands.Redo().Should().BeTrue(); paragraph.Runs[0].StyleId.Should().BeNull();
        paragraph.Runs[0].FormatRevision.Should().BeNull(); owner.GetCommittedState().Identity.Should().Be(rejectedIdentity);
        lease.IsCurrent.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedCanonicalRawEditsRetainTheEarliestStyleAndAcceptedReplayPayload(bool pending)
    {
        var document = new TextDocument { TrackRevisions = true };
        var raw = new RunFormatting { FontFamily = "Carlito", FontSizePt = 12, LanguageTag = "en-US" };
        var previous = raw with { FontSizePt = 10, Italic = true };
        var existing = pending ? new FormatRevision(previous, "Earlier reviewer", "2026-01-01T01:02:03Z")
            { PreviousStyleId = "EarliestStyle" } : null;
        var original = new Run("BODY", raw) { StyleId = "CurrentStyle", FormatRevision = existing };
        var paragraph = new Paragraph { Runs = { original } }; document.Blocks.Add(paragraph);
        document.Styles["CurrentStyle"] = new DocumentStyle
            { Id = "CurrentStyle", Name = "Current", Type = StyleType.Character, Run = new() { Underline = true } };
        document.Styles["EarliestStyle"] = new DocumentStyle
            { Id = "EarliestStyle", Name = "Earliest", Type = StyleType.Character };
        var catalog = JsonSerializer.Serialize(document.Styles); var before = JsonSerializer.Serialize(document.Blocks);
        var date = "2026-02-02T03:04:05Z";
        using var owner = new OpenDocumentEditingSession(document);
        var view = new DocumentEditingSession(() => "Current reviewer", () => date);
        using var lease = owner.AttachBodyView(view);
        var initial = owner.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        using var observation = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var range = new DocumentTextRange(new DocumentTextPosition(0, 0), new DocumentTextPosition(0, 4));

        view.TryApplyRunFormatting([range], value => value with { Italic = true }).Should().BeTrue();
        var firstRun = paragraph.Runs.Single(); var first = firstRun.FormatRevision!;
        first.Should().NotBeNull(); first.PreviousStyleId.Should().Be(pending ? "EarliestStyle" : "CurrentStyle");
        first.PreviousFormatting.Should().BeSameAs(pending ? previous : raw);
        if (pending) first.Should().BeSameAs(existing);
        else first.DateXml.Should().Be(date);
        var firstIdentity = owner.GetCommittedState().Identity; firstIdentity.Should().NotBe(initial.Identity);
        var firstDate = first.DateXml; var firstAuthor = first.Author;
        date = "2026-03-03T04:05:06Z";

        view.TryApplyRunFormatting([range], value => value with { Bold = true }).Should().BeTrue();
        var acceptedRun = paragraph.Runs.Single(); var after = JsonSerializer.Serialize(document.Blocks);
        var accepted = owner.GetCommittedState();
        AssertAccepted(); AssertExport();
        accepted.Identity.Should().NotBe(firstIdentity); JsonSerializer.Serialize(document.Styles).Should().Be(catalog);

        view.Commands.Undo().Should().BeTrue(); paragraph.Runs.Single().Should().BeSameAs(firstRun);
        paragraph.Runs[0].FormatRevision.Should().BeSameAs(first); owner.GetCommittedState().Identity.Should().Be(firstIdentity);
        view.Commands.Undo().Should().BeTrue(); paragraph.Runs.Single().Should().BeSameAs(original);
        JsonSerializer.Serialize(document.Blocks).Should().Be(before); original.FormatRevision.Should().BeSameAs(existing);
        original.StyleId.Should().Be("CurrentStyle"); owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        view.Commands.CanUndo.Should().BeFalse(); view.Commands.CanRedo.Should().BeTrue();

        // The providers now differ; Redo must install accepted data, not recapture a later revision.
        date = "2026-04-04T05:06:07Z";
        view.Commands.Redo().Should().BeTrue(); view.Commands.Redo().Should().BeTrue();
        paragraph.Runs.Single().Should().BeSameAs(acceptedRun); JsonSerializer.Serialize(document.Blocks).Should().Be(after);
        owner.GetCommittedState().Identity.Should().Be(accepted.Identity); AssertAccepted(); AssertExport();
        lease.IsCurrent.Should().BeTrue(); JsonSerializer.Serialize(document.Styles).Should().Be(catalog);
        transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Redo);
        faults.Should().BeEmpty();

        void AssertAccepted()
        {
            var run = paragraph.Runs.Single(); run.StyleId.Should().Be("CurrentStyle");
            run.Formatting.Italic.Should().BeTrue(); run.Formatting.Bold.Should().BeTrue(); run.Formatting.Underline.Should().BeFalse();
            DocumentRunFormattingResolver.Resolve(document, paragraph, run).Underline.Should().BeTrue();
            run.FormatRevision.Should().BeSameAs(first); first.PreviousStyleId.Should().Be(pending ? "EarliestStyle" : "CurrentStyle");
            first.Author.Should().Be(firstAuthor); first.DateXml.Should().Be(firstDate);
        }

        void AssertExport()
        {
            using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
            var fresh = DocxReader.Read(bytes); var run = fresh.Paragraphs.Single().Runs.Single();
            run.StyleId.Should().Be("CurrentStyle"); run.FormatRevision.Should().NotBeNull();
            run.FormatRevision!.PreviousStyleId.Should().Be(pending ? "EarliestStyle" : "CurrentStyle");
            run.FormatRevision.Author.Should().Be(firstAuthor); run.FormatRevision.DateXml.Should().Be(firstDate);
            run.FormatRevision.PreviousFormatting.FontSizePt.Should().Be(pending ? 10 : 12);
            run.FormatRevision.PreviousFormatting.Italic.Should().Be(pending);
            JsonSerializer.Serialize(document.Blocks).Should().Be(after);
        }
    }
}
