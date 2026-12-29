using System.Xml.Linq;
using FreeW.Core.IO;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsDocumentAssociationTests
{
    [Fact]
    public void OpenDocumentTextAndTemplateAreRegisteredAsEditableAlternates()
    {
        var plist = XDocument.Load(Path.Combine(RepositoryRoot(), "freew",
            "FreeW.App.Avalonia", "Packaging", "macos", "Info.plist"));
        var root = plist.Root!.Element("dict")!;
        var documentTypes = ValueFor(root, "CFBundleDocumentTypes").Elements("dict");
        var openDocument = Assert.Single(documentTypes, type =>
            ValueFor(type, "CFBundleTypeName").Value == "OpenDocument Text");

        Assert.Equal("Editor", ValueFor(openDocument, "CFBundleTypeRole").Value);
        Assert.Equal("Alternate", ValueFor(openDocument, "LSHandlerRank").Value);
        Assert.Equal(new[]
        {
            "org.oasis-open.opendocument.text",
            "org.oasis-open.opendocument.text-template"
        }, ValueFor(openDocument, "LSItemContentTypes").Elements("string").Select(item => item.Value));

        var formats = DocumentFileAdapterCatalog.CreateDefaultAdapters()
            .SelectMany(adapter => adapter.Formats).ToArray();
        var text = Assert.Single(formats, format => format.Extension == ".odt");
        var template = Assert.Single(formats, format => format.Extension == ".ott");
        Assert.True(text.CanOpen && text.CanSave && !text.OpensAsTemplate);
        Assert.True(template.CanOpen && template.CanSave && template.OpensAsTemplate);
    }

    private static XElement ValueFor(XElement dictionary, string key) =>
        dictionary.Elements("key").Single(element => element.Value == key).ElementsAfterSelf().First();

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "FreeX.slnx")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate the FreeX repository root.");
    }
}
