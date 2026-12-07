namespace FreeW.Core.Model.Tests;

public sealed class TrackedParagraphStyleLinkTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void BodyStyleOnlyChangeIsReviewableAndResolutionIsUndoable(
        bool sourceBound, bool oldStyleAbsent, bool accept)
    {
        var oldStyle = oldStyleAbsent ? null : "Normal";
        var (document, paragraph, bus) = Create(oldStyle);
        var formatting = paragraph.Formatting;
        var run = paragraph.Runs.Single();
        var rawRun = run.Formatting;

        bus.Execute(sourceBound
            ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph, formatting, "Heading1")
            : new SetParagraphStyleCommand(0, "Heading1"));

        paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(formatting);
        AssertLiteral(paragraph, run, rawRun);
        TrackChanges.HasRevisions(document).Should().BeTrue("changing only the body paragraph style is still a tracked formatting edit");
        var revision = paragraph.ParagraphFormatRevision;
        revision.Should().NotBeNull();
        revision!.PreviousParagraphFormatting.Should().BeSameAs(formatting);
        revision.Author.Should().Be("Fixture reviewer");
        revision.DateXml.Should().NotBeNullOrWhiteSpace();

        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, document)
            : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        paragraph.StyleId.Should().Be(accept ? "Heading1" : oldStyle);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        paragraph.Formatting.Should().BeSameAs(formatting);
        AssertLiteral(paragraph, run, rawRun);

        bus.Undo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Heading1", "undoing Reject must recover the authored style, not merely its revision marker");
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        AssertLiteral(paragraph, run, rawRun);
        bus.Redo().Should().BeTrue();
        paragraph.StyleId.Should().Be(accept ? "Heading1" : oldStyle);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        AssertLiteral(paragraph, run, rawRun);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingAnExplicitBodyStyleCanBeAcceptedOrRejected(bool accept)
    {
        var (document, paragraph, bus) = Create("Heading1");
        bus.Execute(new SetParagraphStyleCommand(0, null));
        paragraph.StyleId.Should().BeNull();
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, document)
            : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        paragraph.StyleId.Should().Be(accept ? null : "Heading1");
        bus.Undo().Should().BeTrue();
        paragraph.StyleId.Should().BeNull();
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        bus.Redo().Should().BeTrue();
        paragraph.StyleId.Should().Be(accept ? null : "Heading1");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ExistingTrackFormattingPolicyDoesNotInventARevision(bool track, bool suppressFormatting)
    {
        var (document, paragraph, bus) = Create("Normal");
        document.TrackRevisions = track;
        document.DoNotTrackFormatting = suppressFormatting;
        bus.Execute(new SetParagraphStyleCommand(0, "Heading1"));
        paragraph.StyleId.Should().Be("Heading1");
        paragraph.ParagraphFormatRevision.Should().BeNull();
        bus.Undo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal");
        bus.Redo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Heading1");
    }

    [Fact]
    public void EqualStyleDoesNotCreateRevisionOrHistory()
    {
        var (document, paragraph, bus) = Create("Normal");
        bus.Execute(new SetParagraphStyleCommand(0, "Normal"));
        paragraph.ParagraphFormatRevision.Should().BeNull();
        TrackChanges.HasRevisions(document).Should().BeFalse();
        bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void LegacyDirectFormattingRevisionDoesNotClearTheUnchangedStyle()
    {
        var (document, paragraph, bus) = Create("Heading1");
        var previous = paragraph.Formatting;
        var current = previous with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
        var revision = new ParagraphFormatRevision(previous, "Fixture reviewer", "2026-01-01T00:00:00Z");
        paragraph.Formatting = current;
        paragraph.ParagraphFormatRevision = revision;
        RevisionResolutionCoordinator.RejectAll(bus, document).Should().BeTrue();
        paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(previous);
        bus.Undo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(current);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
    }

    private static (TextDocument Document, Paragraph Paragraph, DocumentCommandBus Bus) Create(string? style)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.TrackRevisions = true;
        document.DoNotTrackFormatting = false;
        var paragraph = new Paragraph
        {
            StyleId = style,
            Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true },
        };
        paragraph.Runs.Add(new Run("Body style link", RunFormatting.Default with { Italic = true })
            { StyleId = "Emphasis" });
        document.Blocks.Add(paragraph);
        return (document, paragraph, new DocumentCommandBus(new Context(document)));
    }

    private static void AssertLiteral(Paragraph paragraph, Run run, RunFormatting formatting)
    {
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Text.Should().Be("Body style link");
        run.StyleId.Should().Be("Emphasis");
        run.Formatting.Should().BeSameAs(formatting);
        run.FormatRevision.Should().BeNull("paragraph pStyle tracking must not be encoded as character rStyle formatting");
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor => "Fixture reviewer";
    }
}
