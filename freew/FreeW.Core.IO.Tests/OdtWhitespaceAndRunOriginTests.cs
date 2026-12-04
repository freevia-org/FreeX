using System.IO.Compression;
using System.Text.Json;

namespace FreeW.Core.IO.Tests;

public sealed class OdtWhitespaceAndRunOriginTests
{
    public static IEnumerable<object[]> WhitespaceCases()
    {
        yield return ["\n    <text:span>alpha</text:span>\n  ", "alpha"];
        yield return ["<text:span>alpha </text:span><text:span> \n beta</text:span>", "alpha beta"];
        yield return ["<text:span>alpha</text:span><text:span>beta</text:span>", "alphabeta"];
        yield return ["<text:s text:c=\"2\"/>alpha<text:s text:c=\"3\"/>", "  alpha   "];
        yield return ["<text:s text:c=\"2\"/>alpha<text:tab/>beta<text:line-break/>gamma<text:s/>", "  alpha\tbeta\ngamma "];
        yield return [" \t\u00a0alpha\u00a0  beta\u00a0\n ", "\u00a0alpha\u00a0 beta\u00a0"];
        yield return ["<text:span>alpha</text:span> <text:a xlink:href=\"https://example.test/target\">beta</text:a>", "alpha beta"];
    }

    [Theory]
    [MemberData(nameof(WhitespaceCases))]
    public void LiteralWhitespaceCollapsesAcrossInlineNodesButExplicitControlsAndNbspSurvive(string content, string expected)
    {
        var bytes = Native("<text:p>" + content + "</text:p>"); var input = bytes.ToArray();
        var d = Load(bytes); d.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be(expected);
        var before = Snapshot(d); var again = Load(Save(d));
        again.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be(expected);
        Snapshot(d).Should().Be(before); bytes.Should().Equal(input);
    }

    [Fact]
    public void CollapsedSeparatorStaysAtItsFormattingBoundaryAndOutsideTheLink()
    {
        var d = Load(Native("<text:p>  <text:span text:style-name=\"Bold\">alpha </text:span> \n <text:a xlink:href=\"https://example.test/target\"><text:span text:style-name=\"Italic\"> beta</text:span></text:a>  </text:p>",
            automatic: TextStyle("Bold", "fo:font-weight=\"bold\"") + TextStyle("Italic", "fo:font-style=\"italic\"")));
        var p = d.Blocks.OfType<Paragraph>().Single(); p.PlainText.Should().Be("alpha beta");
        var alpha = p.Runs.Single(r => r.Text.Contains("alpha", StringComparison.Ordinal));
        alpha.Text.Should().Be("alpha "); alpha.Formatting.Bold.Should().BeTrue(); alpha.HyperlinkUrl.Should().BeNull();
        var beta = p.Runs.Single(r => r.Text.Contains("beta", StringComparison.Ordinal));
        beta.Text.Should().Be("beta"); beta.Formatting.Italic.Should().BeTrue(); beta.HyperlinkUrl.Should().Be("https://example.test/target");
    }

