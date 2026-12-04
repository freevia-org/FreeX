using System.Text.Json;

namespace FreeW.Core.Model.Tests;

/// <summary>
/// Generated TOC style mappings are local field policy, not navigation-outline metadata. These
/// controls preserve authored custom-outline selection without asserting its pending native scope.
/// </summary>
public sealed class GeneratedTocStyleScopeTests
{
    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("nested-cell")]
    public void RenamedMappedTitleRemainsBodyInTheGeneralOutlineButEntersTheToc(string location)
    {
        var d = new TextDocument();
        d.Styles["Title"] = new DocumentStyle { Id = "Title", Name = "Cover title", OutlineLevel = 9 };
        var title = new Paragraph("cover") { StyleId = "Title", Formatting = ParagraphFormatting.Default with { OutlineLevel = 9 } };
        Add(d, title, location); var before = Snapshot(d);

        DocumentOutline.OfIncludingTableCells(d).Should().BeEmpty();
        var entries = TableOfContents.Build(d).Skip(1).ToArray();
        entries.Should().ContainSingle(); entries[0].PlainText.Should().Be("cover\t1");
        entries[0].StyleId.Should().Be("TOC1");
        entries[0].Formatting.IndentLeftPt.Should().Be(TableOfContents.IndentPerLevelPt);
        entries[0].SpanningFieldOwner!.Instruction.Should().Be(TableOfContents.NativeFieldInstructionFor(d));
        entries[0].SpanningFieldOwner!.Instruction.Should().Contain("Cover title,1");
        ParagraphOutlineResolver.ResolveValue(title, d).Should().Be(9);
        Snapshot(d).Should().Be(before);
    }

    [Fact]
    public void MappedAndOutlineSourcesAreSelectedOnceInBodyAndTableOrder()
    {
        var d = new TextDocument();
        d.Styles["Custom"] = new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 1 };
        // Title has authored outline metadata as well as an explicit TOC mapping; one source,
        // one output entry at the mapped TOC level, without changing its general outline level.
        var title = new Paragraph("first") { StyleId = "Title", Formatting = ParagraphFormatting.Default with { OutlineLevel = 2 } };
        d.Blocks.Add(title);
        d.Blocks.Add(new Paragraph("unmapped body"));
        var table = Table.Create(1, 2);
        var folded = table.Rows[0].Cells[0].Paragraphs[0]; folded.StyleId = "Heading6"; folded.Runs.Add(new Run("second"));
        var cellTitle = table.Rows[0].Cells[1].Paragraphs[0]; cellTitle.StyleId = "Title"; cellTitle.Runs.Add(new Run("third"));
        d.Blocks.Add(table);
        d.Blocks.Add(new Paragraph("fourth") { StyleId = "Custom" });
        var before = Snapshot(d);

        var entries = TableOfContents.Build(d).Skip(1).ToArray();
        entries.Select(p => p.PlainText).Should().Equal("first\t1", "second\t1", "third\t1", "fourth\t1");
        entries.Select(p => p.StyleId).Should().Equal("TOC1", "TOC3", "TOC1", "TOC2");
        entries.Select(p => p.Formatting.IndentLeftPt).Should().Equal(18, 54, 18, 36);
        ParagraphOutlineResolver.ResolveLevel(title, d).Should().Be(3);
        entries.Select(p => p.SpanningFieldOwner).Distinct(ReferenceEqualityComparer.Instance).Should().ContainSingle();
        Snapshot(d).Should().Be(before);
    }

    [Fact]
    public void DeepBuiltInMappingUsesItsDeclaredLevelForBothCachedStyleAndIndent()
    {
        var d = new TextDocument();
        d.Styles["Heading6"] = new DocumentStyle { Id = "Heading6", Name = "Deep chapter", OutlineLevel = 5 };
        var source = new Paragraph("deep") { StyleId = "Heading6" }; d.Blocks.Add(source);
        TableOfContents.EnsureStyles(d); var before = Snapshot(d);

        var entry = TableOfContents.Build(d).Skip(1).Single();
        entry.SpanningFieldOwner!.Instruction.Should().Contain("Deep chapter,3");
        entry.StyleId.Should().Be("TOC3"); entry.Formatting.IndentLeftPt.Should().Be(3 * TableOfContents.IndentPerLevelPt);
        entry.Formatting.IndentLeftPt.Should().Be(d.Styles[entry.StyleId!].Paragraph.IndentLeftPt);
        ParagraphOutlineResolver.ResolveLevel(source, d).Should().Be(6);
        Snapshot(d).Should().Be(before);
    }

    [Fact]
    public void ExistingUnmappedCustomOutlineSelectionRemainsPendingNativeScopeAlignment()
    {
        var d = new TextDocument();
        d.Styles["Custom"] = new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 7 };
        d.Blocks.Add(new Paragraph("inherited") { StyleId = "Custom" });
        d.Blocks.Add(new Paragraph("explicit body") { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = 9 } });
        d.Blocks.Add(new Paragraph("direct first") { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = 0 } });
        var before = Snapshot(d);

        var entries = TableOfContents.Build(d).Skip(1).ToArray();
        entries.Select(p => p.PlainText).Should().Equal("inherited\t1", "direct first\t1");
        // No switch expansion is smuggled into this narrow style-mapping fix. Whether native refresh
        // selects these same custom/direct sources is an explicit separate Word-control requirement.
        entries.Select(p => p.SpanningFieldOwner!.Instruction).Should().OnlyContain(i => i == TableOfContents.NativeFieldInstructionFor(d));
        TableOfContents.NativeFieldInstructionFor(d).Should().NotContain("\\u").And.NotContain("\\o");
        Snapshot(d).Should().Be(before);
    }

    private static void Add(TextDocument d, Paragraph p, string location)
    {
        if (location == "body") { d.Blocks.Add(p); return; }
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
        if (location == "nested-cell")
        {
            var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs.Clear(); nested.Rows[0].Cells[0].Paragraphs.Add(p);
            cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0);
        }
        else { cell.Paragraphs.Clear(); cell.Paragraphs.Add(p); }
        d.Blocks.Add(outer);
    }

    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new { Blocks = d.Blocks.Cast<object>().ToArray(), d.Styles, d.DefaultParagraph, d.DefaultRun });
}
