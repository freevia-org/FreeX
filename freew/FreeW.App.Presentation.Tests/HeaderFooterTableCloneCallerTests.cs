using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class HeaderFooterTableCloneCallerTests
{
    [Theory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    [InlineData(HeaderFooterSlotKind.EvenHeader)]
    [InlineData(HeaderFooterSlotKind.EvenFooter)]
    [InlineData(HeaderFooterSlotKind.FirstHeader)]
    [InlineData(HeaderFooterSlotKind.FirstFooter)]
    public void Unlink_PreservesTableAndCellAliasesWithoutMutatingInheritedStory(HeaderFooterSlotKind slot)
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("left") { Revision = RevisionKind.Inserted });
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("right"));
        table.Rows[0].IsRepeatingHeader = true;
        var source = new HeaderFooter { Table = table };
        source.Paragraphs.AddRange(table.Rows[0].Cells.SelectMany(c => c.Paragraphs));
        var first = new Section(new PageSettings());
        var second = new Section(new PageSettings());
        HeaderFooterDialogPlanner.SetSlot(first.HeadersFooters, slot, source);

        HeaderFooterSectionLinkPlanner.SetLinkedToPrevious([first, second], 1, slot, linked: false).Should().BeTrue();

        var clone = HeaderFooterSectionLinkPlanner.Describe([first, second], 1, slot).Content!;
        clone.Table.Should().NotBeNull().And.NotBeSameAs(table);
        clone.Table!.Rows[0].IsRepeatingHeader.Should().BeTrue();
        clone.Paragraphs[0].Should().BeSameAs(clone.Table.Rows[0].Cells[0].Paragraphs[0]);
        clone.Paragraphs[1].Should().BeSameAs(clone.Table.Rows[0].Cells[1].Paragraphs[0]);
        clone.Paragraphs[0].Runs[0].Revision.Should().Be(RevisionKind.Inserted);
        clone.Paragraphs[0].Runs[0].Text = "own";
        source.Paragraphs[0].PlainText.Should().Be("left");
    }
}
