namespace FreeW.Core.Model.Tests;

public sealed class TrackedParagraphStyleCompositionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void StyleAndDirectFormattingKeepTheFirstCompleteSnapshot(bool styleFirst, bool sourceBound)
    {
        var (document, paragraph, context, bus) = Create();
        var original = paragraph.Formatting; var run = paragraph.Runs.Single();
        var changed = original with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
        IDocumentCommand Style() => sourceBound
            ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "Heading1")
            : new SetParagraphStyleCommand(0, "Heading1");
        IDocumentCommand Format() => sourceBound
            ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph, changed)
            : new SetParagraphFormattingCommand(0, changed);
        bus.Execute(styleFirst ? Style() : Format());
        var first = paragraph.ParagraphFormatRevision;
        first.Should().NotBeNull();
        first!.PreviousStyle.Should().NotBeNull(); first.PreviousStyle!.StyleId.Should().Be("Normal");
        first.PreviousParagraphFormatting.Should().BeSameAs(original);
        first.Author.Should().Be("First reviewer"); first.DateXml.Should().NotBeNullOrWhiteSpace();
        context.RevisionAuthor = "Later reviewer";
        bus.Execute(styleFirst ? Format() : Style());
        paragraph.StyleId.Should().Be("Heading1"); paragraph.Formatting.Should().BeSameAs(changed);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(first);
        RevisionResolutionCoordinator.RejectAll(bus, document).Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal"); paragraph.Formatting.Should().BeSameAs(original);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        paragraph.Runs.Single().Should().BeSameAs(run); run.StyleId.Should().Be("Emphasis");
        bus.Undo().Should().BeTrue(); paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(changed); paragraph.ParagraphFormatRevision.Should().BeSameAs(first);
        bus.Redo().Should().BeTrue(); paragraph.StyleId.Should().Be("Normal");
        paragraph.Formatting.Should().BeSameAs(original); paragraph.ParagraphFormatRevision.Should().BeNull();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DirectFormattingRedoRetainsAcceptedPolicyIncludingAbsence(bool sourceBound, bool initiallyTracked)
    {
        var (document, paragraph, context, bus) = Create(); document.TrackRevisions = initiallyTracked;
        var original = paragraph.Formatting; var changed = original with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
        bus.Execute(sourceBound ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph, changed)
            : new SetParagraphFormattingCommand(0, changed));
        var accepted = paragraph.ParagraphFormatRevision;
        if (initiallyTracked)
        {
            accepted.Should().NotBeNull(); accepted!.PreviousStyle!.StyleId.Should().Be("Normal");
            accepted.PreviousParagraphFormatting.Should().BeSameAs(original);
            accepted.Author.Should().Be("First reviewer"); accepted.DateXml.Should().NotBeNullOrWhiteSpace();
        }
        else accepted.Should().BeNull();
        bus.Undo().Should().BeTrue(); paragraph.Formatting.Should().BeSameAs(original);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        document.TrackRevisions = !initiallyTracked; document.DoNotTrackFormatting = initiallyTracked;
        context.RevisionAuthor = "Later reviewer";
        bus.Redo().Should().BeTrue(); paragraph.Formatting.Should().BeSameAs(changed);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(accepted); paragraph.StyleId.Should().Be("Normal");
        bus.Undo().Should().BeTrue(); paragraph.Formatting.Should().BeSameAs(original);
        paragraph.ParagraphFormatRevision.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyUnknownAndCapturedNullHaveDistinctRejectSemantics(bool capturedAbsence)
    {
        var (document, paragraph, _, bus) = Create(); paragraph.StyleId = "Heading1";
        var old = paragraph.Formatting;
        var revision = new ParagraphFormatRevision(old, "First reviewer", "2026-01-01T00:00:00Z")
            { PreviousStyle = capturedAbsence ? new ParagraphStyleSnapshot(null) : null };
        paragraph.ParagraphFormatRevision = revision;
        paragraph.Formatting = old with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
        var clone = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
        clone.ParagraphFormatRevision.Should().BeSameAs(revision); clone.StyleId.Should().Be("Heading1");
        var (previousFormatting, author, date) = revision;
        previousFormatting.Should().BeSameAs(old); author.Should().Be("First reviewer"); date.Should().Be("2026-01-01T00:00:00Z");
        RevisionResolutionCoordinator.RejectAll(bus, document).Should().BeTrue();
        paragraph.StyleId.Should().Be(capturedAbsence ? null : "Heading1");
        paragraph.Formatting.Should().BeSameAs(old); paragraph.ParagraphFormatRevision.Should().BeNull();
        bus.Undo().Should().BeTrue(); paragraph.StyleId.Should().Be("Heading1");
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        bus.Redo().Should().BeTrue(); paragraph.StyleId.Should().Be(capturedAbsence ? null : "Heading1");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectApplyRefusesUnknownPriorStyleBeforeAnyFormattingWrite(bool sourceBound)
    {
        var (document, paragraph, context, _) = Create(); var original = paragraph.Formatting;
        var legacy = new ParagraphFormatRevision(original, "Earlier reviewer", "2026-01-01T00:00:00Z");
        paragraph.ParagraphFormatRevision = legacy; var run = paragraph.Runs.Single();
        IDocumentCommand command = sourceBound
            ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph,
                original with { SpaceAfterPt = 30, SpaceAfterIsSet = true }, "Heading1")
            : new SetParagraphStyleCommand(0, "Heading1");
        Action apply = () => command.Apply(context);
        apply.Should().Throw<InvalidOperationException>();
        paragraph.StyleId.Should().Be("Normal"); paragraph.Formatting.Should().BeSameAs(original);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(legacy); paragraph.Runs.Single().Should().BeSameAs(run);
        run.StyleId.Should().Be("Emphasis");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualStyleOnLegacyRevisionDoesNotCreateHistory(bool sourceBound)
    {
        var (document, paragraph, _, bus) = Create();
        var legacy = new ParagraphFormatRevision(paragraph.Formatting, "Earlier reviewer", null);
        paragraph.ParagraphFormatRevision = legacy; var notifications = 0; bus.Changed += () => notifications++;
        bus.Execute(sourceBound ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "Normal")
            : new SetParagraphStyleCommand(0, "Normal"));
        paragraph.ParagraphFormatRevision.Should().BeSameAs(legacy); paragraph.StyleId.Should().Be("Normal");
        bus.CanUndo.Should().BeFalse(); notifications.Should().Be(0);
    }

    [Fact]
    public void ForeignParagraphReplacementCannotReceiveAStoredStyleRevision()
    {
        var (document, paragraph, context, _) = Create();
        var command = new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "Heading1");
        var replacement = new Paragraph("Replacement") { StyleId = "Normal" }; document.Blocks[0] = replacement;
        Action apply = () => command.Apply(context); apply.Should().Throw<InvalidOperationException>();
        paragraph.StyleId.Should().Be("Normal"); paragraph.ParagraphFormatRevision.Should().BeNull();
        replacement.StyleId.Should().Be("Normal"); replacement.ParagraphFormatRevision.Should().BeNull();
    }

    private static (TextDocument, Paragraph, Context, DocumentCommandBus) Create()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        var paragraph = new Paragraph("Tracked composition") { StyleId = "Normal",
            Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true } };
        paragraph.Runs.Single().StyleId = "Emphasis"; document.Blocks.Add(paragraph);
        var context = new Context(document); return (document, paragraph, context, new DocumentCommandBus(context));
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor { get; set; } = "First reviewer";
    }
}
