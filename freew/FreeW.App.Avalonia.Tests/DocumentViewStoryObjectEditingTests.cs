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
    public async Task Picture_in_header_or_footer_is_tracked_and_undoable(bool footer)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter();
            story.Paragraphs.Add(new Paragraph("LeadTail"));
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.PlaceCaretInHeaderFooter(footer, 0, 4);
            var image = Picture();
            view.InsertInlineImage(image);
            var paragraph = story.Paragraphs[0];
            var index = paragraph.Runs.FindIndex(run => ReferenceEquals(run.Image, image));
            Assert.True(index >= 0);
            Assert.Equal("Lead", string.Concat(paragraph.Runs.Take(index).Select(run => run.Text)));
            Assert.Equal(RevisionKind.Inserted, paragraph.Runs[index].Revision);
            view.Undo();
            Assert.DoesNotContain(story.Paragraphs[0].Runs, run => run.Image is not null);
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            Assert.DoesNotContain(story.Paragraphs[0].Runs, run => run.Image is not null);
        }));
    }

    [Fact]
    public async Task Header_object_replaces_selection_as_tracked_edit()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter();
            story.Paragraphs.Add(new Paragraph("LeadTail"));
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetHeaderSelectionForTest(0, 1, 0, 4);
            var image = Picture();
            view.InsertInlineImage(image);
            var runs = story.Paragraphs[0].Runs;
            Assert.Contains(runs, run => run.Text == "ead" && run.Revision == RevisionKind.Deleted);
            Assert.Contains(runs, run => ReferenceEquals(run.Image, image) && run.Revision == RevisionKind.Inserted);
            view.Undo();
            Assert.Equal("LeadTail", story.Paragraphs[0].PlainText);
            Assert.DoesNotContain(story.Paragraphs[0].Runs, run => run.Image is not null);
            view.Redo();
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "ead" && run.Revision == RevisionKind.Deleted);
            Assert.Contains(story.Paragraphs[0].Runs, run => ReferenceEquals(run.Image, image));
        }));
    }

    private static InlineImage Picture() => new(Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="), 24, 24);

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
