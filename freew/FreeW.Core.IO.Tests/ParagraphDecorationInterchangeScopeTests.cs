using System.Text;
using System.Text.Json;
using AngleSharp.Html.Parser;

namespace FreeW.Core.IO.Tests;

public sealed class ParagraphDecorationInterchangeScopeTests
{
    [Fact]
    public void HtmlCellBlockSeparatorsDoNotBecomeParagraphsButNbspAndInlineSpacesRemain()
    {
        const string html = "<html><body><table><tr><td>\n\t<p>OUTER</p>\n"
            + "<table><tr><td>\n<p>DEEP</p>\n</td></tr></table>\n</td>"
            + "<td>&nbsp;</td><td>A <b>B</b> C</td></tr></table></body></html>";
        var document = HtmlFileAdapter.LoadHtml(html, static _ => null);
        var cells = document.Blocks.OfType<Table>().Single().Rows.Single().Cells;
        cells[0].Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be("OUTER");
        cells[0].NestedTables.Should().ContainSingle().Which.Rows.Single().Cells.Single()
            .Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be("DEEP");
        cells[1].Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be("\u00A0");
        cells[2].Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be("A B C");
    }

    [Theory]
    [InlineData("rtf")]
    [InlineData("html")]
    public void ListAndNestedCellParagraphsRetainEffectiveDecorationAndDeepRunResources(string format)
    {
        var document = new TextDocument
        {
            DefaultParagraph = new ParagraphFormatting
            { Shading = new() { Background = WordParagraphColor.FromTheme(new("accent1", "010203")) } },
        };
        document.Theme = document.Theme with
        { ColorScheme = document.Theme.ColorScheme with { Accent1 = "116699", Accent3 = "778899" } };
        document.Blocks.Add(new Paragraph("LIST")
        { Formatting = new ParagraphFormatting { ListKind = ListKind.Bullet } });
        var deepCell = new TableCell("DEEP");
        var deep = deepCell.Paragraphs.Single();
        deep.Formatting = new ParagraphFormatting
        { BorderDefinition = ParagraphBorder.FromNative(new(Bottom: new()
            { StyleToken = "double", WidthPt = 1.25, Color = WordParagraphColor.FromTheme(new("accent3", "070809")) })) };
        deep.Runs.Single().Formatting = RunFormatting.Default with { ColorHex = "#A1B2C3", HighlightColorHex = "#D4E5F6" };
        var nested = new Table(); nested.Rows.Add(new TableRow { Cells = { deepCell } });
        var outerCell = new TableCell("OUTER"); outerCell.NestedTables.Add(nested);
        var outer = new Table(); outer.Rows.Add(new TableRow { Cells = { outerCell } }); document.Blocks.Add(outer);
        var before = Snapshot(document);

        using var stream = new MemoryStream();
        if (format == "rtf") RtfWriter.Write(document, stream);
        else new HtmlFileAdapter().Save(document, stream);
        var text = (format == "rtf" ? Encoding.ASCII : Encoding.UTF8).GetString(stream.ToArray());
        if (format == "rtf")
        {
            // These resources occur only in the deepest cell, beyond the old shallow colour walk.
            text.Should().Contain(@"\red161\green178\blue195;").And.Contain(@"\red212\green229\blue246;");
            text.Should().Contain(@"\red119\green136\blue153;");
        }
        else
        {
            var dom = new HtmlParser().ParseDocument(text);
            dom.QuerySelector("li")!.GetAttribute("style").Should().Contain("background-color: #116699");
            dom.QuerySelectorAll("td p").Single(p => p.TextContent == "DEEP").GetAttribute("style")
                .Should().Contain("border-bottom:").And.Contain("#778899");
        }
        stream.Position = 0;
        var readback = format == "rtf" ? RtfReader.Read(stream) : new HtmlFileAdapter().Load(stream);
        readback.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "LIST").Formatting.Shading!.Background!.ColorHex.Should().Be("#116699");
        var readOuter = readback.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single();
        readOuter.Paragraphs.Single().Formatting.Shading!.Background!.ColorHex.Should().Be("#116699");
        var actual = readOuter.NestedTables.Single().Rows.Single().Cells.Single().Paragraphs.Single();
        actual.PlainText.Should().Be("DEEP");
        actual.Formatting.Shading!.Background!.ColorHex.Should().Be("#116699");
        actual.Formatting.BorderDefinition!.Edges.Bottom!.Color!.ColorHex.Should().Be("#778899");
        actual.Runs.Single().Formatting.ColorHex.Should().Be("#A1B2C3");
        actual.Runs.Single().Formatting.HighlightColorHex.Should().Be("#D4E5F6");
        Snapshot(document).Should().Be(before);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { document.DefaultParagraph, document.Theme, Blocks = document.Blocks.Cast<object>().ToArray() });
}
