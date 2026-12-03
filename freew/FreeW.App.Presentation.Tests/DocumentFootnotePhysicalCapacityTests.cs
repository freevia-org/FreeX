using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentFootnotePhysicalCapacityTests
{
    [Fact]
    public void EachFragmentUsesItsOwnPhysicalCapacityAndPreservesEverySourceWord()
    {
        var source = string.Join(" ", Enumerable.Range(0, 400).Select(index => $"N{index:0000}"));
        var document = TextDocument.CreateEmpty(); document.Footnotes.Add(1, new Footnote(1, source));
        var requests = new List<int>();
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480, index =>
        {
            requests.Add(index);
            // Deliberately unequal capacities and nonadjacent physical identities: the final
            // receiving page is a host decision, not an inferred uniform continuation page.
            return new DocumentFootnotePageCapacity(2 + index * 2, index % 2 == 0 ? 50 : 110);
        });

        plan.Pages.Should().HaveCountGreaterThan(3);
        requests.Should().Equal(Enumerable.Range(0, plan.Pages.Count));
        plan.Pages.Select(page => page.PageNumber).Should().Equal(requests.Select(index => 3 + index * 2));
        plan.Pages.Select(page => page.AvailableHeightDip).Should().Equal(requests.Select(index => index % 2 == 0 ? 50d : 110d));
        plan.Pages.Should().OnlyContain(page => page.EstimatedHeightDip <= page.AvailableHeightDip);
        string.Join(" ", plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.Text)).Should().Be(source);
        plan.Pages[0].Fragments[0].StartsNote.Should().BeTrue();
        plan.Pages[^1].Fragments[^1].EndsNote.Should().BeTrue();
        document.Footnotes[1].PlainText.Should().Be(source);
    }

    [Theory]
    [InlineData(-1, 50)]
    [InlineData(0, double.NaN)]
    [InlineData(0, double.PositiveInfinity)]
    public void InvalidPhysicalCapacityIsRejectedBeforeAllocation(int physicalPage, double height)
    {
        var document = TextDocument.CreateEmpty(); document.Footnotes.Add(1, new Footnote(1, "N0000"));
        Action action = () => DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 480,
            _ => new DocumentFootnotePageCapacity(physicalPage, height));
        action.Should().Throw<ArgumentOutOfRangeException>();
        document.Footnotes[1].PlainText.Should().Be("N0000");
    }
}
