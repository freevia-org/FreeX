namespace FreeW.Core.Model.Tests;

public sealed class TrackedParagraphStyleReplayPolicyTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RedoKeepsTheAcceptedRevisionRatherThanLaterTrackingPolicy(bool sourceBound, bool initiallyTracked)
    {
        var (document, paragraph, context, bus) = Create();
        document.TrackRevisions = initiallyTracked;
        var formatting = paragraph.Formatting;
        var run = paragraph.Runs.Single();
        var runFormatting = run.Formatting;
        bus.Execute(StyleCommand(document, paragraph, sourceBound));

        paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(formatting);
        AssertLiteral(paragraph, run, runFormatting);
        var acceptedRevision = paragraph.ParagraphFormatRevision;
        if (initiallyTracked)
        {
            acceptedRevision.Should().NotBeNull();
            acceptedRevision!.PreviousParagraphFormatting.Should().BeSameAs(formatting);
            acceptedRevision.Author.Should().Be("Original reviewer");
            acceptedRevision.DateXml.Should().NotBeNullOrWhiteSpace();
        }
        else
        {
            acceptedRevision.Should().BeNull();
        }
        var acceptedAuthor = acceptedRevision?.Author;
        var acceptedDate = acceptedRevision?.DateXml;

        bus.Undo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal");
        paragraph.ParagraphFormatRevision.Should().BeNull();
        context.RevisionAuthor = "Later reviewer";
        document.TrackRevisions = !initiallyTracked;
        document.DoNotTrackFormatting = initiallyTracked;

        bus.Redo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Heading1");
        paragraph.ParagraphFormatRevision.Should().BeSameAs(acceptedRevision,
            "Redo must restore the accepted tracked revision object or accepted absence, not consult later tracking policy");
        if (acceptedRevision is not null)
        {
            paragraph.ParagraphFormatRevision!.Author.Should().Be(acceptedAuthor);
            paragraph.ParagraphFormatRevision.DateXml.Should().Be(acceptedDate);
            paragraph.ParagraphFormatRevision.PreviousParagraphFormatting.Should().BeSameAs(formatting);
        }
        paragraph.Formatting.Should().BeSameAs(formatting);
        AssertLiteral(paragraph, run, runFormatting);

        bus.Undo().Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal");
        paragraph.ParagraphFormatRevision.Should().BeNull();
        AssertLiteral(paragraph, run, runFormatting);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrackedStyleLinkRefusesAnIncompleteLegacyRevisionWithoutChangingItsSource(bool sourceBound)
    {
        var (document, paragraph, _, bus) = Create();
        document.TrackRevisions = true;
        var previousFormatting = paragraph.Formatting;
        var currentFormatting = previousFormatting with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
        var legacy = new ParagraphFormatRevision(previousFormatting, "Earlier reviewer", "2026-01-01T00:00:00Z");
        paragraph.Formatting = currentFormatting;
        paragraph.ParagraphFormatRevision = legacy;
        var run = paragraph.Runs.Single();
        var runFormatting = run.Formatting;
        var notifications = 0;
        bus.Changed += () => notifications++;

        Action apply = () => bus.Execute(StyleCommand(document, paragraph, sourceBound));
        apply.Should().Throw<InvalidOperationException>(
            "the legacy revision never captured an original paragraph style, so a new tracked style link cannot guess it");

        paragraph.StyleId.Should().Be("Normal");
        paragraph.Formatting.Should().BeSameAs(currentFormatting);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(legacy);
        legacy.PreviousParagraphFormatting.Should().BeSameAs(previousFormatting);
        legacy.Author.Should().Be("Earlier reviewer");
        legacy.DateXml.Should().Be("2026-01-01T00:00:00Z");
        AssertLiteral(paragraph, run, runFormatting);
        notifications.Should().Be(0);
        bus.CanUndo.Should().BeFalse();
        bus.CanRedo.Should().BeFalse();
    }

    private static IDocumentCommand StyleCommand(TextDocument document, Paragraph paragraph, bool sourceBound) =>
        sourceBound
            ? new SourceBoundParagraphFormattingCommand(document, 0, paragraph, paragraph.Formatting, "Heading1")
            : new SetParagraphStyleCommand(0, "Heading1");

    private static (TextDocument Document, Paragraph Paragraph, Context Context, DocumentCommandBus Bus) Create()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.DoNotTrackFormatting = false;
        var paragraph = new Paragraph
        {
            StyleId = "Normal",
            Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true },
        };
        paragraph.Runs.Add(new Run("Body style replay", RunFormatting.Default with { Italic = true })
            { StyleId = "Emphasis" });
        document.Blocks.Add(paragraph);
        var context = new Context(document) { RevisionAuthor = "Original reviewer" };
        return (document, paragraph, context, new DocumentCommandBus(context));
    }

    private static void AssertLiteral(Paragraph paragraph, Run run, RunFormatting formatting)
    {
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
        run.Text.Should().Be("Body style replay");
        run.StyleId.Should().Be("Emphasis");
        run.Formatting.Should().BeSameAs(formatting);
        run.FormatRevision.Should().BeNull();
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor { get; set; }
    }
}
