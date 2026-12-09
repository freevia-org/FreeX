namespace FreeW.Core.Model.Tests;

public sealed class DocumentCompareApplicationContextTests
{
    [Theory]
    [InlineData("line-spacing")]
    [InlineData("run-formatting")]
    public void DifferentApplicationDefaultPolicyDeclinesNewTrailingRowAlignment(string policy)
    {
        var original = Document("A", "B"); var revised = Document("A");
        foreach (var document in new[] { original, revised })
        {
            document.UseWordApplicationDefaultLineSpacing = true;
            document.UseWordApplicationDefaultRunFormatting = true;
            // This models the reader's imported-default witness even when no root was authored.
            // The cell planner reads object presence; no raw XML or projection comparison is implied.
            document.Preserved.DocumentDefaults = new PreservedDocumentDefaults(null, null, null);
        }
        if (policy == "line-spacing") original.UseWordApplicationDefaultLineSpacing = false;
        else original.UseWordApplicationDefaultRunFormatting = false;
        original.DefaultRun.Should().Be(revised.DefaultRun);
        original.DefaultParagraph.Should().Be(revised.DefaultParagraph);
        original.Theme.Should().Be(revised.Theme);
        original.Preserved.DocumentDefaults.Should().NotBeNull(); revised.Preserved.DocumentDefaults.Should().NotBeNull();
        original.Preserved.DocumentDefaults!.HasSourceRoot.Should().BeFalse();
        revised.Preserved.DocumentDefaults!.HasSourceRoot.Should().BeFalse();
        if (policy == "line-spacing")
        {
            original.UseWordApplicationDefaultLineSpacing.Should().BeFalse(); revised.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
            original.UseWordApplicationDefaultRunFormatting.Should().Be(revised.UseWordApplicationDefaultRunFormatting);
        }
        else
        {
            original.UseWordApplicationDefaultRunFormatting.Should().BeFalse(); revised.UseWordApplicationDefaultRunFormatting.Should().BeTrue();
            original.UseWordApplicationDefaultLineSpacing.Should().Be(revised.UseWordApplicationDefaultLineSpacing);
        }
        var sourceTable = original.Blocks.OfType<Table>().Single(); var sourceRows = sourceTable.Rows.ToArray();
        var revisedTable = revised.Blocks.OfType<Table>().Single(); var revisedRow = revisedTable.Rows.Single();
        var compared = DocumentCompare.Compare(original, revised, "Review", "2026-01-01T00:00:00Z");
        original.Blocks.Should().ContainSingle().Which.Should().BeSameAs(sourceTable); sourceTable.Rows.Should().Equal(sourceRows);
        sourceRows.Select(Text).Should().Equal("A", "B"); revisedTable.Rows.Should().ContainSingle().Which.Should().BeSameAs(revisedRow);
        Text(revisedRow).Should().Be("A"); sourceRows.Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        var output = compared.Blocks.OfType<Table>().Single();
        output.Rows.Select(Text).Should().Equal(new[] { "A" },
            "equal raw formatting does not make different application-default contexts interchangeable for a retained deleted row");
        output.Rows.Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        TrackChanges.HasRevisions(compared).Should().BeFalse();
        compared.UseWordApplicationDefaultLineSpacing.Should().Be(revised.UseWordApplicationDefaultLineSpacing);
        compared.UseWordApplicationDefaultRunFormatting.Should().Be(revised.UseWordApplicationDefaultRunFormatting);
        if (policy == "line-spacing") original.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        else original.UseWordApplicationDefaultRunFormatting.Should().BeFalse();
    }

    private static TextDocument Document(params string[] values)
    {
        var document = new TextDocument(); var table = Table.Create(values.Length, 1); table.ColumnWidthsPt.Add(180);
        for (var index = 0; index < values.Length; index++) table.Rows[index].Cells[0] = new TableCell(values[index]);
        document.Blocks.Add(table); return document;
    }
    private static string Text(TableRow row) => row.Cells.Single().Paragraphs.Single().PlainText;
}
