using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceStoryMatchContractTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }
    private static readonly FindReplaceReplaceRequest Request = new("cat", "dog", new());
    private static (TextDocument Document, HeaderFooter Story, Paragraph Target, FindReplaceStoryMatch Match) Fixture()
    {
        var target = new Paragraph("cat"); var story = HeaderFooter.FromOrderedBlocks([target]);
        var document = new TextDocument { Header = story };
        return (document, story, target, FindReplaceStoryPlanner.FindNext(document, Request.ToSearchRequest())!);
    }
    private static FindReplaceStoryMatch Unbound(FindReplaceStoryMatch match) => new(
        match.Address, match.Start, match.Length, match.StoryNumber, match.Slot, match.MatchedText, match.Context);

    [Fact]
    public void RepeatedFindResultsHaveTheSameRecordValueAndHash()
    {
        var f = Fixture(); var again = FindReplaceStoryPlanner.FindNext(f.Document, Request.ToSearchRequest())!;
        f.Match.Equals(again).Should().BeTrue(); again.Equals(f.Match).Should().BeTrue();
        (f.Match == again).Should().BeTrue(); f.Match.GetHashCode().Should().Be(again.GetHashCode());
        new HashSet<FindReplaceStoryMatch> { f.Match }.Contains(again).Should().BeTrue();
    }

    [Fact]
    public void RuntimeBoundAndManualDescriptorsHaveTheSameRecordValueAndHash()
    {
        var f = Fixture(); var manual = Unbound(f.Match);
        f.Match.Should().Be(manual); manual.Should().Be(f.Match);
        f.Match.GetHashCode().Should().Be(manual.GetHashCode());
        new Dictionary<FindReplaceStoryMatch, string> { [f.Match] = "found" }[manual].Should().Be("found");
    }

    [Fact]
    public void JsonPreservesOnlyTheExistingMatchDataAndCanRoundTripAnUnboundDescriptor()
    {
        var f = Fixture(); var manual = Unbound(f.Match);
        var json = JsonSerializer.Serialize(f.Match); json.Should().Be(JsonSerializer.Serialize(manual));
        using var parsed = JsonDocument.Parse(json);
        parsed.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "Address", "Start", "Length", "StoryNumber", "Slot", "MatchedText", "Context", "Kind", "End");
        var roundTrip = JsonSerializer.Deserialize<FindReplaceStoryMatch>(json)!;
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, roundTrip, Request);
        edit.Command!.Apply(new Context(f.Document)); f.Target.PlainText.Should().Be("dog");
    }

    [Fact]
    public void WithCopyRetainsRuntimeOwnerWhileItsDisplayDataChanges()
    {
        var f = Fixture(); var copy = f.Match with { Context = "display only" };
        var earlier = new Paragraph("earlier"); f.Story.PrepareSplice(f.Story.RootRange(0, 0), [earlier]).Apply();
        FindReplaceStoryPlanner.IsCurrent(f.Document, Request.ToSearchRequest(), copy).Should().BeTrue();
        var edit = FindReplaceStoryPlanner.PlanReplacement(f.Document, copy, Request);
        edit.Command!.Apply(new Context(f.Document)); earlier.PlainText.Should().Be("earlier"); f.Target.PlainText.Should().Be("dog");
    }

    [Fact]
    public void WithCopyRefusesAReplacedOwnerBeforePlanning()
    {
        var f = Fixture(); var copy = f.Match with { Context = "display only" };
        f.Document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("cat")]);
        FindReplaceStoryPlanner.IsCurrent(f.Document, Request.ToSearchRequest(), copy).Should().BeFalse();
        Action plan = () => FindReplaceStoryPlanner.PlanReplacement(f.Document, copy, Request);
        plan.Should().Throw<HeaderFooterIntegrityException>(); f.Target.PlainText.Should().Be("cat");
    }

    [Fact]
    public void ManualUnboundDescriptorRetainsItsDocumentedOrdinalCompatibility()
    {
        var f = Fixture(); var manual = Unbound(f.Match);
        var earlier = new Paragraph("cat"); f.Story.PrepareSplice(f.Story.RootRange(0, 0), [earlier]).Apply();
        FindReplaceStoryPlanner.PlanReplacement(f.Document, manual, Request).Command!.Apply(new Context(f.Document));
        earlier.PlainText.Should().Be("dog"); f.Target.PlainText.Should().Be("cat");
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void EachExistingDataFieldStillParticipatesInRecordEquality(int field)
    {
        var match = Fixture().Match;
        var other = field switch
        {
            0 => match with { Address = new(DocumentStoryKind.HeaderFooter, 99) },
            1 => match with { Start = match.Start + 1 },
            2 => match with { Length = match.Length + 1 },
            3 => match with { StoryNumber = match.StoryNumber + 1 },
            4 => match with { Slot = StoryHeaderFooterSlot.Footer },
            5 => match with { MatchedText = "different" },
            _ => match with { Context = "different" }
        };
        match.Equals(other).Should().BeFalse(); other.Equals(match).Should().BeFalse();
    }
}
