using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using FreeW.App.Presentation.QuickParts;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartSimpleFieldVersionTests
{
    [Theory]
    [InlineData(RunFieldKind.PageNumber, "PAGE")]
    [InlineData(RunFieldKind.Date, "DATE")]
    [InlineData(RunFieldKind.Time, "TIME")]
    [InlineData(RunFieldKind.FileName, "FILENAME")]
    [InlineData(RunFieldKind.Author, "AUTHOR")]
    [InlineData(RunFieldKind.NumPages, "NUMPAGES")]
    [InlineData(RunFieldKind.Title, "TITLE")]
    [InlineData(RunFieldKind.Subject, "SUBJECT")]
    [InlineData(RunFieldKind.Keywords, "KEYWORDS")]
    [InlineData(RunFieldKind.DocComments, "COMMENTS")]
    public void EveryKnownSimpleFieldUsesTypedVersionTwoAndKeepsItsAuthoredCacheThroughFreshStorageAndDocx(
        RunFieldKind kind, string instruction)
    {
        using var temp = new TestTemporaryDirectory("freew-field-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var cache = "AUTHORED_" + instruction + "_CACHE"; var document = Source(kind, cache);
        var paragraph = (Paragraph)document.Blocks[0]; var field = paragraph.Runs[0];
        var captured = QuickPartRichCapture.Capture(document, [new(paragraph, 0, cache.Length, false)]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured); captured.Content!.ExportData().Version.Should().Be(2);
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Field", captured.Content!)).Should().BeTrue();
        using (var json = JsonDocument.Parse(File.ReadAllText(path)))
        {
            json.RootElement[0].GetProperty("RichContent").GetProperty("Data").GetProperty("Version").GetInt32().Should().Be(2);
            json.RootElement[0].GetProperty("RichContent").GetProperty("Kind").GetString().Should().NotBe("LiteralParagraphFragment");
        }
        field.Text = "CHANGED"; field.FieldKind = RunFieldKind.None;
        var stored = QuickPartLibrary.LoadFromPath(path).Get("Field")!.RichContent!;
        var materialized = stored.Materialize().Document; var actual = ((Paragraph)materialized.Blocks[0]).Runs.Single();
        actual.Text.Should().Be(cache); actual.FieldKind.Should().Be(kind); actual.FieldLocked.Should().BeTrue();
        actual.FieldCodeVisible.Should().BeTrue(); actual.StyleId.Should().Be("Field");
        actual.Formatting.Italic.Should().BeTrue(); actual.ComplexField.Should().BeNull();
        using var bytes = new MemoryStream(); DocxWriter.Write(materialized, bytes);
        var w = (XNamespace)"http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using (var zip = new ZipArchive(new MemoryStream(bytes.ToArray()), ZipArchiveMode.Read))
        {
            using var xml = zip.GetEntry("word/document.xml")!.Open();
            var native = XDocument.Load(xml).Descendants(w + "fldSimple").Should().ContainSingle().Which;
            native.Attribute(w + "instr")!.Value.Trim().Should().Be(instruction);
            native.Attribute(w + "fldLock")!.Value.Should().Be("1");
            string.Concat(native.Descendants(w + "t").Select(t => t.Value)).Should().Be(cache);
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); var freshParagraph = (Paragraph)fresh.Blocks[0];
        var freshField = freshParagraph.Runs.Single(); freshField.Text.Should().Be(cache); freshField.FieldKind.Should().Be(kind);
        freshField.FieldLocked.Should().BeTrue(); freshField.StyleId.Should().Be("Field"); freshField.Formatting.Italic.Should().BeTrue();
        RunStyleCascade.Resolve(fresh, freshParagraph, freshField).Underline.Should().BeTrue();
        // CodeVisible is captured presentation state, not an asserted native DOCX persistence contract.
    }

    [Fact]
    public void FutureAtomicProfileRemainsOpaqueThroughUnrelatedWrites()
    {
        using var temp = new TestTemporaryDirectory("freew-field-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var document = Source(RunFieldKind.Date, "CACHE"); var p = (Paragraph)document.Blocks[0];
        var capture = QuickPartRichCapture.Capture(document, [new(p, 0, 5, false)]);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured); var content = capture.Content!;
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Future", content)).Should().BeTrue();
        var array = JsonNode.Parse(File.ReadAllText(path))!.AsArray(); array[0]!["RichContent"]!["Data"]!["Version"] = 999;
        array[0]!["FutureMetadata"] = "preserve"; var before = array[0]!.DeepClone(); File.WriteAllText(path, array.ToJsonString());
        library = QuickPartLibrary.LoadFromPath(path); library.Get("Future").Should().BeNull(); library.Entries.Single().CanInsert.Should().BeFalse();
        library.TrySave(new QuickPart("Plain", ["TEXT"])).Should().BeTrue(); library.TryRemove("Plain").Should().BeTrue();
        JsonNode.DeepEquals(before, JsonNode.Parse(File.ReadAllText(path))!.AsArray().Single()).Should().BeTrue();
    }

    [Fact]
    public void VersionOneCannotSmuggleEvenANullAtomicDescriptorIntoTheLiteralContract()
    {
        using var temp = new TestTemporaryDirectory("freew-field-profile-"); var path = Path.Combine(temp.Path, "quickparts.json");
        var document = Source(RunFieldKind.None, "LITERAL"); var p = (Paragraph)document.Blocks[0];
        var capture = QuickPartRichCapture.Capture(document, [new(p, 0, 7, false)]); capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var library = QuickPartLibrary.LoadFromPath(path); library.TrySaveEntry(QuickPart.FromRichContent("Literal", capture.Content!)).Should().BeTrue();
        var data = JsonNode.Parse(File.ReadAllText(path))!.AsArray(); data[0]!["RichContent"]!["Data"]!["Paragraphs"]![0]!["Runs"]![0]!["SimpleField"] = null;
        File.WriteAllText(path, data.ToJsonString()); var reopened = QuickPartLibrary.LoadFromPath(path);
        reopened.Get("Literal").Should().BeNull(); reopened.Entries.Single().CanInsert.Should().BeFalse();
    }
    private static TextDocument Source(RunFieldKind kind, string text)
    {
        var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Styles.Clear();
        d.Styles["Field"] = new DocumentStyle { Id = "Field", Name = "Field", Type = StyleType.Character, Run = new() { Underline = true } };
        d.Blocks.Add(new Paragraph { Runs = { new(text, new() { Italic = true })
            { StyleId = "Field", FieldKind = kind, FieldLocked = kind != RunFieldKind.None, FieldCodeVisible = kind != RunFieldKind.None } } });
        return d;
    }
}
