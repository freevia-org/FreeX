using System.Text;

namespace FreeW.Core.IO.Tests;

public sealed class NativeThemeSavePreflightTests
{
    [Fact]
    public void RefusedNativeThemeGraphDoesNotTruncateAnExistingDestinationFile()
    {
        var document = InvalidGraph();
        var folder = Path.Combine(Path.GetTempPath(), "freew-theme-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "existing.docx"); byte[] original = [9, 8, 7, 6];
            File.WriteAllBytes(path, original);
            Action save = () => DocxWriter.Write(document, path);
            save.Should().Throw<InvalidDataException>().WithMessage("*theme*relationship*missing*");
            File.ReadAllBytes(path).Should().Equal(original);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void RefusedNativeThemeGraphDoesNotPublishDataBoundPlaceholderChangesOrStreamBytes()
    {
        var document = InvalidGraph(); document.Blocks.Clear();
        const string id = "{11111111-2222-3333-4444-555555555555}";
        var control = new ContentControl(ContentControlKind.PlainText)
        {
            WordMetadata = new ContentControlWordMetadata(ShowingPlaceholder: true,
                DataBinding: new ContentControlDataBinding(id, "/root/value", null)),
        };
        var paragraph = new Paragraph(); var run = new Run("edited") { Control = control };
        paragraph.Runs.Add(run); document.Blocks.Add(paragraph);
        document.Preserved.Parts.Add(new PreservedPart("/customXml/item1.xml", Bytes("<root><value>original</value></root>"),
            "application/xml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml"));
        document.Preserved.Parts.Add(new PreservedPart("/customXml/itemProps1.xml", Bytes(
            $"<ds:datastoreItem xmlns:ds=\"http://schemas.openxmlformats.org/officeDocument/2006/customXml\" ds:itemID=\"{id}\"/>"),
            "application/vnd.openxmlformats-officedocument.customXmlProperties+xml"));
        document.Preserved.Parts.Add(new PreservedPart("/customXml/_rels/item1.xml.rels", Bytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"props\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXmlProps\" Target=\"itemProps1.xml\"/></Relationships>")));
        var parts = document.Preserved.Parts.ToArray(); var payloads = parts.Select(part => part.Bytes.ToArray()).ToArray();
        using var output = new MemoryStream(); output.Write([9, 8, 7, 6]); output.Position = 0;
        Action save = () => DocxWriter.Write(document, output);

        save.Should().Throw<InvalidDataException>().WithMessage("*theme*relationship*missing*");

        output.ToArray().Should().Equal(9, 8, 7, 6);
        run.Control.Should().BeSameAs(control); control.WordMetadata!.ShowingPlaceholder.Should().BeTrue();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run); run.Text.Should().Be("edited");
        document.Preserved.Parts.Should().Equal(parts);
        for (var index = 0; index < parts.Length; index++) parts[index].Bytes.Should().Equal(payloads[index]);
    }

    private static TextDocument InvalidGraph()
    {
        var document = TextDocument.CreateEmpty();
        document.Theme = document.Theme with
        {
            // A well-formed part value in an incomplete graph must be refused before publishing any output.
            NativeResources = [new NativeThemeResource(new PreservedPart("/word/media/orphan.png", [1, 2, 3], "image/png"))],
        };
        return document;
    }

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
}
