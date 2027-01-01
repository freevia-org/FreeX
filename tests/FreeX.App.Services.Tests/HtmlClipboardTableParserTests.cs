using FluentAssertions;

namespace FreeX.App.Services.Tests;

public sealed class HtmlClipboardTableParserTests
{
    [Fact]
    public void Parse_UsesTheMarkedFragmentAndFirstTableWithinIt()
    {
        const string html = """
            <table><tr><td>Outside</td></tr></table>
            <!--StartFragment-->
            <section><table><tr><th>Inside</th><td>First</td></tr></table></section>
            <table><tr><td>Second</td></tr></table>
            <!--EndFragment-->
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows!.Should().ContainSingle();
        rows[0].Should().Equal("Inside", "First");
    }

    [Fact]
    public void Parse_WithoutFragmentMarkersFallsBackToTheWholePayload()
    {
        var rows = HtmlClipboardTableParser.Parse("<table><tr><td>Whole payload</td></tr></table>");

        rows.Should().NotBeNull();
        rows![0].Should().Equal("Whole payload");
    }

    [Fact]
    public void Parse_PreservesRowAndColumnSpans()
    {
        const string html = """
            <table>
              <tr><td rowspan="2">A</td><td colspan='2'>Header</td></tr>
              <tr><td>B</td><td>C</td></tr>
            </table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows!.Should().HaveCount(2);
        rows[0].Should().Equal("A", "Header", "Header");
        rows[1].Should().Equal(string.Empty, "B", "C");
    }

    [Fact]
    public void Parse_PreservesRowsEntirelyCoveredByRowspans()
    {
        const string html = """
            <table><tr><td rowspan="3" colspan="2">Header</td></tr>
            <tr></tr><tr></tr><tr><td>A</td><td>B</td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows!.Should().HaveCount(4);
        rows[0].Should().Equal("Header", "Header");
        rows[1].Should().Equal(string.Empty, string.Empty);
        rows[2].Should().Equal(string.Empty, string.Empty);
        rows[3].Should().Equal("A", "B");
    }

    [Fact]
    public void Parse_PreservesEmptyRowsBetweenPopulatedRows()
    {
        var rows = HtmlClipboardTableParser.Parse(
            "<table><tr><td>A</td></tr><tr></tr><tr><td>B</td></tr></table>");

        rows.Should().NotBeNull();
        rows!.Should().HaveCount(3);
        rows[1].Should().BeEmpty();
        rows[2].Should().Equal("B");
    }

    [Fact]
    public void Parse_DecodesEntitiesWhilePreservingInnerWhitespaceAndBreaks()
    {
        const string html = """
            <table><tr><td>  <strong>A &amp; <em>B</em></strong><br> C&nbsp;D  </td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows![0].Should().Equal("A & B\n C\u00a0D");
    }

    [Fact]
    public void Parse_PreservesBlockLinesWithinTheSameCell()
    {
        const string html = """
            <table><tr><td><div>First <b>line</b></div>
              <div>Second<br>third</div></td><td>Other</td></tr>
              <tr><td><p>One</p><p>Two &amp; three</p></td><td>Next</td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows!.Should().HaveCount(2);
        rows[0].Should().Equal("First line\nSecond\nthird", "Other");
        rows[1].Should().Equal("One\nTwo & three", "Next");
    }

    [Theory]
    [InlineData("<div>One<br></div><div>Two</div>", "One\nTwo")]
    [InlineData("Before<div>Middle</div>After", "Before\nMiddle\nAfter")]
    [InlineData("<div><span>Single</span></div>", "Single")]
    public void Parse_BlockBoundariesDoNotAddTrailingOrDuplicateBreaks(string content, string expected)
    {
        var rows = HtmlClipboardTableParser.Parse($"<table><tr><td>{content}</td></tr></table>");

        rows![0].Should().Equal(expected);
    }

    [Fact]
    public void Parse_HonorsNestedTableAndCellTags()
    {
        const string html = """
            <table><tr><td>Outer<table><tr><td>Inner</td></tr></table>End</td><td>Tail</td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows!.Should().ContainSingle();
        rows[0].Should().Equal("OuterInnerEnd", "Tail");
    }

    [Fact]
    public void Parse_PreservesImageAltTextInsteadOfDroppingIt()
    {
        const string html = """
            <table><tr><td>Before <img src="thumb.png" alt="Widget &amp; Gear"> after</td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows![0].Should().Equal("Before Widget & Gear after");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<div>No table</div>")]
    [InlineData("<table")]
    [InlineData("<table><tr><td")]
    public void Parse_MalformedOrTablelessInputReturnsNull(string? html)
    {
        HtmlClipboardTableParser.Parse(html).Should().BeNull();
    }

    [Fact]
    public void Parse_MalformedSpansFallBackToSingleCells()
    {
        const string html = """
            <table><tr><td colspan="bogus">A</td><td rowspan="0">B</td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows![0].Should().Equal("A", "B");
    }

    [Fact]
    public void Parse_PreservesTheMsoTextFormatEscape()
    {
        const string html = """
            <table><tr><td style="mso-number-format:'\@'">00501</td></tr></table>
            """;

        var rows = HtmlClipboardTableParser.Parse(html);

        rows.Should().NotBeNull();
        rows![0].Should().Equal("'00501");
    }
}
