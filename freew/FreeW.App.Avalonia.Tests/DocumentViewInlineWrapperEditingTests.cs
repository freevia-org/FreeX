using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewInlineWrapperEditingTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("customXml")]
    [InlineData("smartTag")]
    [InlineData("dir")]
    public async Task Editing_another_span_preserves_distinct_inline_wrappers_on_save(string kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, document) = CreateView(kind);
            var paragraph = (Paragraph)document.Blocks[0];
            var first = paragraph.Runs[1];
            var second = paragraph.Runs[2];
            view.SetSelectionRangePublic(0, 0, 0, 1);
            // The hyperlink command rebuilds the paragraph through the text-cell projection.
            view.InsertHyperlink("x", "https://example.test/");

            var wrapped = paragraph.Runs.Where(run =>
                run.InlineCustomXml is not null || run.SmartTag is not null || run.BidiScope is not null).ToArray();
            wrapped.Select(run => run.Text).Should().Equal("abc", "def");
            Wrapper(wrapped[0], kind).Should().BeSameAs(Wrapper(first, kind));
            Wrapper(wrapped[1], kind).Should().BeSameAs(Wrapper(second, kind));
            Wrapper(wrapped[0], kind).Should().NotBeSameAs(Wrapper(wrapped[1], kind));
            if (kind == "dir")
                wrapped.Select(run => run.BidiOriginalRtl).Should().Equal(false, false);

            AssertSavedWrappers(document, kind, "abc", "def");
            view.Undo();
            view.Redo();
            AssertSavedWrappers(document, kind, "abc", "def");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData("customXml")]
    [InlineData("smartTag")]
    [InlineData("dir")]
    public async Task Replacing_text_outside_wrappers_preserves_them(string kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, document) = CreateView(kind);
            view.SetSelectionRangePublic(0, 0, 0, 1);
            view.InsertText("ZZ");
            AssertSavedWrappers(document, kind, "abc", "def");
            view.Undo();
            AssertSavedWrappers(document, kind, "abc", "def");
            view.Redo();
            AssertSavedWrappers(document, kind, "abc", "def");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData("customXml")]
    [InlineData("smartTag")]
    [InlineData("dir")]
    public async Task Typing_inside_inherits_only_the_same_wrapper_and_edges_remain_plain(string kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, document) = CreateView(kind);
            view.SetSelectionRangePublic(0, 2, 0, 2);
            view.InsertText("X");
            AssertSavedWrappers(document, kind, "aXbc", "def");
            // The boundary between adjacent, equal-metadata wrappers is outside both.
            view.SetSelectionRangePublic(0, 5, 0, 5);
            view.InsertText("Y");
            AssertSavedWrappers(document, kind, "aXbc", "def");
            ((Paragraph)document.Blocks[0]).PlainText.Should().Be("zaXbcYdefq");
        });
        ran.Should().BeTrue();
    }

    private static (DocumentView View, TextDocument Document) CreateView(string kind)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("z"));
        foreach (var text in new[] { "abc", "def" })
        {
            var run = new Run(text);
            if (kind == "customXml") run.InlineCustomXml = new BlockCustomXml("item", "urn:test");
            if (kind == "smartTag") run.SmartTag = new InlineSmartTag("item", "urn:test");
            if (kind == "dir")
            {
                run.BidiScope = new InlineBidiScope(InlineBidiKind.Direction, "rtl");
                run.BidiOriginalRtl = false;
                run.Formatting = run.Formatting with { Rtl = true };
            }
            paragraph.Runs.Add(run);
        }
        paragraph.Runs.Add(new Run("q"));
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return (view, document);
    }

    private static object? Wrapper(Run run, string kind) => kind switch
    {
        "customXml" => run.InlineCustomXml,
        "smartTag" => run.SmartTag,
        _ => run.BidiScope,
    };

    private static void AssertSavedWrappers(TextDocument document, string kind, string first, string second)
    {
        using var output = new MemoryStream();
        DocxWriter.Write(document, output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        var xml = XDocument.Load(stream);
        var wrappers = xml.Descendants(W + kind).ToArray();
        wrappers.Should().HaveCount(2);
        string Text(XElement element) => string.Concat(element.Descendants(W + "t").Select(t => t.Value));
        Text(wrappers[0]).Should().Be(first);
        Text(wrappers[1]).Should().Be(second);
        if (kind == "dir")
            wrappers[0].Descendants(W + "rtl").Should().BeEmpty();
    }
}
