using Avalonia;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellPictureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Object_insertion_preserves_bookmark_boundaries_and_undo(bool inCell)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            var paragraph = inCell ? table.Rows[0].Cells[0].Paragraphs[0] : (Paragraph)document.Blocks[0];
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "Target"));
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, 1));
            if (inCell) view.PlaceCaretInCell(1, 0, 0, 0, 2);
            else view.SetBodySelectionForTest(0, 2, 0, 2);
            view.InsertInlineImage(Picture());
            var end = paragraph.BookmarkBoundaries.Single(boundary => boundary.Kind == BookmarkBoundaryKind.End);
            Assert.Equal(paragraph.PlainText.Length, paragraph.Runs.Take(end.RunIndex).Sum(run => run.Text.Length));
            Assert.Contains(paragraph.Runs.Take(end.RunIndex), run => run.Image is not null);
            view.Undo();
            Assert.Equal(1, paragraph.BookmarkBoundaries.Single(boundary => boundary.Kind == BookmarkBoundaryKind.End).RunIndex);
            Assert.Single(paragraph.Runs);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Body_picture_uses_caret_and_replaces_selection_as_one_undo(bool selection, bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, _) = Create();
            view.SetBodySelectionForTest(0, selection ? (reverse ? 3 : 1) : 2,
                0, selection ? (reverse ? 1 : 3) : 2);
            var image = Picture();
            view.InsertInlineImage(image);
            var paragraph = (Paragraph)document.Blocks[0];
            var index = paragraph.Runs.FindIndex(run => ReferenceEquals(run.Image, image));
            Assert.True(index >= 0);
            Assert.Equal(selection ? "b" : "bo", string.Concat(paragraph.Runs.Take(index).Select(run => run.Text)));
            Assert.Equal(selection ? "by" : "body", paragraph.PlainText);
            view.Undo();
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.DoesNotContain(((Paragraph)document.Blocks[0]).Runs, run => run.Image is not null);
            view.Redo();
            Assert.Contains(((Paragraph)document.Blocks[0]).Runs, run => ReferenceEquals(run.Image, image));
        }));
    }

    [Theory]
    [InlineData("picture", false)]
    [InlineData("shape", false)]
    [InlineData("wordart", false)]
    [InlineData("chart", false)]
    [InlineData("smartart", false)]
    [InlineData("embedded", false)]
    [InlineData("picture", true)]
    [InlineData("shape", true)]
    [InlineData("wordart", true)]
    [InlineData("chart", true)]
    [InlineData("smartart", true)]
    [InlineData("embedded", true)]
    public async Task Enforced_tracking_records_object_insertions(string kind, bool inCell)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (inCell) view.PlaceCaretInCell(1, 0, 0, 0, 2);
            switch (kind)
            {
                case "picture": view.InsertInlineImage(Picture()); break;
                case "shape": view.InsertShape(); break;
                case "wordart": view.InsertWordArt(); break;
                case "chart": view.InsertChart(); break;
                case "smartart": view.InsertSmartArt(); break;
                case "embedded": view.InsertEmbeddedObject(); break;
            }
            var paragraph = inCell ? table.Rows[0].Cells[0].Paragraphs[0] : (Paragraph)document.Blocks[0];
            var inserted = Assert.Single(paragraph.Runs, run => run.Revision == RevisionKind.Inserted);
            Assert.False(string.IsNullOrEmpty(inserted.RevisionAuthor));
            Assert.False(string.IsNullOrEmpty(inserted.RevisionDateXml));
            view.Undo();
            Assert.DoesNotContain(paragraph.Runs, run => run.Revision == RevisionKind.Inserted);
            view.Redo();
            view.SetProtection(ProtectionMode.None);
            view.RejectAllRevisions();
            var restored = inCell ? ((Table)document.Blocks[1]).Rows[0].Cells[0].Paragraphs[0]
                : (Paragraph)document.Blocks[0];
            Assert.DoesNotContain(restored.Runs, run => run.Revision == RevisionKind.Inserted
                || run.Image is not null || run.Shape is not null || run.WordArt is not null
                || run.Chart is not null || run.SmartArt is not null || run.EmbeddedObject is not null);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Locked_table_control_blocks_picture_and_text_mutations(bool inherited)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            view.InsertInlineImage(Picture());
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            var locked = new BlockContentControl(BlockContentControlKind.RichText,
                LockMode: ContentControlLockMode.ContentLocked);
            table.BlockContentControl = inherited
                ? new BlockContentControl(BlockContentControlKind.RichText, Parent: locked)
                : locked;

            view.InsertInlineImage(Picture());
            view.InsertText("X");
            view.BackspaceForTest();
            view.DeleteForwardForTest();

            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Single(paragraph.Runs, run => run.Image is not null);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Picture_targets_cell_and_undo_restores_selection_text(bool selection, bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            var start = reverse ? 4 : 1;
            var end = reverse ? 1 : 4;
            if (selection)
                view.SetCellTextSelectionForTest(1, 0, 0, 0, start, 0, 0, 0, end);
            else
                view.PlaceCaretInCell(1, 0, 0, 0, 2);

            var image = Picture();
            view.InsertInlineImage(image);
            var cell = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal(selection ? "aef" : "abcdef", cell.PlainText);
            Assert.Contains(cell.Runs, run => ReferenceEquals(run.Image, image));
            Assert.DoesNotContain(((Paragraph)document.Blocks[0]).Runs, run => run.Image is not null);
            view.Undo();
            Assert.Equal("abcdef", table.Rows[0].Cells[0].PlainText);
            Assert.DoesNotContain(table.Rows[0].Cells[0].Paragraphs[0].Runs, run => run.Image is not null);
            view.Redo();
            Assert.Contains(table.Rows[0].Cells[0].Paragraphs[0].Runs, run => run.Image is not null);
        }));
    }

    [Fact]
    public async Task Cross_cell_selection_and_protection_do_not_insert_in_body()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 1, 0, 2);
            view.InsertInlineImage(Picture());
            view.SetProtection(ProtectionMode.ReadOnly);
            view.PlaceCaretInCell(1, 0, 0, 0, 1);
            view.InsertInlineImage(Picture());
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal("abcdef", table.Rows[0].Cells[0].PlainText);
            Assert.Equal("other", table.Rows[0].Cells[1].PlainText);
            Assert.DoesNotContain(table.Rows[0].Cells.SelectMany(c => c.Paragraphs).SelectMany(p => p.Runs),
                run => run.Image is not null);
        }));
    }

    [Fact]
    public async Task Typing_and_deleting_around_picture_preserves_payload_and_undo()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            var image = Picture();
            view.InsertInlineImage(image);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            view.InsertText("X");
            Assert.Equal("abXcdef", paragraph.PlainText);
            var pictureIndex = paragraph.Runs.FindIndex(run => ReferenceEquals(run.Image, image));
            Assert.True(pictureIndex >= 0);
            Assert.Equal("ab", string.Concat(paragraph.Runs.Take(pictureIndex).Select(run => run.Text)));
            view.BackspaceForTest();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.Equal("abXcdef", paragraph.PlainText);
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            view.DeleteForwardForTest();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            view.Undo();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.DoesNotContain(paragraph.Runs, run => run.Image is not null);
            Assert.Equal("body", ((Paragraph)document.Blocks[0]).PlainText);
        }));
    }

    [Fact]
    public async Task Selection_replacement_keeps_picture_and_crossing_its_anchor_is_refused()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            var image = Picture();
            view.InsertInlineImage(image);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 0, 0, 0, 0, 1);
            view.InsertText("Z");
            Assert.Equal("Zbcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 3);
            view.InsertText("bad");
            Assert.Equal("Zbcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
            view.Undo();
            Assert.Equal("abcdef", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => ReferenceEquals(run.Image, image));
        }));
    }

    [Fact]
    public async Task Inline_picture_reserves_cell_space_and_exports_between_text_runs()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.InsertInlineImage(Picture());
            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.SelectMany(page => page.Ops).ToArray();
            var image = Assert.Single(ops.OfType<PdfImage>());
            Assert.InRange(image.Width, 23.9, 24.1);
            Assert.InRange(image.Height, 23.9, 24.1);
            var text = ops.OfType<PdfText>().ToArray();
            var before = Assert.Single(text, item => item.Text == "abc");
            var after = Assert.Single(text, item => item.Text == "def");
            Assert.True(before.X < image.X);
            Assert.True(image.X + image.Width <= after.X + 0.2);
            Assert.InRange(Math.Abs(before.Y - after.Y), 0, 0.2);
            Assert.Equal("abcdef", table.Rows[0].Cells[0].PlainText);
        }));
    }

    [Fact]
    public async Task Picture_in_a_continued_row_is_exported_once_on_its_fragment()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("Long table cell text. ", 500))));
            paragraph.Runs.Add(Run.FromImage(Picture()));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 12000));
            var pages = view.BuildPdfContent().Pages;
            var imagePages = Enumerable.Range(0, pages.Count)
                .Where(index => pages[index].Ops.OfType<PdfImage>().Any()).ToArray();
            Assert.True(pages.Count > 1);
            Assert.True(Assert.Single(imagePages) > 0);
            Assert.Single(pages.SelectMany(page => page.Ops).OfType<PdfImage>());
        }));
    }

    [Fact]
    public async Task Exact_height_horizontal_cell_clips_picture_in_export()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            table.Rows[0].HeightPt = 12;
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(Run.FromImage(Picture()));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 12000));

            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            var clip = Assert.Single(ops.OfType<PdfClipGroup>(), group => group.Ops.OfType<PdfImage>().Any());
            var image = Assert.Single(clip.Ops.OfType<PdfImage>());
            Assert.InRange(image.Height, 23.9, 24.1);
            Assert.InRange(clip.Height, 0.1, 12.1);
            Assert.True(clip.Height < image.Height);
        }));
    }

    [Theory]
    [InlineData(ReviewDisplayMode.AllMarkup, 3)]
    [InlineData(ReviewDisplayMode.SimpleMarkup, 2)]
    [InlineData(ReviewDisplayMode.NoMarkup, 2)]
    [InlineData(ReviewDisplayMode.Original, 2)]
    public async Task Cell_pictures_follow_review_visibility_in_layout_and_export(ReviewDisplayMode mode, int count)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(Run.FromImage(Picture()));
            var deleted = Run.FromImage(Picture());
            deleted.Revision = RevisionKind.Deleted;
            paragraph.Runs.Add(deleted);
            var inserted = Run.FromImage(Picture());
            inserted.Revision = RevisionKind.Inserted;
            paragraph.Runs.Add(inserted);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 12000));
            view.ApplyDisplayForReview(mode);
            var images = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfImage>().Count();
            Assert.Equal(count, images);
            // The same layout collection is used by the on-screen renderer.
            var pictures = typeof(DocumentView).GetField("_inlineCellPictures",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view);
            var collection = (System.Collections.ICollection)pictures!;
            Assert.Equal(count, collection.Count);
            var models = collection.Cast<object>().Select(picture => (InlineImage)picture.GetType()
                .GetProperty("Model")!.GetValue(picture)!).ToArray();
            Assert.Equal(mode is ReviewDisplayMode.AllMarkup or ReviewDisplayMode.Original,
                models.Contains(deleted.Image!));
            Assert.Equal(mode != ReviewDisplayMode.Original, models.Contains(inserted.Image!));
            Assert.Same(deleted, paragraph.Runs[1]);
        }));
    }

    private static InlineImage Picture() => new(
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="), 24, 24);

    private static (DocumentView, TextDocument, Table) Create()
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("abcdef");
        table.Rows[0].Cells[1] = new TableCell("other");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("body"));
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return (view, document, table);
    }
}
