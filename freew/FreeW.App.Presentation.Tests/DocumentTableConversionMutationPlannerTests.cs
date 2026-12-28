using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentTableConversionMutationPlannerTests
{
    [Fact]
    public void Text_to_table_keeps_section_boundaries_in_the_body()
    {
        var document = new TextDocument();
        var end = new Paragraph("A;B")
        {
            SectionBreak = new Section(new PageSettings { WidthPt = 500 }, SectionBreakKind.Continuous)
        };
        document.Blocks.Add(end);
        document.Blocks.Add(new Paragraph("C;D"));

        var plan = DocumentTableConversionMutationPlanner.PlanTextToTable(document, [0, 1], ';');

        plan.Should().NotBeNull();
        plan!.Replacement.Should().HaveCount(3);
        var first = plan.Replacement[0].Should().BeOfType<Table>().Which;
        first.Rows[0].Cells.SelectMany(cell => cell.Paragraphs)
            .Should().OnlyContain(paragraph => paragraph.SectionBreak == null);
        var boundary = plan.Replacement[1].Should().BeOfType<Paragraph>().Which;
        boundary.PlainText.Should().BeEmpty();
        boundary.SectionBreak!.Page.WidthPt.Should().Be(500);
        boundary.SectionBreak.BreakKind.Should().Be(SectionBreakKind.Continuous);
        boundary.SectionBreak.Should().NotBeSameAs(end.SectionBreak);
        plan.Replacement[2].Should().BeOfType<Table>();
    }

    [Fact]
    public void Text_to_table_converts_contiguous_paragraphs()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("A;B"));
        document.Blocks.Add(new Paragraph("C"));

        var plan = DocumentTableConversionMutationPlanner.PlanTextToTable(document, [0, 1], ';');

        plan.Should().NotBeNull();
        plan!.StartIndex.Should().Be(0);
        plan.RemoveCount.Should().Be(2);
        var table = plan.Replacement.Should().ContainSingle().Which.Should().BeOfType<Table>().Which;
        table.Rows.Should().HaveCount(2);
        table.Rows[0].Cells.Select(cell => cell.PlainText).Should().Equal("A", "B");
        table.Rows[1].Cells.Select(cell => cell.PlainText).Should().Equal("C", "");
        table.Formatting.Borders.Should().BeTrue();
    }

    [Fact]
    public void Text_to_table_preserves_intervening_nonparagraph_blocks()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("A;B"));
        var existing = Table.Create(1, 1);
        document.Blocks.Add(existing);
        document.Blocks.Add(new Paragraph("C"));

        DocumentTableConversionMutationPlanner.PlanTextToTable(document, [0, 2], ';').Should().BeNull();
        document.Blocks[1].Should().BeSameAs(existing);
        document.Blocks.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    public void Text_to_table_rejects_noncontiguous_or_unordered_indices(int first, int last)
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("A"));
        document.Blocks.Add(new Paragraph("B"));
        document.Blocks.Add(new Paragraph("C"));

        DocumentTableConversionMutationPlanner.PlanTextToTable(document, [first, last], ',').Should().BeNull();
    }

    [Fact]
    public void Text_to_table_rejects_empty_invalid_and_nonparagraph_ranges()
    {
        var document = new TextDocument();
        document.Blocks.Add(Table.Create(1, 1));

        DocumentTableConversionMutationPlanner.PlanTextToTable(document, [], ',').Should().BeNull();
        DocumentTableConversionMutationPlanner.PlanTextToTable(document, [-1, 2], ',').Should().BeNull();
        DocumentTableConversionMutationPlanner.PlanTextToTable(document, [0], ',').Should().BeNull();
    }

    [Fact]
    public void Table_to_text_builds_one_delimited_paragraph_per_row()
    {
        var document = new TextDocument();
        var table = Table.Create(2, 2);
        table.Rows[0].Cells[0] = new TableCell("A");
        table.Rows[0].Cells[1] = new TableCell("B");
        table.Rows[1].Cells[0] = new TableCell("C");
        table.Rows[1].Cells[1] = new TableCell("D");
        document.Blocks.Add(table);

        var plan = DocumentTableConversionMutationPlanner.PlanTableToText(document, 0, ';');

        plan.Should().NotBeNull();
        plan!.StartIndex.Should().Be(0);
        plan.RemoveCount.Should().Be(1);
        plan.Replacement.Cast<Paragraph>().Select(paragraph => paragraph.PlainText)
            .Should().Equal("A;B", "C;D");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void Table_to_text_rejects_invalid_or_non_table_block(int blockIndex)
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("Body"));

        DocumentTableConversionMutationPlanner.PlanTableToText(document, blockIndex, ',').Should().BeNull();
    }
}
