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
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Header_footer_paragraph_formatting_tracks_previous_values(bool footer, bool omitFormatting)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.DoNotTrackFormatting = omitFormatting;
            var story = new HeaderFooter("alpha");
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var original = story.Paragraphs[0].Formatting;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 2);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetAlignment(TextAlignment.Center);
            Assert.Equal(TextAlignment.Center, story.Paragraphs[0].Formatting.Alignment);
            Assert.Equal(!omitFormatting, story.Paragraphs[0].ParagraphFormatRevision is not null);
            view.Undo();
            Assert.Equal(original, story.Paragraphs[0].Formatting);
            view.Redo();
            if (!omitFormatting)
            {
                view.SetProtection(ProtectionMode.None);
                view.RejectAllRevisions();
                Assert.Equal(original, story.Paragraphs[0].Formatting);
            }
        }));
    }

    [Fact]
    public async Task Header_character_formatting_records_revision_under_protection()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("alpha");
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetHeaderSelectionForTest(0, 1, 0, 4);
            view.ToggleBold();
            var run = Assert.Single(story.Paragraphs[0].Runs, r => r.Text == "lph");
            Assert.True(run.Formatting.Bold);
            Assert.NotNull(run.FormatRevision);
            view.Undo();
            Assert.All(story.Paragraphs[0].Runs, r => Assert.False(r.Formatting.Bold));
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            Assert.All(story.Paragraphs[0].Runs, r => Assert.False(r.Formatting.Bold));
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Text_box_paragraph_formatting_respects_revision_policy(bool tracked, bool omitFormatting)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.DoNotTrackFormatting = omitFormatting;
            doc.Blocks.Clear();
            var body = new Paragraph("body");
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph("alpha"));
            shape.TextParagraphs.Add(new Paragraph("beta"));
            var original = shape.TextParagraphs.Select(p => p.Formatting).ToArray();
            body.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            if (tracked) view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetShapeParagraphSelectionForTest(0, 1, 1, 2);
            view.SetAlignment(TextAlignment.Center);
            Assert.All(shape.TextParagraphs, p =>
            {
                Assert.Equal(TextAlignment.Center, p.Formatting.Alignment);
                Assert.Equal(tracked && !omitFormatting, p.ParagraphFormatRevision is not null);
            });
            view.Undo();
            Assert.Equal(original, shape.TextParagraphs.Select(p => p.Formatting));
            view.Redo();
            if (tracked && !omitFormatting)
            {
                view.SetProtection(ProtectionMode.None);
                view.RejectAllRevisions();
                Assert.Equal(original, shape.TextParagraphs.Select(p => p.Formatting));
            }
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Text_box_character_formatting_respects_revision_policy(bool tracked, bool omitFormatting)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.DoNotTrackFormatting = omitFormatting;
            doc.Blocks.Clear();
            var body = new Paragraph("body");
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph("alpha"));
            body.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            if (tracked) view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetShapeParagraphSelectionForTest(0, 1, 0, 4);
            view.ToggleBold();
            var run = Assert.Single(shape.TextParagraphs[0].Runs, r => r.Text == "lph");
            Assert.True(run.Formatting.Bold);
            Assert.Equal(tracked && !omitFormatting, run.FormatRevision is not null);
            view.Undo();
            Assert.All(shape.TextParagraphs[0].Runs, r => Assert.False(r.Formatting.Bold));
            view.Redo();
            if (tracked && !omitFormatting)
            {
                view.SetProtection(ProtectionMode.None);
                view.RejectAllRevisions();
                Assert.All(shape.TextParagraphs[0].Runs, r => Assert.False(r.Formatting.Bold));
            }
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Text_box_paragraph_break_tracks_the_new_mark(bool accept)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph("body");
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph("alpha"));
            body.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetShapeParagraphSelectionForTest(0, 2, 0, 2);
            view.InsertShapeTextParagraphBreak();
            Assert.Equal(new[] { "al", "pha" }, shape.TextParagraphs.Select(p => p.PlainText));
            Assert.Equal(RevisionKind.Inserted, shape.TextParagraphs[0].MarkRevision);
            Assert.Equal(RevisionKind.None, shape.TextParagraphs[1].MarkRevision);
            view.Undo();
            Assert.Equal("alpha", Assert.Single(shape.TextParagraphs).PlainText);
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            if (accept) view.AcceptAllRevisions();
            else view.RejectAllRevisions();
            Assert.Equal(accept ? new[] { "al", "pha" } : new[] { "alpha" }, shape.TextParagraphs.Select(p => p.PlainText));
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_text_box_selection_can_be_replaced_or_deleted(bool backward, bool delete)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph("body");
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            foreach (var text in new[] { "alpha", "beta", "gamma" }) shape.TextParagraphs.Add(new Paragraph(text));
            body.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (backward) view.SetShapeParagraphSelectionForTest(2, 2, 0, 1);
            else view.SetShapeParagraphSelectionForTest(0, 1, 2, 2);
            if (delete) view.Backspace();
            else view.InsertText("X");
            Assert.Equal(RevisionKind.Deleted, shape.TextParagraphs[0].MarkRevision);
            Assert.Equal(RevisionKind.Deleted, shape.TextParagraphs[1].MarkRevision);
            Assert.Contains(shape.TextParagraphs[1].Runs, r => r.Text == "beta" && r.Revision == RevisionKind.Deleted);
            Assert.Equal(!delete, shape.TextParagraphs.SelectMany(p => p.Runs)
                .Any(r => r.Text == "X" && r.Revision == RevisionKind.Inserted));
            view.Undo();
            Assert.Equal(new[] { "alpha", "beta", "gamma" }, shape.TextParagraphs.Select(p => p.PlainText));
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            Assert.Equal(new[] { "alpha", "beta", "gamma" }, shape.TextParagraphs.Select(p => p.PlainText));
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Typing_in_text_box_marks_only_inserted_text(bool tracked)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph("body");
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph("alpha"));
            body.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            if (tracked) view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetShapeParagraphSelectionForTest(0, 2, 0, 2);
            view.InsertText("X");
            Assert.Equal("alXpha", shape.TextParagraphs[0].PlainText);
            if (tracked)
                Assert.Contains(shape.TextParagraphs[0].Runs, r => r.Text == "X" && r.Revision == RevisionKind.Inserted);
            else
                Assert.All(shape.TextParagraphs[0].Runs, r => Assert.Equal(RevisionKind.None, r.Revision));
            view.Undo();
            Assert.Equal("alpha", shape.TextParagraphs[0].PlainText);
            view.Redo();
            Assert.Equal("alXpha", shape.TextParagraphs[0].PlainText);
            if (tracked)
            {
                view.SetProtection(ProtectionMode.None);
                view.RejectAllRevisions();
                Assert.Equal("alpha", shape.TextParagraphs[0].PlainText);
            }
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_header_delete_reviews_directed_multiline_selection(bool backward)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("alpha");
            story.Paragraphs.Add(new Paragraph("beta"));
            story.Paragraphs.Add(new Paragraph("gamma"));
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.SetHeaderSelectionForTest(2, 2, 0, 1);
            if (backward) view.BackspaceForTest();
            else view.DeleteForwardForTest();
            Assert.Equal(RevisionKind.Deleted, story.Paragraphs[0].MarkRevision);
            Assert.Contains(story.Paragraphs[1].Runs, run => run.Revision == RevisionKind.Deleted);
            view.Undo();
            Assert.Equal(RevisionKind.None, story.Paragraphs[0].MarkRevision);
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            Assert.Equal(new[] { "alpha", "beta", "gamma" }, story.Paragraphs.Select(p => p.PlainText));
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_header_delete_reviews_graphemes_and_paragraph_boundaries(bool backward, bool boundary)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("a\u0301b");
            story.Paragraphs.Add(new Paragraph("next"));
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (boundary) view.PlaceCaretInHeaderFooter(false, backward ? 1 : 0, backward ? 0 : 3);
            else view.PlaceCaretInHeaderFooter(false, 0, backward ? 2 : 0);
            if (backward) view.BackspaceForTest();
            else view.DeleteForwardForTest();
            if (boundary) Assert.Equal(RevisionKind.Deleted, story.Paragraphs[0].MarkRevision);
            else Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "a\u0301" && run.Revision == RevisionKind.Deleted);
            view.Undo();
            Assert.Equal(RevisionKind.None, story.Paragraphs[0].MarkRevision);
            Assert.DoesNotContain(story.Paragraphs[0].Runs, run => run.Revision == RevisionKind.Deleted);
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            view.AcceptAllRevisions();
            Assert.Equal(boundary ? new[] { "a\u0301bnext" } : new[] { "b", "next" },
                story.Paragraphs.Select(p => p.PlainText));
        }));
    }

    [Fact]
    public async Task Tracked_header_delete_keeps_atomic_picture_until_accepted()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter();
            story.Paragraphs.Add(new Paragraph());
            var image = Picture();
            story.Paragraphs[0].Runs.Add(Run.FromImage(image));
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.DeleteForwardForTest();
            Assert.Contains(story.Paragraphs[0].Runs, run => ReferenceEquals(run.Image, image) && run.Revision == RevisionKind.Deleted);
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            Assert.Contains(story.Paragraphs[0].Runs, run => ReferenceEquals(run.Image, image) && run.Revision == RevisionKind.None);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_header_typing_replaces_multiline_selection(bool reverse, bool accept)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("alpha");
            story.Paragraphs.Add(new Paragraph("beta"));
            story.Paragraphs.Add(new Paragraph("gamma"));
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (reverse) view.SetHeaderSelectionForTest(2, 2, 0, 1);
            else view.SetHeaderSelectionForTest(0, 1, 2, 2);
            view.InsertText("X");
            Assert.Contains(story.Paragraphs.SelectMany(p => p.Runs),
                run => run.Text == "X" && run.Revision == RevisionKind.Inserted);
            Assert.Equal(RevisionKind.Deleted, story.Paragraphs[0].MarkRevision);
            view.Undo();
            Assert.Equal(new[] { "alpha", "beta", "gamma" }, story.Paragraphs.Select(p => p.PlainText));
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            if (accept)
            {
                view.AcceptAllRevisions();
                Assert.Equal("aXmma", Assert.Single(story.Paragraphs).PlainText);
            }
            else
            {
                view.RejectAllRevisions();
                Assert.Equal(new[] { "alpha", "beta", "gamma" }, story.Paragraphs.Select(p => p.PlainText));
            }
        }));
    }

    [Fact]
    public async Task Tracked_footer_typing_records_insertion()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("Footer");
            doc.FinalSectionHeadersFooters.Footer = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.PlaceCaretInHeaderFooter(true, 0, 3);
            view.InsertText("X");
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "X" && run.Revision == RevisionKind.Inserted);
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            Assert.Equal("Footer", story.PlainText);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_header_picture_replaces_multiline_selection(bool reverse, bool accept)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("alpha");
            story.Paragraphs.Add(new Paragraph("beta"));
            story.Paragraphs.Add(new Paragraph("gamma"));
            doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (reverse) view.SetHeaderSelectionForTest(2, 2, 0, 1);
            else view.SetHeaderSelectionForTest(0, 1, 2, 2);
            var image = Picture();
            view.InsertInlineImage(image);
            Assert.Equal(RevisionKind.Deleted, story.Paragraphs[0].MarkRevision);
            Assert.Equal(RevisionKind.Deleted, story.Paragraphs[1].MarkRevision);
            Assert.Contains(story.Paragraphs[1].Runs, run => run.Text == "beta" && run.Revision == RevisionKind.Deleted);
            Assert.Contains(story.Paragraphs.SelectMany(p => p.Runs), run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.All(story.Paragraphs, p => Assert.Equal(RevisionKind.None, p.MarkRevision));
            Assert.DoesNotContain(story.Paragraphs.SelectMany(p => p.Runs), run => run.Image is not null);
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            if (accept)
            {
                view.AcceptAllRevisions();
                Assert.Equal("amma", Assert.Single(story.Paragraphs).PlainText);
                Assert.Contains(story.Paragraphs[0].Runs, run => run.Image is not null);
            }
            else
            {
                view.RejectAllRevisions();
                Assert.Equal(new[] { "alpha", "beta", "gamma" }, story.Paragraphs.Select(p => p.PlainText));
                Assert.DoesNotContain(story.Paragraphs.SelectMany(p => p.Runs), run => run.Image is not null);
            }
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Text_box_picture_replaces_directed_multiline_selection(bool tracked, bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph("private body");
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            foreach (var text in new[] { "alpha", "beta", "gamma" }) shape.TextParagraphs.Add(new Paragraph(text));
            body.Runs.Add(Run.FromShape(shape));
            doc.Blocks.Add(body);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            if (tracked) view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (reverse) view.SetShapeParagraphSelectionForTest(2, 2, 0, 1);
            else view.SetShapeParagraphSelectionForTest(0, 1, 2, 2);
            var image = Picture();
            view.InsertInlineImage(image);
            var inserted = Assert.Single(shape.TextParagraphs.SelectMany(p => p.Runs), run => ReferenceEquals(run.Image, image));
            Assert.Equal(tracked ? RevisionKind.Inserted : RevisionKind.None, inserted.Revision);
            if (tracked)
            {
                Assert.Equal(3, shape.TextParagraphs.Count);
                Assert.Equal(RevisionKind.Deleted, shape.TextParagraphs[0].MarkRevision);
                Assert.Equal(RevisionKind.Deleted, shape.TextParagraphs[1].MarkRevision);
                Assert.Contains(shape.TextParagraphs[1].Runs, run => run.Text == "beta" && run.Revision == RevisionKind.Deleted);
            }
            else Assert.Single(shape.TextParagraphs);
            view.Undo();
            Assert.Equal(new[] { "alpha", "beta", "gamma" }, shape.TextParagraphs.Select(p => p.PlainText));
            Assert.DoesNotContain(shape.TextParagraphs.SelectMany(p => p.Runs), run => run.Image is not null);
            view.Redo();
            Assert.Contains(shape.TextParagraphs.SelectMany(p => p.Runs), run => ReferenceEquals(run.Image, image));
            if (tracked)
            {
                view.SetProtection(ProtectionMode.None);
                view.RejectAllRevisions();
                Assert.Equal(new[] { "alpha", "beta", "gamma" }, shape.TextParagraphs.Select(p => p.PlainText));
                Assert.DoesNotContain(shape.TextParagraphs.SelectMany(p => p.Runs), run => run.Image is not null);
            }
        }));
    }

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