    [Fact]
    public void NestedCellAndNoteParagraphsHaveIndependentWhitespaceState()
    {
        const string body = """
            <text:p> alpha <text:note text:id="ftn47" text:note-class="footnote"><text:note-citation/><text:note-body>
              <text:p>  <text:span>note</text:span>  </text:p></text:note-body></text:note> beta </text:p>
            <table:table table:name="Outer"><table:table-row><table:table-cell>
              <table:table table:name="Inner"><table:table-row><table:table-cell>
                <text:p>  <text:span>nested</text:span>  </text:p>
              </table:table-cell></table:table-row></table:table><text:p>terminal</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        var d = Load(Native(body));
        var p = d.Blocks.OfType<Paragraph>().Single();
        string.Concat(p.Runs.Where(r => r.FootnoteId is null).Select(r => r.Text)).Should().Be("alpha  beta");
        d.Footnotes.Values.Single().Content.Single().PlainText.Should().Be("note");
        d.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single().NestedTables.Single()
            .Rows.Single().Cells.Single().Paragraphs.Single().PlainText.Should().Be("nested");
    }

    public static IEnumerable<object[]> ObjectBoundaryCases()
    {
        foreach (var kind in new[] { "image", "note" })
        {
            yield return [kind, "OBJECT beta ", " beta"];
            yield return [kind, " alpha OBJECT", "alpha "];
            yield return [kind, " alpha OBJECT beta ", "alpha  beta"];
            yield return [kind, " \nOBJECT\t ", ""];
        }
    }

    [Theory]
    [MemberData(nameof(ObjectBoundaryCases))]
    public void InlineObjectsKeepTheirOwnWhitespaceBoundariesWithoutImportingPayloadText(string kind, string content, string expected)
    {
        const string image = "<draw:frame svg:width=\"1pt\" svg:height=\"1pt\"><draw:image xlink:href=\"Pictures/pixel.png\"/></draw:frame>";
        const string note = "<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p> note payload </text:p></text:note-body></text:note>";
        var d = Load(Native("<text:p>" + content.Replace("OBJECT", kind == "image" ? image : note, StringComparison.Ordinal) + "</text:p>", picture: kind == "image"));
        for (var pass = 0; pass < 2; pass++)
        {
            var p = d.Blocks.OfType<Paragraph>().Single();
            string.Concat(p.Runs.Where(r => r.Image is null && r.FootnoteId is null).Select(r => r.Text)).Should().Be(expected);
            if (kind == "image") p.Runs.Count(r => r.Image is not null).Should().Be(1);
            else
            {
                p.Runs.Count(r => r.FootnoteId is not null).Should().Be(1);
                d.Footnotes.Values.Single().Content.Single().PlainText.Should().Be("note payload");
            }
            var before = Snapshot(d); var bytes = Save(d); Snapshot(d).Should().Be(before); d = Load(bytes);
        }
    }

    [Fact]
    public void WriterEncodesRealRunEdgeSpacesInsteadOfLosingThemDuringStandardsCompliantImport()
    {
        var d = new TextDocument(); var p = new Paragraph();
        p.Runs.Add(new Run(" alpha ", RunFormatting.Default with { Bold = true }));
        p.Runs.Add(new Run(" beta ", RunFormatting.Default with { Italic = true })); d.Blocks.Add(p);
        var original = d; var before = Snapshot(original);
        for (var pass = 0; pass < 2; pass++)
        {
            var bytes = Save(d); d = Load(bytes); d.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be(" alpha  beta ");
        }
        p.PlainText.Should().Be(" alpha  beta ");
        // The original graph is kept separately from the subsequently imported documents.
        Snapshot(original).Should().Be(before);
    }

    [Theory]
    [InlineData("default")]
    [InlineData("style")]
    public void InheritedFontsAndTogglesStayLiveWhileEqualDirectSpanValuesRemainAuthored(string origin)
    {
        const string inherited = "fo:font-family=\"Liberation Serif\" fo:font-size=\"12pt\" fo:font-weight=\"bold\" fo:font-style=\"italic\"";
        var common = origin == "style" ? ParagraphStyles(inherited) : ParagraphStyles("");
        var defaults = origin == "default" ? inherited : "fo:font-family=\"Calibri\" fo:font-size=\"11pt\"";
        var bytes = Native("<text:p text:style-name=\"Leaf\">INHERITED<text:s/><text:span text:style-name=\"Same\">SAME</text:span></text:p>",
            common, TextStyle("Same", inherited), defaults);
        var d = Load(bytes); var p = d.Blocks.OfType<Paragraph>().Single();
        var rawInherited = p.Runs.Single(r => r.Text == "INHERITED"); var rawSame = p.Runs.Single(r => r.Text == "SAME");
        rawInherited.Formatting.FontFamily.Should().BeNull(); rawInherited.Formatting.FontSizePt.Should().BeNull();
        rawInherited.Formatting.Bold.Should().BeFalse(); rawInherited.Formatting.Italic.Should().BeFalse();
        rawInherited.Formatting.ExplicitlyOff.Should().Be(RunToggleOverrides.None);
        rawSame.Formatting.FontFamily.Should().Be("Liberation Serif"); rawSame.Formatting.FontSizePt.Should().Be(12);
        rawSame.Formatting.Bold.Should().BeTrue(); rawSame.Formatting.Italic.Should().BeTrue();
        foreach (var run in new[] { rawInherited, rawSame })
        {
            var effective = RunStyleCascade.Resolve(d, p, run);
            effective.FontFamily.Should().Be("Liberation Serif"); effective.FontSizePt.Should().Be(12);
            effective.Bold.Should().BeTrue(); effective.Italic.Should().BeTrue();
        }
        var changed = RunFormatting.Default with { FontFamily = "Liberation Sans", FontSizePt = 20 };
        if (origin == "default") d.DefaultRun = changed; else d.Styles["Base"].Run = changed;
        var actualInherited = RunStyleCascade.Resolve(d, p, rawInherited); var actualSame = RunStyleCascade.Resolve(d, p, rawSame);
        actualInherited.FontFamily.Should().Be("Liberation Sans"); actualInherited.FontSizePt.Should().Be(20);
        actualInherited.Bold.Should().BeFalse(); actualInherited.Italic.Should().BeFalse();
        actualSame.FontFamily.Should().Be("Liberation Serif"); actualSame.FontSizePt.Should().Be(12);
        actualSame.Bold.Should().BeTrue(); actualSame.Italic.Should().BeTrue();
        var before = Snapshot(d); var again = Load(Save(d)); var readP = again.Blocks.OfType<Paragraph>().Single();
        var readInherited = readP.Runs.Single(r => r.Text == "INHERITED"); var readSame = readP.Runs.Single(r => r.Text == "SAME");
        readInherited.Formatting.FontFamily.Should().BeNull(); readInherited.Formatting.FontSizePt.Should().BeNull();
        RunStyleCascade.Resolve(again, readP, readInherited).FontFamily.Should().Be("Liberation Sans");
        readSame.Formatting.FontFamily.Should().Be("Liberation Serif"); readSame.Formatting.FontSizePt.Should().Be(12);
        Snapshot(d).Should().Be(before);
    }

    [Theory]
    [InlineData("bold", "fo:font-weight", "bold", "normal")]
    [InlineData("italic", "fo:font-style", "italic", "normal")]
    [InlineData("underline", "style:text-underline-style", "solid", "none")]
    [InlineData("strike", "style:text-line-through-style", "solid", "none")]
    public void NestedSpanOffAndPositiveOverridesSurviveLocalInheritanceAndReadback(string field, string attribute, string on, string off)
    {
        var common = ParagraphStyles(attribute + "=\"" + on + "\"");
        var automatic = TextStyle("Outer", attribute + "=\"" + on + "\" fo:font-size=\"15pt\"")
            + TextStyle("Off", attribute + "=\"" + off + "\"") + TextStyle("On", attribute + "=\"" + on + "\"");
        var d = Load(Native("<text:p text:style-name=\"Leaf\"><text:span text:style-name=\"Outer\">OUTER<text:span text:style-name=\"Off\">OFF<text:span text:style-name=\"On\">ON</text:span></text:span></text:span></text:p>", common, automatic));
        for (var pass = 0; pass < 2; pass++)
        {
            var p = d.Blocks.OfType<Paragraph>().Single(); var negative = p.Runs.Single(r => r.Text == "OFF"); var positive = p.Runs.Single(r => r.Text == "ON");
            (negative.Formatting.ExplicitlyOff & Flag(field)).Should().Be(Flag(field)); Value(negative.Formatting, field).Should().BeFalse();
            Value(RunStyleCascade.Resolve(d, p, negative), field).Should().BeFalse();
            (positive.Formatting.ExplicitlyOff & Flag(field)).Should().Be(RunToggleOverrides.None); Value(positive.Formatting, field).Should().BeTrue();
            foreach (var run in p.Runs) { run.Formatting.FontSizePt.Should().Be(15); run.Formatting.ComplexScriptFontSizePt.Should().BeNull(); }
            var before = Snapshot(d); var bytes = Save(d); Snapshot(d).Should().Be(before); d = Load(bytes);
        }
    }

    private static RunToggleOverrides Flag(string field) => field switch
    { "bold" => RunToggleOverrides.Bold, "italic" => RunToggleOverrides.Italic, "underline" => RunToggleOverrides.Underline, "strike" => RunToggleOverrides.Strikethrough, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static bool Value(RunFormatting f, string field) => field switch
    { "bold" => f.Bold, "italic" => f.Italic, "underline" => f.Underline, "strike" => f.Strikethrough, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static string ParagraphStyles(string run) => "<style:style style:name=\"Base\" style:display-name=\"Base\" style:family=\"paragraph\"><style:text-properties " + run + "/></style:style>"
        + "<style:style style:name=\"Leaf\" style:display-name=\"Leaf\" style:family=\"paragraph\" style:parent-style-name=\"Base\"/>";
    private static string TextStyle(string id, string properties) => "<style:style style:name=\"" + id + "\" style:family=\"text\"><style:text-properties " + properties + "/></style:style>";
    private static TextDocument Load(byte[] b) { using var s = new MemoryStream(b); return new OdtFileAdapter().Load(s); }
    private static byte[] Save(TextDocument d) { using var s = new MemoryStream(); new OdtFileAdapter().Save(d, s); return s.ToArray(); }
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultRun, d.DefaultParagraph, d.Styles });
    private static byte[] Native(string body, string common = "", string automatic = "", string defaults = "", bool picture = false)
    {
        const string declarations = "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" office:version=\"1.3\"";
        using var buffer = new MemoryStream(); using (var z = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(z, "mimetype", "application/vnd.oasis.opendocument.text");
            if (picture)
            {
                using var image = z.CreateEntry("Pictures/pixel.png", CompressionLevel.NoCompression).Open();
                image.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));
            }
            Put(z, "content.xml", $"<office:document-content {declarations}><office:automatic-styles>{automatic}</office:automatic-styles><office:body><office:text>{body}</office:text></office:body></office:document-content>");
            Put(z, "styles.xml", $"<office:document-styles {declarations}><office:styles><style:default-style style:family=\"paragraph\"><style:text-properties {defaults}/></style:default-style>{common}</office:styles></office:document-styles>");
            Put(z, "META-INF/manifest.xml", """
                <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.3">
                  <manifest:file-entry manifest:full-path="/" manifest:media-type="application/vnd.oasis.opendocument.text" manifest:version="1.3"/>
                  <manifest:file-entry manifest:full-path="styles.xml" manifest:media-type="text/xml"/>
                  <manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/>
                </manifest:manifest>
                """.Replace("</manifest:manifest>", (picture ? "<manifest:file-entry manifest:full-path=\"Pictures/pixel.png\" manifest:media-type=\"image/png\"/>" : "") + "</manifest:manifest>", StringComparison.Ordinal));
        }
        return buffer.ToArray();
    }
    private static void Put(ZipArchive z, string name, string text) { using var s = z.CreateEntry(name, CompressionLevel.NoCompression).Open(); using var w = new StreamWriter(s); w.Write(text); }
}
