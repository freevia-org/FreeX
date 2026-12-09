using System.Text.Json;
using FluentAssertions.Execution;

namespace FreeW.Core.Model.Tests;

public sealed class FormatRevisionPriorCharacterStyleContractTests
{
    private const string Date = "2026-01-02T03:04:05Z";

    [Fact]
    public void ThreeArgumentConstructionAndDeconstructionRemainCompatible()
    {
        var raw = Raw(); var revision = new FormatRevision(raw, "Reviewer", Date);
        var (previous, author, date) = revision;
        previous.Should().BeSameAs(raw); author.Should().Be("Reviewer"); date.Should().Be(Date);
        revision.PreviousStyleId.Should().BeNull();
        revision.Should().Be(new FormatRevision(raw, "Reviewer", Date));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("PriorStyle")]
    public void FullRecordEqualityIncludesTheOptionalPriorStyle(string? priorStyle)
    {
        var revision = new FormatRevision(Raw(), "Reviewer", Date) { PreviousStyleId = priorStyle };
        var equal = revision with { }; var different = revision with { PreviousStyleId = priorStyle is null ? "PriorStyle" : null };
        equal.Should().Be(revision); (equal == revision).Should().BeTrue();
        different.Should().NotBe(revision); (different == revision).Should().BeFalse();
        new HashSet<FormatRevision> { revision, equal, different }.Should().HaveCount(2);
        var (raw, author, date) = equal;
        raw.Should().Be(revision.PreviousFormatting); author.Should().Be("Reviewer"); date.Should().Be(Date);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("PriorStyle")]
    public void ModelAndRangeClonesPreservePriorMetadataWhileStripRemovesIt(string? priorStyle)
    {
        var revision = new FormatRevision(Raw(), "Earlier reviewer", Date) { PreviousStyleId = priorStyle };
        var source = new Paragraph { Runs = { new Run("BODY", Raw()) { StyleId = "CurrentStyle", FormatRevision = revision } } };
        var paragraphClone = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        var rangeClone = RevisionEditPlanner.CloneRunWithText(source.Runs[0], "OD");
        foreach (var copy in new[] { paragraphClone.Runs.Single(), rangeClone })
        {
            copy.Should().NotBeSameAs(source.Runs[0]); copy.StyleId.Should().Be("CurrentStyle");
            copy.FormatRevision.Should().Be(revision); copy.FormatRevision!.PreviousStyleId.Should().Be(priorStyle);
            copy.StyleId = "OtherCurrent";
            copy.FormatRevision = copy.FormatRevision! with { PreviousStyleId = "OtherPrior" };
        }
        source.Runs[0].StyleId.Should().Be("CurrentStyle"); source.Runs[0].FormatRevision.Should().BeSameAs(revision);
        revision.PreviousStyleId.Should().Be(priorStyle);
        var stripped = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Strip).Runs.Single();
        stripped.StyleId.Should().Be("CurrentStyle"); stripped.FormatRevision.Should().BeNull();
    }

    [Theory]
    [InlineData("single-run")]
    [InlineData("paragraph")]
    [InlineData("range-planner")]
    public void RawFormattingProducersCaptureStyledSourceOnceAcrossRepeatedEdits(string producer)
    {
        var document = Document("CurrentStyle"); document.TrackRevisions = true;
        var paragraph = document.Paragraphs.Single(); var original = paragraph.Runs[0].Formatting;
        var context = new Context(document); var commands = new DocumentCommandBus(context);
        Change(initialChange: true); var first = paragraph.Runs.Single().FormatRevision;
        first.Should().NotBeNull(); first!.PreviousStyleId.Should().Be("CurrentStyle");
        first.PreviousFormatting.Should().BeSameAs(original); first.Author.Should().Be("First reviewer");
        var firstDate = first.DateXml;

        context.Author = "Later reviewer"; Change(initialChange: false);

        var run = paragraph.Runs.Single(); run.StyleId.Should().Be("CurrentStyle");
        run.Formatting.Italic.Should().BeTrue(); run.Formatting.Bold.Should().BeTrue();
        run.FormatRevision.Should().BeSameAs(first); first.PreviousStyleId.Should().Be("CurrentStyle");
        first.PreviousFormatting.Should().BeSameAs(original); first.Author.Should().Be("First reviewer"); first.DateXml.Should().Be(firstDate);

        void Change(bool initialChange)
        {
            Func<RunFormatting, RunFormatting> transform = initialChange ? raw => raw with { Italic = true } : raw => raw with { Bold = true };
            switch (producer)
            {
                case "single-run": commands.Execute(new SetRunFormattingCommand(0, 0, transform(paragraph.Runs[0].Formatting))); break;
                case "paragraph": commands.Execute(new FormatParagraphRunsCommand(0, transform)); break;
                case "range-planner":
                    RevisionEditPlanner.ApplyFormattingRange(paragraph, 0, 4, transform, document, context.Author, Date).Should().BeTrue(); break;
                default: throw new ArgumentOutOfRangeException(nameof(producer));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedSelectiveAndBulkRejectRestoreBothNonNullStyleRolesThroughUndoRedo(bool bulk)
    {
        var document = Document("CurrentStyle"); var paragraph = document.Paragraphs.Single(); var run = paragraph.Runs.Single();
        var current = run.Formatting; var previous = current with { Italic = true, FontSizePt = 11 };
        var revision = new FormatRevision(previous, "Reviewer", Date) { PreviousStyleId = "PriorStyle" }; run.FormatRevision = revision;
        var other = new Paragraph("UNRELATED"); document.Blocks.Add(other); var roots = document.Blocks.ToArray();
        var before = JsonSerializer.Serialize(document.Blocks); var bus = new DocumentCommandBus(new Context(document));
        var initial = bus.GetCommittedState(); var changed = 0; bus.Changed += () => changed++;
        var entry = RevisionList.Enumerate(document).Should().ContainSingle().Which;

        (bulk ? RevisionResolutionCoordinator.RejectAll(bus, document) : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        var accepted = bus.GetCommittedState(); var after = JsonSerializer.Serialize(document.Blocks);
        using var assertions = new AssertionScope();
        AssertResolved(); accepted.Identity.Should().NotBe(initial.Identity);
        bus.Undo().Should().BeTrue(); JsonSerializer.Serialize(document.Blocks).Should().Be(before);
        run.StyleId.Should().Be("CurrentStyle"); run.Formatting.Should().BeSameAs(current); run.FormatRevision.Should().BeSameAs(revision);
        bus.GetCommittedState().Identity.Should().Be(initial.Identity); document.Blocks.Should().Equal(roots);
        bus.Redo().Should().BeTrue(); AssertResolved(); JsonSerializer.Serialize(document.Blocks).Should().Be(after);
        bus.GetCommittedState().Identity.Should().Be(accepted.Identity); changed.Should().Be(3);

        void AssertResolved()
        {
            document.Blocks.Should().Equal(roots); paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
            run.StyleId.Should().Be("PriorStyle"); run.Formatting.Should().BeSameAs(previous); run.FormatRevision.Should().BeNull();
            other.PlainText.Should().Be("UNRELATED"); RevisionList.Enumerate(document).Should().BeEmpty();
        }
    }

    [Fact]
    public void CompareTracksAStyleOnlyDifferenceWhenDirectFormattingIsEqual()
    {
        var original = Document("BeforeStyle"); var revised = Document("AfterStyle");
        var old = original.Paragraphs.Single().Runs.Single(); var current = revised.Paragraphs.Single().Runs.Single();
        old.Formatting.Should().Be(current.Formatting);
        var before = JsonSerializer.Serialize(original.Blocks); var after = JsonSerializer.Serialize(revised.Blocks);
        var compared = DocumentCompare.Compare(original, revised, "Compare reviewer", Date, CompareSettings.Default);
        var run = compared.Paragraphs.Single().Runs.Single();
        run.StyleId.Should().Be("AfterStyle"); run.Formatting.Should().Be(current.Formatting);
        run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be("BeforeStyle");
        run.FormatRevision.PreviousFormatting.Should().Be(old.Formatting); run.FormatRevision.Author.Should().Be("Compare reviewer");
        run.FormatRevision.DateXml.Should().Be(Date); RevisionList.Enumerate(compared).Should().ContainSingle();
        JsonSerializer.Serialize(original.Blocks).Should().Be(before); JsonSerializer.Serialize(revised.Blocks).Should().Be(after);
    }

    [Fact]
    public void CompareKeepsAnAlreadyPendingEarlierRevisionAcrossALaterStyleDifference()
    {
        var original = Document("BeforeStyle"); var revised = Document("AfterStyle");
        var current = revised.Paragraphs.Single().Runs.Single(); var previous = Raw() with { FontSizePt = 10, Italic = true };
        var earlier = new FormatRevision(previous, "Earlier reviewer", Date) { PreviousStyleId = "PriorStyle" };
        current.FormatRevision = earlier;
        var compared = DocumentCompare.Compare(original, revised, "Later compare reviewer", "2026-03-04T05:06:07Z", CompareSettings.Default);
        var run = compared.Paragraphs.Single().Runs.Single();
        run.StyleId.Should().Be("AfterStyle"); run.FormatRevision.Should().Be(earlier);
        run.FormatRevision!.PreviousStyleId.Should().Be("PriorStyle"); run.FormatRevision.Author.Should().Be("Earlier reviewer");
        run.FormatRevision.DateXml.Should().Be(Date); current.FormatRevision.Should().BeSameAs(earlier);
        original.Paragraphs.Single().Runs.Single().FormatRevision.Should().BeNull();
    }

    private static RunFormatting Raw() => new() { FontFamily = "Carlito", FontSizePt = 12, LanguageTag = "en-US" };
    private static TextDocument Document(string style)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph { Runs = { new Run("BODY", Raw()) { StyleId = style } } });
        foreach (var id in new[] { "PriorStyle", "CurrentStyle", "BeforeStyle", "AfterStyle" })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Character };
        return document;
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; public string Author { get; set; } = "First reviewer"; public string? RevisionAuthor => Author; }
}
