using System.IO;
using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class GlyphPdfReadbackIntegrationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body")]
    [InlineData("header")]
    [InlineData("footer")]
    public Task PublicSaveAndImportPreserveOriginalCombiningText(string location) => Session.Dispatch(() =>
    {
        const string text = "e\u0301";
        var source = DocumentEmbeddedFontTests.Document();
        source.Blocks.Clear();
        var body = new Paragraph();
        source.Blocks.Add(body);
        if (location == "body")
            body.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting()));
        else
        {
            var table = Table.Create(1, 1);
            table.AutoFit = AutoFitMode.Fixed;
            table.PreferredWidthPt = 120;
            var paragraph = table.Rows[0].Cells[0].Paragraphs.Single();
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting()));
            var story = HeaderFooter.FromOrderedBlocks([table]);
            if (location == "header") source.Header = story;
            else source.Footer = story;
        }

        var document = DocumentEmbeddedFontTests.Reopen(source);
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.Measure(new Size(816, 1200));
        view.Arrange(new Rect(0, 0, 816, 1200));
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        output.Position = 0;
        var imported = PdfTextReader.Read(output);
        string.Concat(imported.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText))
            .Should().Be(text, "public PDF saving and reading must preserve the authored Unicode sequence");
    }, CancellationToken.None);
}
