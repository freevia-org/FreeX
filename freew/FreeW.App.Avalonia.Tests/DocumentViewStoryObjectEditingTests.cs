using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewStoryObjectEditingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Editing_and_splitting_story_preserves_inline_payloads(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter();
            var paragraph = new Paragraph();
            var imageBytes = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
            paragraph.Runs.Add(new Run("Lead"));
            paragraph.Runs.Add(new Run(string.Empty) { Image = new InlineImage(imageBytes, 24, 24) { AltText = "Logo" } });
            paragraph.Runs.Add(Run.FromEmbeddedObject(EmbeddedObject.Create([1, 2, 3], "Acme.Package", widthPt: 32, heightPt: 24)));
            paragraph.Runs.Add(new Run("Tail"));
            story.Paragraphs.Add(paragraph);
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 8);
            view.InsertText("!");
            view.PlaceCaretInHeaderFooter(footer, 0, 2);
            view.InsertParagraphBreakForTest();

            story.Paragraphs.Should().HaveCount(2);
            story.Paragraphs.Select(p => p.PlainText).Should().Equal("Le", "adTail!");
            var runs = story.Paragraphs.SelectMany(p => p.Runs).ToArray();
            runs.Where(run => run.Image is not null).Should().ContainSingle().Which.Image!.Bytes.Should().Equal(imageBytes);
            runs.Where(run => run.EmbeddedObject is not null).Should().ContainSingle()
                .Which.EmbeddedObject!.ProgId.Should().Be("Acme.Package");
        });
        ran.Should().BeTrue();
    }
}
