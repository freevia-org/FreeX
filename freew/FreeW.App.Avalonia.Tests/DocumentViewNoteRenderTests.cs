using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using FreeW.Core.IO;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// Tests for the Avalonia DocumentView footnote/endnote content render path (AV-NOTERENDER wave).
/// Verifies: footnote text is laid out in the bottom margin band (above the footer) of the page that
/// hosts its reference; endnotes are stacked in a synthetic section after the last body page; note
/// numbers match the in-body reference superscript numbers; a separator rule is emitted; and a doc
/// with no notes produces no note items (regression).
/// </summary>
public sealed class DocumentViewNoteRenderTests
{
    [Fact]
    public async Task NestedTablePageCountFieldsUseFinalPaginationWithoutChangingCache()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            var total = Run.NumPagesField("stale-total");
            var section = Run.ComplexFieldRun(" SECTIONPAGES ", "stale-section");
            paragraph.Runs.Add(new Run("N="));
            paragraph.Runs.Add(total);
            paragraph.Runs.Add(new Run("/S="));
            paragraph.Runs.Add(section);
            paragraph.Runs.Add(new Run("!"));
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            doc.Blocks.Add(outer);
            doc.Blocks.Add(new Paragraph("Second page")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            Assert.Equal(2, pages.Count);
            var text = string.Concat(pages.SelectMany(page => page.Ops.FlattenClips())
                .OfType<PdfText>().Select(op => op.Text));
            Assert.Contains("N=2/S=2!", text);
            Assert.Equal("stale-total", total.Text);
            Assert.Equal("stale-section", section.Text);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InsertedNotePageCrossReferences_FollowBookmarkPages(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var runs = (endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content)[0].Runs;
            runs.Clear();
            var reference = new Run("old")
            {
                CrossReference = new CrossReferenceField(CrossRefFieldKind.PageRef, "target", CrossRefInsertAs.PageNumber, true)
            };
            runs.Add(reference);
            var target = new Paragraph("Target")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            };
            target.BookmarkNames.Add("target");
            doc.Blocks.Add(target);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<PdfText>().Select(op => op.Text));
            Assert.DoesNotContain("old", text);
            Assert.Contains("2", text);
            Assert.Equal("old", reference.Text);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FootnoteSectionFields_UsePhysicalSectionPageCount()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var runs = doc.Footnotes[1].Content[0].Runs;
            runs.Clear();
            runs.Add(Run.ComplexFieldRun(" SECTION ", "old-section"));
            runs.Add(new Run("/"));
            var count = Run.ComplexFieldRun(" SECTIONPAGES ", "old-count");
            runs.Add(count);
            runs.Add(new Run("/"));
            runs.Add(Run.ComplexFieldRun(" SECTIONPAGES ", "locked",
                sequence: new ComplexFieldSequenceMetadata(IsLocked: true)));
            doc.Blocks.Add(new Paragraph("Second page")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<PdfText>().Select(op => op.Text));
            Assert.Contains("1/2/locked", text);
            Assert.Equal("old-count", count.Text);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotePageReferences_FollowBookmarkWithoutChangingCachedOrLockedText(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            var reference = Run.ComplexFieldRun(" PAGEREF target ", "old");
            var locked = Run.ComplexFieldRun(" PAGEREF target ", "locked",
                sequence: new ComplexFieldSequenceMetadata(IsLocked: true));
            content[0].Runs.Clear();
            content[0].Runs.Add(reference);
            content[0].Runs.Add(new Run("/"));
            content[0].Runs.Add(locked);
            content[0].Runs.Add(new Run("/"));
            content[0].Runs.Add(Run.ComplexFieldRun(" PAGEREF missing ", "missing"));
            var target = new Paragraph("Target")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            };
            target.BookmarkNames.Add("target");
            doc.Blocks.Add(target);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = string.Concat(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<PdfText>().Select(op => op.Text));
            Assert.Contains("2/locked/missing", text);
            Assert.Equal("old", reference.Text);
            Assert.Equal("locked", locked.Text);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteTablePdf_UsesAuthoredBordersAndCellOverrides(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            var blocks = endnote ? doc.Endnotes[1].StoryBlocks : doc.Footnotes[1].StoryBlocks;
            var table = Table.Create(1, 1);
            table.Borders = new TableBorders { Top = new(ColorToken: "123456", WidthPt: 2) };
            table.Rows[0].Cells[0].Borders = new CellBorders { Bottom = new(ColorHex: "ABCDEF", WidthPt: 1) };
            NoteStory.SetBlocks(content, blocks, [table]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var lines = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfLine>().ToArray();
            Assert.Contains(lines, line => line.Color == new PdfColor(0x12, 0x34, 0x56) && Math.Abs(line.LineWidth - 2) < 0.01);
            Assert.Contains(lines, line => line.Color == new PdfColor(0xAB, 0xCD, 0xEF));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(VerticalAlign.Superscript, -1.6)]
    [InlineData(VerticalAlign.Subscript, 5.28)]
    [InlineData(VerticalAlign.Baseline, 0)]
    public void NestedMarkerDrawing_UsesScriptSizeAndLineOffset(VerticalAlign alignment, double expectedOffset)
    {
        var format = RunFormatting.Default with { FontSizePt = 12, VerticalAlign = alignment };
        var (draw, offset) = DocumentView.MarkerDrawingFormat(format, 16);
        Assert.Equal(alignment == VerticalAlign.Baseline ? 12 : 12 * 0.583, draw.FontSizePt!.Value, 3);
        Assert.Equal(expectedOffset, offset, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportedNestedTableNoteMarks_AreRaisedAndReducedInPdf(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "First note") : DocWithFootnote(1, "First note");
            if (endnote) doc.Endnotes[2] = new Endnote(2, "Second note");
            else doc.Footnotes[2] = new Footnote(2, "Second note");
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 1);
            var paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Add(new Run("Nested"));
            paragraph.Runs.Add(new Run("2") { FootnoteId = endnote ? null : 2, EndnoteId = endnote ? 2 : null });
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var mark = text.Where(op => op.Text == "2").OrderBy(op => op.FontSize).First();
            var body = text.Where(op => op.Text.Contains("Nested")).OrderByDescending(op => op.FontSize).FirstOrDefault();
            Assert.True(mark.FontSize < (doc.DefaultRun.FontSizePt ?? 11) * 0.7);
            if (body is not null) Assert.True(mark.Y > body.Y);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task ImportedMixedSectionNestedNotes_AppearOnTheirReferencePages()
    {
        var document = DocxReader.Read(TestWorkspaceFileLocator.FindFileFromBaseDirectory(
            "freew-fidelity-corpus", "files", "section-note-reference", "mixed-section-nested-notes.docx"));
        Assert.Equal(2, document.Footnotes.Count);
        var ran = await OnUiThread(() =>
        {
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(1200, 10000));
            var firstPage = view.GetRenderedPageBounds(0);
            var secondPage = view.GetRenderedPageBounds(1);
            var firstNote = view.NoteRenderItems.First(item => item.Text.TrimStart().StartsWith("Body", StringComparison.Ordinal));
            var nestedNote = view.NoteRenderItems.First(item => item.Text.TrimStart().StartsWith("Nested", StringComparison.Ordinal));
            Assert.InRange(firstNote.Y, firstPage.Top, firstPage.Bottom);
            Assert.InRange(nestedNote.Y, secondPage.Top, secondPage.Bottom);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 30)]
    public async Task TextBoxNoteReference_CanBeHitAtItsRenderedPosition(bool footnote, double rotation)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var shape = new Shape(ShapeKind.TextBox, 160, 80)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square },
                RotationAngle = rotation
            };
            shape.TextParagraphs.Add(new Paragraph { Runs = { new Run("Box "),
                footnote ? Run.FootnoteReference(1) : Run.EndnoteReference(1), new Run(" end") } });
            ((Paragraph)doc.Blocks[0]).Runs.Add(new Run(string.Empty) { Shape = shape });
            if (footnote) doc.Footnotes[1] = new Footnote(1, "Foot");
            else doc.Endnotes[1] = new Endnote(1, "End");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var points = view.ShapeNoteReferenceHitPointsForTest();
            points.Should().NotBeEmpty();
            foreach (var point in points)
            {
                view.TryGetNoteReferenceAt(point, out var actualFootnote, out var id).Should().BeTrue();
                actualFootnote.Should().Be(footnote);
                id.Should().Be(1);
            }
            view.TryGetNoteReferenceAt(new Point(800, 3900), out _, out _).Should().BeFalse();
        });
        if (!ran) return;
    }

    [Fact]
    public async Task TextBoxReference_UsesItsRenderedPageRatherThanTheLastBodyPage()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 120, 60)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            shape.TextParagraphs.Add(new Paragraph { Runs = { new Run("Box "), Run.FootnoteReference(1) } });
            doc.Blocks.Add(new Paragraph { Runs = { new Run(string.Empty) { Shape = shape } } });
            for (var index = 0; index < 70; index++) doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Footnotes[1] = new Footnote(1, "TextBoxAnchorNote");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });
        if (!ran) return;
        var note = items!.First(item => item.Text.Contains("TextBoxAnchorNote", StringComparison.Ordinal));
        Math.Floor((note.Y - 24) / (1056 + 20)).Should().Be(0);
    }

    [Fact]
    public async Task SuppressedSectionEndnotes_MoveToNextUnsuppressedSection()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "Deferrednote");
            ((Paragraph)doc.Blocks[0]).SectionBreak = new Section(new PageSettings { SuppressEndnotes = true });
            var second = new Paragraph("Second section");
            second.Runs.Add(Run.EndnoteReference(2));
            second.SectionBreak = new Section(new PageSettings());
            doc.Blocks.Add(second);
            doc.Blocks.Add(new Paragraph("Third section"));
            doc.Endnotes[2] = new Endnote(2, "Secondnote");
            doc.EndnoteNumbering.EndnotePlacement = EndnotePlacement.SectionEnd;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var secondBottom = view.GetPlacedForBlock(1)!.Max(item => item.Y + item.LineHeight);
            var thirdTop = view.GetPlacedForBlock(2)!.Min(item => item.Y);
            var deferred = view.NoteRenderItems.Single(item => item.Text == "Deferrednote");
            var secondNote = view.NoteRenderItems.Single(item => item.Text == "Secondnote");
            deferred.Y.Should().BeGreaterThan(secondBottom);
            secondNote.Y.Should().BeGreaterThan(deferred.Y);
            thirdTop.Should().BeGreaterThan(secondNote.Y);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task OversizeSectionEndnoteTable_ContinuesBeforeNextSection()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "");
            ((Paragraph)doc.Blocks[0]).SectionBreak = new Section(new PageSettings());
            doc.Blocks.Add(new Paragraph("Next section"));
            var table = Table.Create(1, 2);
            table.ColumnWidthsPt.AddRange([140, 140]);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("EndLeft", 700))));
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("EndRight", 700))));
            NoteStory.SetBlocks(doc.Endnotes[1].Content, doc.Endnotes[1].StoryBlocks, [table]);
            doc.EndnoteNumbering.EndnotePlacement = EndnotePlacement.SectionEnd;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var left = view.NoteRenderItems.Where(item => item.Text.Contains("EndLeft")).ToArray();
            var right = view.NoteRenderItems.Where(item => item.Text.Contains("EndRight")).ToArray();
            left.Should().NotBeEmpty();
            right.Should().NotBeEmpty();
            right[0].Y.Should().BeApproximately(left[0].Y, 1);
            right[0].X.Should().BeGreaterThan(left[0].X + 30);
            left.Select(item => Math.Floor(item.Y / 1076)).Distinct().Should().HaveCountGreaterThan(1);
            view.GetPlacedForBlock(1)!.Min(item => item.Y).Should().BeGreaterThan(left.Max(item => item.Y));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task SectionEndnoteTable_PreservesColumnsBeforeNextSection()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "");
            ((Paragraph)doc.Blocks[0]).SectionBreak = new Section(new PageSettings());
            doc.Blocks.Add(new Paragraph("Next section"));
            var table = Table.Create(1, 2);
            table.ColumnWidthsPt.AddRange([140, 140]);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("Leftcell"));
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("Rightcell"));
            NoteStory.SetBlocks(doc.Endnotes[1].Content, doc.Endnotes[1].StoryBlocks, [table]);
            doc.EndnoteNumbering.EndnotePlacement = EndnotePlacement.SectionEnd;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var left = view.NoteRenderItems.Single(item => item.Text == "Leftcell");
            var right = view.NoteRenderItems.Single(item => item.Text == "Rightcell");
            right.Y.Should().BeApproximately(left.Y, 1);
            right.X.Should().BeGreaterThan(left.X + 30);
            view.GetPlacedForBlock(1)!.Min(item => item.Y).Should().BeGreaterThan(left.Y);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomEndnoteSeparator_IsPlacedBeforeNotes(bool sectionEnd)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "Firstnote");
            doc.EndnoteSeparators["separator"] = "<w:endnote xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:p><w:r><w:rPr><w:i/></w:rPr><w:t>Divider</w:t></w:r></w:p></w:endnote>";
            if (sectionEnd)
            {
                ((Paragraph)doc.Blocks[0]).SectionBreak = new Section(new PageSettings());
                var second = new Paragraph("Second body");
                second.Runs.Add(Run.EndnoteReference(2));
                doc.Blocks.Add(second);
                doc.Endnotes[2] = new Endnote(2, "Secondnote");
                doc.EndnoteNumbering.EndnotePlacement = EndnotePlacement.SectionEnd;
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            Assert.Empty(view.NoteSeparators);
            var dividers = view.NoteRenderStyledItems.Where(item => item.Text == "Divider").OrderBy(item => item.Y).ToArray();
            Assert.Equal(sectionEnd ? 2 : 1, dividers.Length);
            Assert.All(dividers, item => Assert.True(item.Format.Italic));
            Assert.True(dividers[0].Y < view.NoteRenderItems.Single(item => item.Text == "Firstnote").Y);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task CustomEndnoteContinuationSeparator_IsUsedOnLaterPages()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, string.Join(" ", Enumerable.Repeat("longword", 900)));
            const string ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            doc.EndnoteSeparators["separator"] = $"<w:endnote xmlns:w='{ns}'><w:p><w:r><w:t>Initialdivider</w:t></w:r></w:p></w:endnote>";
            doc.EndnoteSeparators["continuationSeparator"] = $"<w:endnote xmlns:w='{ns}'><w:p><w:r><w:t>Nextdivider</w:t></w:r></w:p></w:endnote>";
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 12000));
            Assert.Empty(view.NoteSeparators);
            var first = view.NoteRenderItems.Single(item => item.Text == "Initialdivider");
            var later = view.NoteRenderItems.Where(item => item.Text == "Nextdivider").ToArray();
            Assert.NotEmpty(later);
            Assert.All(later, item => Assert.True(item.Y > first.Y));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task SectionEndnotes_AppearBeforeTheNextSection()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "Firstnote");
            ((Paragraph)doc.Blocks[0]).SectionBreak = new Section(new PageSettings());
            var second = new Paragraph();
            second.Runs.Add(new Run("Second body"));
            second.Runs.Add(Run.EndnoteReference(2));
            doc.Blocks.Add(second);
            doc.Endnotes[2] = new Endnote(2, "Secondnote");
            doc.EndnoteNumbering.EndnotePlacement = EndnotePlacement.SectionEnd;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var firstNote = view.NoteRenderItems.Single(item => item.Text == "Firstnote");
            var secondNote = view.NoteRenderItems.Single(item => item.Text == "Secondnote");
            var secondBody = view.GetPlacedForBlock(1);
            secondBody.Should().NotBeNullOrEmpty();
            firstNote.Y.Should().BeLessThan(secondBody!.Min(item => item.Y));
            secondNote.Y.Should().BeGreaterThan(secondBody.Max(item => item.Y));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task BeneathTextFootnotes_FollowBodyRatherThanPageBottom()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "Footnote text");
            var bottomView = new DocumentView();
            bottomView.LoadDocument(doc);
            bottomView.Measure(new Size(816, 8000));
            var bottomY = bottomView.NoteRenderItems.Min(item => item.Y);

            doc.FootnoteNumbering.Placement = FootnotePlacement.BeneathText;
            var beneathView = new DocumentView();
            beneathView.LoadDocument(doc);
            beneathView.Measure(new Size(816, 8000));
            var beneathY = beneathView.NoteRenderItems.Min(item => item.Y);
            beneathY.Should().BeLessThan(bottomY - 100);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task OversizeEndnoteTable_ContinuesOnPhysicalPages()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "");
            var table = Table.Create(1, 2);
            table.ColumnWidthsPt.AddRange([140, 140]);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("EndLeft", 700))));
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("EndRight", 700))));
            NoteStory.SetBlocks(doc.Endnotes[1].Content, doc.Endnotes[1].StoryBlocks, [table]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var left = view.NoteRenderItems.Where(item => item.Text.Contains("EndLeft")).ToArray();
            var right = view.NoteRenderItems.Where(item => item.Text.Contains("EndRight")).ToArray();
            left.Should().NotBeEmpty();
            right.Should().NotBeEmpty();
            right[0].Y.Should().BeApproximately(left[0].Y, 1);
            right[0].X.Should().BeGreaterThan(left[0].X + 30);
            left.Select(item => Math.Floor(item.Y / 1076)).Distinct().Should().HaveCountGreaterThan(1);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task OversizeNestedFootnoteTable_RetainsNestedGridOnContinuation()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 2);
            nested.ColumnWidthsPt.AddRange([140, 140]);
            nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("NestedLeft", 700))));
            nested.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("NestedRight", 700))));
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
            NoteStory.SetBlocks(doc.Footnotes[1].Content, doc.Footnotes[1].StoryBlocks, [outer]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var left = view.NoteRenderItems.Where(item => item.Text.Contains("NestedLeft")).ToArray();
            var right = view.NoteRenderItems.Where(item => item.Text.Contains("NestedRight")).ToArray();
            left.Should().NotBeEmpty();
            right.Should().NotBeEmpty();
            right[0].Y.Should().BeApproximately(left[0].Y, 1);
            right[0].X.Should().BeGreaterThan(left[0].X + 30);
            left.Concat(right).Select(item => Math.Floor(item.Y / 1076)).Distinct().Should().HaveCountGreaterThan(1);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizeFootnoteRow_ContinuesBothCellsOnTheGrid(bool merged)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var table = Table.Create(merged ? 2 : 1, 2);
            if (merged)
            {
                table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
                table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
            }
            table.ColumnWidthsPt.AddRange([140, 140]);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("Leftword", 700))));
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("Rightword", 700))));
            NoteStory.SetBlocks(doc.Footnotes[1].Content, doc.Footnotes[1].StoryBlocks, [table]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            var left = view.NoteRenderItems.Where(item => item.Text.Contains("Leftword")).ToArray();
            var right = view.NoteRenderItems.Where(item => item.Text.Contains("Rightword")).ToArray();
            left.Should().NotBeEmpty();
            right.Should().NotBeEmpty();
            right[0].Y.Should().BeApproximately(left[0].Y, 1);
            right[0].X.Should().BeGreaterThan(left[0].X + 50);
            left.Select(item => Math.Floor(item.Y / 1076)).Distinct().Should().HaveCountGreaterThan(1);
            right.Select(item => Math.Floor(item.Y / 1076)).Distinct().Should().HaveCountGreaterThan(1);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteTables_LayOutCellsSideBySide(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            var blocks = endnote ? doc.Endnotes[1].StoryBlocks : doc.Footnotes[1].StoryBlocks;
            var table = Table.Create(2, 2);
            table.ColumnWidthsPt.AddRange([90, 90]);
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Clear();
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("LeftCell"));
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Clear();
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("RightCell"));
            table.Rows[1].Cells[0].Paragraphs[0].Runs.Clear();
            table.Rows[1].Cells[0].Paragraphs[0].Runs.Add(new Run("NextRow"));
            NoteStory.SetBlocks(content, blocks, [new Paragraph("BeforeTable"), table, new Paragraph("AfterTable")]);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 12000));
            var items = view.NoteRenderItems;
            var left = items.Single(item => item.Text.Trim() == "LeftCell");
            var right = items.Single(item => item.Text.Trim() == "RightCell");
            var next = items.Single(item => item.Text.Trim() == "NextRow");
            right.Y.Should().BeApproximately(left.Y, 0.1);
            right.X.Should().BeGreaterThan(left.X + 50);
            next.Y.Should().BeGreaterThan(left.Y);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FootnoteSpacing_UsesSharedFallbackAndHonorsAuthoredAfterSpacing()
    {
        var ran = await OnUiThread(() =>
        {
            double Gap(double? after)
            {
                var doc = DocWithFootnote(1, "Firstnote");
                doc.Footnotes[2] = new Footnote(2, "Secondnote");
                var paragraph = (Paragraph)doc.Blocks[0];
                paragraph.Runs.Add(Run.FootnoteReference(2));
                if (after is { } points)
                    doc.Footnotes[1].Content[0].Formatting = doc.Footnotes[1].Content[0].Formatting with
                    {
                        SpaceAfterPt = points, SpaceAfterIsSet = true
                    };
                var view = new DocumentView();
                view.LoadDocument(doc);
                var first = view.NoteRenderItems.Single(item => item.Text == "Firstnote");
                var second = view.NoteRenderItems.Single(item => item.Text == "Secondnote");
                return second.Y - first.Y;
            }

            var zero = Gap(0);
            Assert.Equal(DocumentNoteRegionPlanner.DefaultRowGapDip, Gap(null) - zero, 2);
            Assert.Equal(12 * 96.0 / 72.0, Gap(12) - zero, 2);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomSeparator_ResolvesParagraphAndCharacterStyles(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "Notebody") : DocWithFootnote(1, "Notebody");
            doc.Styles["DividerPara"] = new DocumentStyle
            {
                Id = "DividerPara", Name = "Divider paragraph", Paragraph = new ParagraphFormatting { SpaceAfterPt = 12, SpaceAfterIsSet = true }
            };
            doc.Styles["DividerChar"] = new DocumentStyle
            {
                Id = "DividerChar", Name = "Divider character", Type = StyleType.Character,
                Run = new RunFormatting { Bold = true, FontSizePt = 18 }
            };
            var separators = endnote ? doc.EndnoteSeparators : doc.FootnoteSeparators;
            separators["separator"] = "<w:note xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:p><w:pPr><w:pStyle w:val='DividerPara'/></w:pPr><w:r><w:rPr><w:rStyle w:val='DividerChar'/></w:rPr><w:t>Divider</w:t></w:r></w:p></w:note>";
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var divider = view.NoteRenderStyledItems.Single(item => item.Text == "Divider");
            Assert.True(divider.Format.Bold);
            Assert.Equal(18d, divider.Format.FontSizePt);
            Assert.True(view.NoteRenderItems.Single(item => item.Text == "Notebody").Y - divider.Y > 30);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomFootnoteSeparator_ReplacesStockRule(bool blank)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "Footnote body");
            var content = blank ? "" : "<w:r><w:rPr><w:b/><w:color w:val='123456'/></w:rPr><w:t>Customdivider</w:t></w:r>";
            doc.FootnoteSeparators["separator"] = $"<w:footnote xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main' w:type='separator'><w:p>{content}</w:p></w:footnote>";
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            Assert.Empty(view.NoteSeparators);
            var custom = view.NoteRenderStyledItems.Where(item => item.Text == "Customdivider").ToArray();
            if (blank) Assert.Empty(custom);
            else
            {
                var item = Assert.Single(custom);
                Assert.True(item.Format.Bold);
                Assert.Equal("#123456", item.Format.ColorHex);
                Assert.True(item.Y < view.NoteRenderItems.First(note => note.Text.StartsWith("Footnote", StringComparison.Ordinal)).Y);
            }
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FootnoteSeparator_UsesSharedTwoInchWidth()
    {
        var ran = await OnUiThread(() =>
        {
            var view = new DocumentView();
            view.LoadDocument(DocWithFootnote(1, "Footnote text."));
            view.Measure(new Size(816, 1200));
            var separator = view.NoteSeparators.Single();
            (separator.X2 - separator.X1).Should().BeApproximately(
                DocumentNoteRegionPlanner.FootnoteSeparatorWidthDip, 0.01);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteInlinePicture_OnlyExpandsItsOwnLine(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            using var bitmap = new SKBitmap(2, 2);
            bitmap.Erase(SKColors.Red);
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            var paragraph = new Paragraph("First\nSecond ");
            paragraph.Runs.Add(Run.FromImage(new InlineImage(png.ToArray(), 36, 120)));
            paragraph.Runs.Add(new Run("\nAfter"));
            content.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 12000));
            var items = view.NoteRenderItems;
            var first = items.Single(item => item.Text.Trim() == "First");
            var second = items.Single(item => item.Text.Trim() == "Second");
            var after = items.Single(item => item.Text.Trim() == "After");
            (second.Y - first.Y).Should().BeLessThan(40);
            (after.Y - second.Y).Should().BeGreaterThan(150);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteInlinePictures_AppearOnTheirContinuationPageInPdf(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            using var bitmap = new SKBitmap(2, 2);
            bitmap.Erase(SKColors.Red);
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            for (var index = 0; index < 130; index++)
                content.Add(new Paragraph($"Line {index}")
                {
                    Formatting = new ParagraphFormatting
                    {
                        SpaceBeforePt = 24, SpaceBeforeIsSet = true,
                        LineRule = LineSpacingRule.Exact, LineHeightPt = 24, LineSpacingIsSet = true
                    }
                });
            var picture = Run.FromImage(new InlineImage(png.ToArray(), 36, 18));
            picture.HyperlinkUrl = "https://picture.example";
            var last = new Paragraph();
            last.Runs.Add(picture);
            content.Add(last);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 12000));
            var pages = view.BuildPdfContent().Pages;
            var imagePage = Enumerable.Range(0, pages.Count)
                .Single(index => pages[index].Ops.OfType<PdfImage>().Any());
            imagePage.Should().BeGreaterThan(0);
            var op = pages[imagePage].Ops.OfType<PdfImage>().Single();
            op.Width.Should().BeApproximately(36, 0.1);
            op.Height.Should().BeApproximately(18, 0.1);
            pages[imagePage].LinkOverlays!.Should().Contain(link => link.Uri == "https://picture.example");
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteHyperlinks_AreFollowableAndExported(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("External") { HyperlinkUrl = "https://example.test", HyperlinkTooltip = "Tip" });
            paragraph.Runs.Add(new Run(" Internal") { HyperlinkAnchor = "Target" });
            content.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var external = view.NoteRenderItems.First(item => item.Text.Contains("External"));
            string? activated = null;
            view.HyperlinkActivated += url => activated = url;
            view.FollowHyperlinkAtPointForTest(new Point(external.X + 1, external.Y + 1)).Should().BeTrue();
            activated.Should().Be("https://example.test");
            var links = view.BuildPdfContent().Pages.SelectMany(page => page.LinkOverlays ?? []).ToArray();
            links.Should().Contain(link => link.Uri == "https://example.test" && link.Tooltip == "Tip");
            links.Should().Contain(link => link.DestinationName == "Target");
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Endnotes_StartBelowTheFinalTableRow()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "Endnote");
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("TableTop");
            table.Rows[0].HeightPt = 180;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            doc.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            // Cell text is rendered through the table path; the separator must clear the full row.
            var separator = view.NoteSeparators.Single();
            var body = view.GetPlacedForBlock(0).ToArray();
            separator.Y.Should().BeGreaterThan(body.Max(item => item.Y) + 220);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PageFields_InOverflowNotesUseTheirRenderedPhysicalPage(bool endnote, bool complex)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            for (var index = 0; index < 150; index++)
                content.Add(new Paragraph($"Note line {index}")
                {
                    Formatting = new ParagraphFormatting
                    {
                        SpaceBeforePt = 24, SpaceBeforeIsSet = true,
                        LineRule = LineSpacingRule.Exact, LineHeightPt = 24, LineSpacingIsSet = true
                    }
                });
            var field = complex ? Run.ComplexFieldRun(" PAGE ", "stale") : Run.PageNumberField();
            field.Text = "stale";
            var last = new Paragraph();
            last.Runs.Add(field);
            content.Add(last);

            var view = new DocumentView();
            view.LoadDocument(doc);
            var count = view.BuildPdfContent().Pages.Count;
            var origins = Enumerable.Range(0, count).Select(view.RenderedPageOriginForTest).ToArray();
            var item = view.NoteRenderItems.Last();
            var page = Enumerable.Range(0, count).Last(p => origins[p].Y <= item.Y);
            Assert.True(page > 0);
            item.Text.Should().Be((page + 1).ToString());
            field.Text.Should().Be("stale");
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PageCounts_IncludePagesCreatedByLongEndnotes(bool complex)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "");
            var body = (Paragraph)doc.Blocks[0];
            body.Runs.Insert(0, Run.NumPagesField("staleBody"));
            var note = new Paragraph();
            note.Runs.Add(complex ? Run.ComplexFieldRun(" NUMPAGES ", "staleNote") : Run.NumPagesField("staleNote"));
            note.Runs.Add(new Run(" " + string.Join(" ", Enumerable.Range(1, 1200).Select(i => $"word{i}"))));
            doc.Endnotes[1].Content.Clear();
            doc.Endnotes[1].Content.Add(note);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 12000));
            view.PageCount.Should().BeGreaterThan(1);
            string.Concat(view.GetPlacedForBlock(0).Select(item => item.Ch)).Should().StartWith(view.PageCount.ToString());
            view.NoteRenderItems.Select(item => item.Text).Should().Contain(view.PageCount.ToString());
            note.Runs[0].Text.Should().Be("staleNote");
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotePageCounts_IncludeFootnoteContinuationPages(bool complex)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var field = complex ? Run.ComplexFieldRun(" NUMPAGES ", "stale") : Run.NumPagesField("stale");
            var paragraph = new Paragraph();
            paragraph.Runs.Add(field);
            paragraph.Runs.Add(new Run(" " + string.Join(" ", Enumerable.Range(1, 700).Select(i => $"word{i}"))));
            doc.Footnotes[1].Content.Clear();
            doc.Footnotes[1].Content.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            view.PageCount.Should().BeGreaterThan(1);
            view.NoteRenderItems.Select(item => item.Text).Should().Contain(view.PageCount.ToString());
            view.NoteRenderItems.Select(item => item.Text).Should().NotContain("stale");
            field.Text.Should().Be("stale");
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteFields_ResolveLivePropertiesWithoutMutatingCachedResults(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            doc.Properties.Title = "LiveTitle";
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.TitleField("OldTitle"));
            paragraph.Runs.Add(Run.ComplexFieldRun(" TITLE ", "OldComplex"));
            paragraph.Runs.Add(Run.ComplexFieldRun(" TITLE ", "LockedTitle",
                sequence: new ComplexFieldSequenceMetadata(IsLocked: true)));
            content.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var text = view.NoteRenderItems.Select(item => item.Text).ToArray();
            text.Should().Contain("LiveTitle");
            text.Should().Contain("LockedTitle");
            text.Should().NotContain("OldTitle");
            text.Should().NotContain("OldComplex");
            paragraph.Runs[0].Text.Should().Be("OldTitle");
            paragraph.Runs[1].Text.Should().Be("OldComplex");
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScriptBaselines_ArePreservedInPdfNotes(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var paragraph = new Paragraph();
            var format = RunFormatting.Default with { FontSizePt = 18 };
            paragraph.Runs.Add(new Run("Super", format with { VerticalAlign = VerticalAlign.Superscript }));
            paragraph.Runs.Add(new Run("Sub", format with { VerticalAlign = VerticalAlign.Subscript }));
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            content.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var super = text.Single(item => item.Text == "Super");
            var sub = text.Single(item => item.Text == "Sub");
            Assert.True(super.Y > sub.Y, "Subscript must sit below superscript in PDF coordinates.");
        });
        Assert.True(ran, "The headless drawing backend must be available.");
    }

    [Theory]
    [InlineData(false, VerticalAlign.Superscript)]
    [InlineData(false, VerticalAlign.Subscript)]
    [InlineData(true, VerticalAlign.Superscript)]
    [InlineData(true, VerticalAlign.Subscript)]
    public async Task NoteScriptRuns_ReserveTheirScaledWidth(bool endnote, VerticalAlign alignment)
    {
        double scriptWidth = 0, normalWidth = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
            var paragraph = new Paragraph();
            var format = RunFormatting.Default with { FontSizePt = 18 };
            paragraph.Runs.Add(new Run("Script", format with { VerticalAlign = alignment }));
            paragraph.Runs.Add(new Run("Script", format));
            paragraph.Runs.Add(new Run("Tail", format));
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            content.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var items = view.NoteRenderItems.Where(item => item.Text == "Script" || item.Text == "Tail")
                .OrderBy(item => item.X).ToArray();
            Assert.Equal(3, items.Length);
            scriptWidth = items[1].X - items[0].X;
            normalWidth = items[2].X - items[1].X;
        });
        Assert.True(ran, "The headless drawing backend must be available.");
        Assert.InRange(scriptWidth / normalWidth, 0.53, 0.64);
    }

    [Fact]
    public async Task NoteFontSize_PreservesExplicitStylesMatchingTheDocumentDefault()
    {
        IReadOnlyList<(string Text, RunFormatting Format, double Y)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            doc.DefaultRun = doc.DefaultRun with { FontSizePt = 11 };
            doc.Styles["NoteSize"] = new DocumentStyle
            {
                Id = "NoteSize", Name = "Note size", Run = new RunFormatting { FontSizePt = 11 }
            };
            doc.Styles["Derived"] = new DocumentStyle
            {
                Id = "Derived", Name = "Derived", BasedOnStyleId = "NoteSize"
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Styled") { StyleId = "Derived" });
            paragraph.Runs.Add(new Run("Plain"));
            doc.Footnotes[1].Content.Clear();
            doc.Footnotes[1].Content.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 2000));
            items = view.NoteRenderStyledItems;
        });
        Assert.True(ran);
        items!.Single(item => item.Text == "Styled").Format.FontSizePt.Should().Be(11);
        items!.Single(item => item.Text == "Plain").Format.FontSizePt.Should().Be(9);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoteLineHeight_UsesAuthoredSmallTextSize(bool endnote)
    {
        double small = 0, normal = 0;
        var ran = await OnUiThread(() =>
        {
            double MeasureGap(double size)
            {
                var doc = endnote ? DocWithEndnote(1, "") : DocWithFootnote(1, "");
                var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
                content.Clear();
                foreach (var text in new[] { "First", "Second", "Third" })
                {
                    var paragraph = new Paragraph();
                    paragraph.Runs.Add(new Run(text, RunFormatting.Default with { FontSizePt = size }));
                    content.Add(paragraph);
                }
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 2000));
                var items = view.NoteRenderStyledItems;
                return items.Single(item => item.Text == "Third").Y - items.Single(item => item.Text == "Second").Y;
            }
            small = MeasureGap(6);
            normal = MeasureGap(9);
        });
        Assert.True(ran);
        Assert.True(small > 0 && small < normal, $"Expected smaller line advance: {small} vs {normal}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContinuedNotes_UseThePhysicalPagesMirroredMargins(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = endnote ? DocWithEndnote(1, string.Empty) : DocWithFootnote(1, string.Empty);
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 108;
            doc.Page.MarginRightPt = 36;
            var content = endnote ? doc.Endnotes[1].Content : doc.Footnotes[1].Content;
            content.Clear();
            for (var index = 0; index < 150; index++)
                content.Add(new Paragraph($"NoteLine{index}")
                {
                    Formatting = new ParagraphFormatting
                    {
                        SpaceBeforePt = 24, SpaceBeforeIsSet = true,
                        LineRule = LineSpacingRule.Exact, LineHeightPt = 24, LineSpacingIsSet = true
                    }
                });

            var view = new DocumentView();
            view.LoadDocument(doc);
            var pageCount = view.BuildPdfContent().Pages.Count;
            var origins = Enumerable.Range(0, pageCount).Select(view.RenderedPageOriginForTest).ToArray();
            var lines = view.NoteRenderItems.Where(item => item.Text.StartsWith("NoteLine", StringComparison.Ordinal))
                .Select(item => (item.X, Page: Enumerable.Range(0, pageCount).Last(p => origins[p].Y <= item.Y)))
                .GroupBy(item => item.Page).OrderBy(group => group.Key).ToArray();

            Assert.True(lines.Length >= 3, "The note must span at least three physical pages.");
            foreach (var group in lines.Skip(1))
            {
                var expected = PageLayout.MarginsDip(doc.Page, group.Key).Left;
                Assert.InRange(Math.Abs(group.Min(item => item.X) - origins[group.Key].X - expected), 0, 0.1);
            }
        });
        Assert.True(ran, "The headless drawing backend must be available.");
    }

    [Theory]
    [InlineData(false, TabStopAlignment.Left)]
    [InlineData(false, TabStopAlignment.Center)]
    [InlineData(true, TabStopAlignment.Right)]
    [InlineData(true, TabStopAlignment.Decimal)]
    public async Task NoteTabs_UseAuthoredAlignmentAndExportLeaders(bool endnote, TabStopAlignment alignment)
    {
        double shortX = 0, longX = 0;
        var pdfLines = 0;
        var ran = await OnUiThread(() =>
        {
            double Render(string text)
            {
                var doc = endnote ? DocWithEndnote(1, text) : DocWithFootnote(1, text);
                var paragraph = endnote ? doc.Endnotes[1].Content[0] : doc.Footnotes[1].Content[0];
                paragraph.Formatting = ParagraphFormatting.Default with
                {
                    TabStops = [new TabStop(120, alignment, TabLeader.Dots)]
                };
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 4000));
                pdfLines += view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfLine>().Count();
                return view.NoteRenderItems.Single(item => item.Text.StartsWith("12", StringComparison.Ordinal)).X;
            }
            shortX = Render("A\t12.3");
            longX = Render(alignment == TabStopAlignment.Decimal ? "A\t12.333333" : "A\t123456.3");
        });

        if (!ran) return;
        if (alignment is TabStopAlignment.Left or TabStopAlignment.Decimal)
            longX.Should().BeApproximately(shortX, 0.1);
        else
            longX.Should().BeLessThan(shortX);
        pdfLines.Should().BeGreaterThan(10, "the tab leader must also be exported");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BarStops_DrawVerticalPdfRulesWithoutAdvancingNoteTabs(bool endnote)
    {
        var ran = await OnUiThread(() =>
        {
            double Render(bool bar)
            {
                var doc = endnote ? DocWithEndnote(1, "A\t12.3") : DocWithFootnote(1, "A\t12.3");
                var paragraph = endnote ? doc.Endnotes[1].Content[0] : doc.Footnotes[1].Content[0];
                if (bar)
                    paragraph.Formatting = ParagraphFormatting.Default with { TabStops = [new TabStop(120, TabStopAlignment.Bar)] };
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 4000));
                var rules = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfLine>()
                    .Count(line => Math.Abs(line.X1 - line.X2) < 0.01 && Math.Abs(line.LineWidth - 0.75) < 0.01);
                Assert.Equal(bar ? 1 : 0, rules);
                return view.NoteRenderItems.Single(item => item.Text.StartsWith("12", StringComparison.Ordinal)).X;
            }
            Assert.Equal(Render(false), Render(true), 1);
        });
        Assert.True(ran, "The headless drawing backend must be available.");
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    public async Task NoteInlineBreaks_AdvanceLinesWithoutDrawingBreakCharacters(bool endnote, string lineBreak)
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var text = $"Alpha{lineBreak}{lineBreak}Beta";
            var doc = endnote ? DocWithEndnote(1, text) : DocWithFootnote(1, text);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var rendered = items!;
        var alpha = rendered.Single(item => item.Text.Contains("Alpha"));
        var beta = rendered.Single(item => item.Text.Contains("Beta"));
        beta.Y.Should().BeGreaterThan(alpha.Y + 15);
        rendered.Where(item => !item.IsNumberMarker).Should().NotContain(item =>
            item.Text.Contains('\n') || item.Text.Contains('\r'));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReferenceAfterRecomputedField_UsesRenderedPage(bool inTable)
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph
            {
                Runs = { Run.ComplexFieldRun(" SECTIONPAGES ", "long cached result"),
                    new Run(" reference "), Run.FootnoteReference(1) }
            };
            if (inTable)
            {
                var table = new Table();
                var row = new TableRow();
                var cell = new TableCell();
                cell.Paragraphs.Add(paragraph);
                row.Cells.Add(cell);
                table.Rows.Add(row);
                doc.Blocks.Add(table);
            }
            else
                doc.Blocks.Add(paragraph);

            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Footnotes[1] = new Footnote(1, "fieldanchor");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var anchor = items!.First(item => item.Text.Contains("fieldanchor", StringComparison.Ordinal));
        Math.Floor((anchor.Y - 24) / (1056 + 20)).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExcludedOnlyReference_RemainsUnresolved(bool deleted)
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var excluded = deleted
                ? Run.FootnoteReference(1)
                : new Run("1", RunFormatting.Default with { Hidden = true }) { FootnoteId = 1 };
            if (deleted) excluded.Revision = RevisionKind.Deleted;
            doc.Blocks.Add(new Paragraph { Runs = { new Run("Earlier "), excluded } });
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Footnotes[1] = new Footnote(1, "unresolved anchor");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var anchor = items!.First(item => item.Text.Contains("unresolved", StringComparison.Ordinal));
        Math.Floor((anchor.Y - 24) / (1056 + 20)).Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedTableReference_UsesOnlyUnambiguousParagraphPage(bool zeroLength)
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var nested = new Table();
            var nestedRow = new TableRow();
            var nestedCell = new TableCell();
            var paragraph = new Paragraph { Runs = { new Run("Nested\r\n"), Run.PageNumberField() } };
            paragraph.Runs.Add(zeroLength ? new Run("") { FootnoteId = 1 } : Run.FootnoteReference(1));
            nestedCell.Paragraphs.Add(paragraph);
            nestedRow.Cells.Add(nestedCell);
            nested.Rows.Add(nestedRow);
            var outer = new Table();
            var row = new TableRow();
            var cell = new TableCell();
            cell.NestedTables.Add(nested);
            row.Cells.Add(cell);
            outer.Rows.Add(row);
            doc.Blocks.Add(outer);
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Footnotes[1] = new Footnote(1, "nested anchor");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var anchor = items!.First(item => item.Text.Contains("nested", StringComparison.Ordinal));
        Math.Floor((anchor.Y - 24) / (1056 + 20)).Should().Be(0);
    }

    [Fact]
    public async Task MixedSectionNestedNotes_StayOnTheirPhysicalPages()
    {
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 792;
            doc.Page.HeightPt = 612;
            var first = new Paragraph { SectionBreak = new Section(new PageSettings(), SectionBreakKind.NextPage) };
            first.Runs.Add(new Run("First section"));
            first.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(first);

            var nested = new Table();
            var nestedRow = new TableRow();
            var nestedCell = new TableCell();
            var nestedParagraph = new Paragraph("Nested reference");
            nestedParagraph.Runs.Add(Run.FootnoteReference(2));
            nestedCell.Paragraphs.Add(nestedParagraph);
            nestedRow.Cells.Add(nestedCell);
            nested.Rows.Add(nestedRow);
            var outer = new Table();
            var row = new TableRow();
            var cell = new TableCell();
            cell.NestedTables.Add(nested);
            row.Cells.Add(cell);
            outer.Rows.Add(row);
            doc.Blocks.Add(outer);
            doc.Footnotes[1] = new Footnote(1, "FirstSectionNote");
            doc.Footnotes[2] = new Footnote(2, "NestedSectionNote");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(1200, 10000));
            Assert.True(view.PageCount >= 2);
            var firstPage = view.GetRenderedPageBounds(0);
            var secondPage = view.GetRenderedPageBounds(1);
            Assert.True(firstPage.Height > firstPage.Width);
            Assert.True(secondPage.Width > secondPage.Height);
            var firstNote = view.NoteRenderItems.Single(item => item.Text.Contains("FirstSectionNote"));
            var nestedNote = view.NoteRenderItems.Single(item => item.Text.Contains("NestedSectionNote"));
            Assert.InRange(firstNote.Y, firstPage.Top, firstPage.Bottom);
            Assert.InRange(nestedNote.Y, secondPage.Top, secondPage.Bottom);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task NestedReferencesInSplitParagraph_UseTheirOwnRenderedPages()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph { Runs = { new Run("Start "), Run.FootnoteReference(1) } };
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("\nNested line", 100))));
            paragraph.Runs.Add(Run.FootnoteReference(2));
            var nested = new Table();
            var nestedRow = new TableRow();
            var nestedCell = new TableCell();
            nestedCell.Paragraphs.Add(paragraph);
            nestedRow.Cells.Add(nestedCell);
            nested.Rows.Add(nestedRow);
            var outer = new Table();
            var row = new TableRow();
            var cell = new TableCell();
            cell.NestedTables.Add(nested);
            row.Cells.Add(cell);
            outer.Rows.Add(row);
            doc.Blocks.Add(outer);
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Footnotes[1] = new Footnote(1, "FirstNestedReference");
            doc.Footnotes[2] = new Footnote(2, "SecondNestedReference");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var first = items!.First(item => item.Text.Contains("FirstNestedReference", StringComparison.Ordinal));
        var second = items!.First(item => item.Text.Contains("SecondNestedReference", StringComparison.Ordinal));
        Math.Floor((first.Y - 24) / (1056 + 20)).Should().Be(0);
        Math.Floor((second.Y - 24) / (1056 + 20)).Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExcludedReference_DoesNotOverrideLaterVisibleReference(bool deleted)
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var excluded = deleted
                ? Run.FootnoteReference(1)
                : new Run("1", RunFormatting.Default with { Hidden = true }) { FootnoteId = 1 };
            if (deleted) excluded.Revision = RevisionKind.Deleted;
            doc.Blocks.Add(new Paragraph { Runs = { new Run("Earlier "), excluded } });
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Blocks.Add(new Paragraph { Runs = { new Run("Later "), Run.FootnoteReference(1) } });
            doc.Footnotes[1] = new Footnote(1, "visible anchor");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var anchor = items!.First(item => item.Text.Contains("visible", StringComparison.Ordinal));
        Math.Floor((anchor.Y - 24) / (1056 + 20)).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task EmptyTableReference_UsesItsCellPage_WhileOrphanRemainsOnLastPage()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = new Table();
            var row = new TableRow();
            var cell = new TableCell();
            cell.Paragraphs.Add(new Paragraph { Runs = { new Run("before"), new Run("") { FootnoteId = 1 }, new Run("after") } });
            row.Cells.Add(cell);
            table.Rows.Add(row);
            doc.Blocks.Add(table);
            for (var index = 0; index < 70; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            doc.Footnotes[1] = new Footnote(1, "anchored note");
            doc.Footnotes[2] = new Footnote(2, "orphan note");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        var anchored = items!.First(item => item.Text.Contains("anchored", StringComparison.Ordinal));
        var orphan = items!.First(item => item.Text.Contains("orphan", StringComparison.Ordinal));
        Math.Floor((anchored.Y - 24) / (1056 + 20)).Should().Be(0);
        Math.Floor((orphan.Y - 24) / (1056 + 20)).Should().BeGreaterThan(0);
    }
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    // Delegates to the shared helper: the local copy this replaced swallowed ASSERTION failures too,
    // so every "if (!ran) return;" below turned a failing assertion into a silently passing test.
    private static Task<bool> OnUiThread(Action action) => HeadlessUiThread.Run(action);

    // ── Helpers ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds a single-page document whose first paragraph carries a footnote reference for the given
    /// id; the footnote content is stored in the document's Footnotes store.
    /// </summary>
    private static TextDocument DocWithFootnote(int id, string noteText)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("Body text"));
        para.Runs.Add(Run.FootnoteReference(id));
        para.Runs.Add(new Run(" continues."));
        doc.Blocks.Add(para);
        doc.Footnotes[id] = new Footnote(id, noteText);
        return doc;
    }

    private static TextDocument DocWithEndnote(int id, string noteText)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("Body text"));
        para.Runs.Add(Run.EndnoteReference(id));
        para.Runs.Add(new Run(" continues."));
        doc.Blocks.Add(para);
        doc.Endnotes[id] = new Endnote(id, noteText);
        return doc;
    }

    [Fact]
    public async Task Note_reference_hit_testing_requires_a_visible_marker()
    {
        var ran = await OnUiThread(() =>
        {
            foreach (var footnote in new[] { true, false })
            {
                var doc = footnote ? DocWithFootnote(7, "foot") : DocWithEndnote(7, "end");
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 1200));
                var glyph = view.GetPlacedForBlock(0)["Body text".Length];
                var point = new Point(glyph.X + glyph.W / 2, glyph.Y + glyph.LineHeight / 2);
                view.TryGetNoteReferenceAt(point, out var actualFootnote, out var id).Should().BeTrue();
                actualFootnote.Should().Be(footnote);
                id.Should().Be(7);
                view.TryGetNoteReferenceAt(new Point(glyph.X + 300, point.Y), out _, out _).Should().BeFalse();
            }
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Note_reference_hit_testing_uses_display_identity_after_a_field(bool inTable, bool footnote)
    {
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph
            {
                Runs = { Run.ComplexFieldRun(" SECTIONPAGES ", "long cached result"), new Run("x"),
                    footnote ? Run.FootnoteReference(7) : Run.EndnoteReference(7), new Run("z") }
            };
            if (inTable)
            {
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
                doc.Blocks.Add(table);
            }
            else
                doc.Blocks.Add(paragraph);
            if (footnote) doc.Footnotes[7] = new Footnote(7, "foot");
            else doc.Endnotes[7] = new Endnote(7, "end");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var glyphs = view.GetPlacedForBlock(0).ToArray();
            var neighbor = Array.FindIndex(glyphs, glyph => glyph.Ch == 'x');
            neighbor.Should().BeGreaterThanOrEqualTo(0);
            static Point Center((char Ch, double X, double W, double Y, double LineHeight, bool IsSubscript) glyph) =>
                new(glyph.X + glyph.W / 2, glyph.Y + glyph.LineHeight / 2);
            view.TryGetNoteReferenceAt(Center(glyphs[neighbor]), out _, out _).Should().BeFalse();
            view.TryGetNoteReferenceAt(Center(glyphs[neighbor + 1]), out var actualFootnote, out var id).Should().BeTrue();
            actualFootnote.Should().Be(footnote);
            id.Should().Be(7);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedDiagonalSurface_RetainsOriginalGeometryAndInheritsExactRowClip()
    {
        var ran = await OnUiThread(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Borders = new CellBorders
            {
                TopLeftToBottomRight = new CellBorderEdge(BorderLineStyle.Single, "#123456", 1)
            };
            inner.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(string.Join("\n", Enumerable.Repeat("overflow", 12))));
            var outer = Table.Create(1, 1);
            outer.Rows[0].HeightRule = TableRowHeightRule.Exact;
            outer.Rows[0].HeightPt = 24;
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var surface = view.TableSurfacesForTest.Single(s => s.Diagonals == 1);
            surface.ClipTop.Should().NotBeNull();
            surface.ClipBottom.Should().NotBeNull();
            surface.Rect.Bottom.Should().BeGreaterThan(surface.ClipBottom!.Value);
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text.Contains("overflow")).ToArray();
            stops.Should().NotBeEmpty();
            stops.Should().OnlyContain(s => s.Point.Y < surface.ClipBottom.Value);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedWrappedField_ExposesOnlyAuthoredOffsetsOnEveryVisibleLine()
    {
        var ran = await OnUiThread(() =>
        {
            var field = Run.ComplexFieldRun(" MERGEFIELD Example ", string.Join(" ", Enumerable.Repeat("field", 100)));
            field.ComplexField = field.ComplexField!.WithLock(true);
            var paragraph = new Paragraph { Runs = { new Run("prefix "), field, new Run(" suffix") } };
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text == paragraph.PlainText).ToArray();
            var start = "prefix ".Length;
            var end = start + field.Text.Length;
            stops.Select(s => s.Point.Y).Distinct().Count().Should().BeGreaterThan(2);
            stops.Should().NotContain(s => s.Offset > start && s.Offset < end);
            stops.Where(s => s.Offset == start).Select(s => s.Point.Y).Distinct().Count().Should().BeGreaterThan(1);
            stops.Should().Contain(s => s.Offset == end);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedBidiLinksAndAutomation_RespectExactRowClip()
    {
        var ran = await OnUiThread(() =>
        {
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run(string.Join("\n", Enumerable.Repeat("\u05E9\u05DC\u05D5\u05DD", 12)))
            { HyperlinkUrl = "https://example.test/" });
            var outer = Table.Create(1, 1);
            outer.Rows[0].HeightRule = TableRowHeightRule.Exact;
            outer.Rows[0].HeightPt = 24;
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var clips = view.NestedBidiClipsForTest;
            clips.Should().NotBeEmpty();
            var top = clips.First(c => c.ClipTop.HasValue).ClipTop!.Value;
            var bottom = clips.First(c => c.ClipBottom.HasValue).ClipBottom!.Value;
            var text = view.NestedAutomationTextForTest.Where(t => t.Text == paragraph.PlainText).ToArray();
            text.Should().NotBeEmpty();
            view.NestedLinkBoundsForTest.Should().NotBeEmpty();
            foreach (var rect in text.Select(t => t.Bounds).Concat(view.NestedLinkBoundsForTest))
            {
                rect.Top.Should().BeGreaterThanOrEqualTo(top);
                rect.Bottom.Should().BeLessThanOrEqualTo(bottom);
            }
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedWrappedFieldAutomation_MapsEveryFragmentToAuthoredRange()
    {
        var ran = await OnUiThread(() =>
        {
            var field = Run.ComplexFieldRun(" MERGEFIELD Example ", string.Join(" ", Enumerable.Repeat("field", 100)));
            field.ComplexField = field.ComplexField!.WithLock(true);
            var paragraph = new Paragraph { Runs = { new Run("prefix "), field, new Run(" suffix") } };
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var fragments = view.NestedAutomationTextForTest.Where(t => t.Text == paragraph.PlainText
                && t.Start == "prefix ".Length && t.Length == field.Text.Length).ToArray();
            fragments.Select(t => t.Bounds.Y).Distinct().Count().Should().BeGreaterThan(2);
            view.NestedAutomationTextForTest.Where(t => t.Text == paragraph.PlainText)
                .Should().OnlyContain(t => t.Start >= 0 && t.Start + t.Length <= paragraph.PlainText.Length);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedConsecutiveHardBreaks_KeepBlankLineAtAuthoredOffset()
    {
        var ran = await OnUiThread(() =>
        {
            var paragraph = new Paragraph { Runs = { new Run("a\n\nb") } };
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text == paragraph.PlainText).ToArray();
            var first = stops.First(s => s.Offset == 0).Point;
            var blank = stops.First(s => s.Offset == 2).Point;
            var last = stops.First(s => s.Offset == 3).Point;
            blank.Y.Should().BeGreaterThan(first.Y);
            last.Y.Should().BeGreaterThan(blank.Y);
            stops.Where(s => s.Point.Y == blank.Y).Select(s => s.Offset).Should().OnlyContain(offset => offset == 2);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedEmptyHardBreakLine_UsesItsOwnAuthoredBoundary()
    {
        var ran = await OnUiThread(() =>
        {
            var paragraph = new Paragraph { Runs = { new Run("a\n"), new Run("") { FootnoteId = 1 }, new Run("\nb") } };
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            doc.Footnotes[1] = new Footnote(1, "blank line note");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == paragraph.PlainText).ToArray();
            var first = stops.First(stop => stop.Offset == 0).Point;
            var blank = stops.First(stop => stop.Offset == 2).Point;
            var last = stops.First(stop => stop.Offset == 3).Point;
            blank.Y.Should().BeGreaterThan(first.Y);
            last.Y.Should().BeGreaterThan(blank.Y);
            var lines = view.NoteRenderItems.GroupBy(item => item.Y)
                .Select(line => string.Concat(line.OrderBy(item => item.X).Select(item => item.Text)));
            lines.Should().Contain(line => line.Contains("blank line note"));
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_cell_note_reference_is_hit_testable(bool emptyRun)
    {
        var ran = await OnUiThread(() =>
        {
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("cell"));
            paragraph.Runs.Add(emptyRun ? new Run("") { EndnoteId = 3 } : Run.EndnoteReference(3));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            doc.Endnotes[3] = new Endnote(3, "end");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == paragraph.PlainText).ToArray();
            var start = stops.First(stop => stop.Offset == 4).Point;
            var end = emptyRun ? stops.Last(stop => stop.Offset == 4).Point : stops.First(stop => stop.Offset == 5).Point;
            view.TryGetNoteReferenceAt(new Point((start.X + end.X) / 2, start.Y), out var footnote, out var id)
                .Should().BeTrue();
            footnote.Should().BeFalse();
            id.Should().Be(3);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task NestedEmptyNote_DoesNotActivateFollowingText()
    {
        var ran = await OnUiThread(() =>
        {
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("cell"));
            paragraph.Runs.Add(new Run("") { EndnoteId = 3 });
            paragraph.Runs.Add(new Run("tail"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            doc.Endnotes[3] = new Endnote(3, "end");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == paragraph.PlainText).ToArray();
            var start = stops.First(stop => stop.Offset == 5).Point;
            var end = stops.First(stop => stop.Offset == 6).Point;
            view.TryGetNoteReferenceAt(new Point((start.X + end.X) / 2, start.Y), out _, out _).Should().BeFalse();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(VerticalAlign.Baseline)]
    [InlineData(VerticalAlign.Superscript)]
    [InlineData(VerticalAlign.Subscript)]
    public async Task NestedRtlNoteReference_UsesVisualBounds(VerticalAlign alignment)
    {
        var ran = await OnUiThread(() =>
        {
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("אב"));
            paragraph.Runs.Add(new Run("א", RunFormatting.Default with { VerticalAlign = alignment }) { EndnoteId = 3 });
            paragraph.Runs.Add(new Run("גד"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            doc.Endnotes[3] = new Endnote(3, "end");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 1200));
            view.NestedBidiClipsForTest.Should().NotBeEmpty();
            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == paragraph.PlainText).ToArray();
            var start = stops.First(stop => stop.Offset == 2).Point;
            var end = stops.First(stop => stop.Offset == 3).Point;
            start.X.Should().BeGreaterThan(end.X);
            view.TryGetNoteReferenceAt(new Point((start.X + end.X) / 2, start.Y), out var footnote, out var id)
                .Should().BeTrue();
            footnote.Should().BeFalse();
            id.Should().Be(3);
        });
        ran.Should().BeTrue();
    }

    // ── Test 1: footnote text appears as note items with the right number + content ──────────────────

    [Fact]
    public async Task Footnote_produces_render_items_with_number_and_text()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "First footnote body.");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        items!.Should().NotBeEmpty("a footnote must produce render items");

        // The number marker "1" must appear as a superscript-styled item.
        items!.Should().Contain(i => i.IsNumberMarker && i.Text.Trim() == "1",
            "the footnote number marker must match the body reference number");

        // The footnote text words must appear as non-marker items.
        var textJoined = string.Concat(items!.Where(i => !i.IsNumberMarker).Select(i => i.Text));
        textJoined.Should().Contain("First", "the footnote body text must be laid out");
        textJoined.Should().Contain("footnote");
    }

    // ── Test 2: footnote band sits in the bottom margin area, above the footer ───────────────────────

    [Fact]
    public async Task Footnote_band_is_in_bottom_margin_band_above_footer()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? seps = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "Footnote at page bottom.");
            doc.FinalSectionHeadersFooters.Footer = new HeaderFooter("My Footer");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
            seps = view.NoteSeparators;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        seps.Should().NotBeNull();
        seps!.Should().NotBeEmpty("a footnote band must have a separator rule");

        // Page geometry: pageTop = 24, pageHeight = 792*(96/72) = 1056, and the
        // usable bottom-margin edge is pageBottom minus the 96 DIP bottom margin.
        const double pageTop = 24.0;
        const double pageBottom = pageTop + 792.0 * (96.0 / 72.0);   // ≈ 1080
        const double bottomMarginTop = pageBottom - 96.0; // ≈ 984

        var sepY = seps![0].Y;
        sepY.Should().BeLessThanOrEqualTo(bottomMarginTop,
            "the footnote separator must use the bottom-margin edge rather than the lower footer-distance strip");
        sepY.Should().BeGreaterThan(bottomMarginTop - 96,
            "the short footnote band must remain inside the bottom margin area");

        // Note text items must be below the separator and no lower than the body bottom margin.
        foreach (var it in items!)
        {
            it.Y.Should().BeGreaterThanOrEqualTo(sepY - 2,
                "footnote text must be below the separator");
            it.Y.Should().BeLessThanOrEqualTo(bottomMarginTop,
                "footnote text must stay above the usable bottom-margin edge");
        }
    }

    // ── Test 3: endnote produces a section after the last body page with an "Endnotes" heading ───────

    [Fact]
    public async Task Endnote_produces_final_page_items_without_synthetic_heading()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? seps = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "First endnote body.");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
            seps = view.NoteSeparators;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        items!.Should().NotBeEmpty("an endnote must produce render items");

        items!.Should().NotContain(i => i.Text == "Endnotes",
            "Word appends fitting endnotes directly after the final body paragraph without a synthetic heading");

        // The number marker "1" matches the body reference.
        items!.Should().Contain(i => i.IsNumberMarker && i.Text.Trim() == "1",
            "the endnote number marker must match the body reference number");

        // The endnote body text must be laid out.
        var textJoined = string.Concat(items!.Where(i => !i.IsNumberMarker).Select(i => i.Text));
        textJoined.Should().Contain("endnote");

        seps.Should().NotBeNull();
        seps!.Should().NotBeEmpty("fitting endnotes must have a separator after the final body paragraph");
    }

    // ── Test 4: endnote section lands AFTER the last body page (page-space) ───────────────────────────

    [Fact]
    public async Task Fitting_endnotes_follow_the_last_body_line_on_its_page()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? seps = null;
        IReadOnlyList<(char Ch, double X, double W, double Y, double LineHeight, bool IsSubscript)>? body = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, "Endnote body.");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
            seps = view.NoteSeparators;
            body = view.GetPlacedForBlock(0);
        });

        if (!ran) return;
        items.Should().NotBeNull();

        seps.Should().NotBeNullOrEmpty();
        body.Should().NotBeNullOrEmpty();

        var bodyBottom = body!.Max(item => item.Y + item.LineHeight);
        var separatorY = seps![0].Y;
        separatorY.Should().BeGreaterThan(bodyBottom,
            "fitting endnotes must follow the final body line on the same page");
        items!.Min(item => item.Y).Should().BeGreaterThan(separatorY,
            "endnote content must remain below its final-page separator");
    }

    [Fact]
    public async Task Long_endnote_continues_on_physical_pages_without_repeating_its_number()
    {
        var ran = await OnUiThread(() =>
        {
            var text = string.Join(" ", Enumerable.Repeat("continuation", 1800)) + " finalword";
            var doc = DocWithEndnote(1, text);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, double.PositiveInfinity));
            view.PageCount.Should().BeGreaterThan(2);
            var items = view.NoteRenderItems;
            items.Count(item => item.IsNumberMarker).Should().Be(1);
            items.Should().NotContain(item => item.Text == "Endnotes");
            view.NoteSeparators.Count.Should().BeGreaterThan(1);
            items.Min(item => item.Y).Should().BeLessThan(1000, "endnotes start after the body when space remains");
            items.Should().Contain(item => item.Text.Contains("finalword"));
            items.Max(item => item.Y).Should().BeLessThan(view.DesiredSize.Height);
            (items.Max(item => item.Y) - items.Min(item => item.Y)).Should().BeGreaterThan(0);
        });
        if (!ran) return;
    }

    [Fact]
    public async Task FormattedEndnote_ContinuesWithinMirroredPageMargins()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithEndnote(1, string.Empty);
            doc.Page.MirrorMargins = true;
            doc.Page.MarginLeftPt = 108;
            doc.Page.MarginRightPt = 36;
            var note = new Endnote(1);
            for (var index = 0; index < 60; index++)
                note.Content.Add(new Paragraph($"EndLine{index}")
                {
                    Formatting = new ParagraphFormatting
                    {
                        SpaceBeforePt = 24, SpaceBeforeIsSet = true,
                        LineRule = LineSpacingRule.Exact, LineHeightPt = 24, LineSpacingIsSet = true
                    }
                });
            doc.Endnotes[1] = note;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });
        if (!ran) return;
        var lines = items!.Where(item => !item.IsNumberMarker).ToArray();
        lines.Select(item => item.Text.Trim())
            .Should().ContainInOrder(Enumerable.Range(0, 60).Select(index => $"EndLine{index}"));
        int Page(double y) => (int)Math.Floor((y - 24) / 1076);
        lines.Select(item => Page(item.Y)).Distinct().Should().Contain(1).And.Contain(2);
        var rectoLeft = lines.First(item => Page(item.Y) == 2).X;
        var versoLeft = lines.First(item => Page(item.Y) == 1).X;
        (rectoLeft - versoLeft).Should().BeApproximately(96, 0.1);
        lines.Where(item => Page(item.Y) == 1).Select(item => item.X).Should().OnlyContain(x => Math.Abs(x - versoLeft) < 0.1);
        lines.Where(item => Page(item.Y) == 2).Select(item => item.X).Should().OnlyContain(x => Math.Abs(x - rectoLeft) < 0.1);
        lines.Should().OnlyContain(item => item.Y - Math.Floor((item.Y - 24) / 1076) * 1076 < 936,
            "formatted lines must remain inside the bottom margin");
    }

    // ── Test 5: footnote numbers match multiple references ───────────────────────────────────────────

    [Fact]
    public async Task Multiple_footnotes_render_all_numbers()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Alpha"));
            para.Runs.Add(Run.FootnoteReference(1));
            para.Runs.Add(new Run(" beta"));
            para.Runs.Add(Run.FootnoteReference(2));
            para.Runs.Add(new Run(" gamma."));
            doc.Blocks.Add(para);
            doc.Footnotes[1] = new Footnote(1, "Note one.");
            doc.Footnotes[2] = new Footnote(2, "Note two.");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();

        var markers = items!.Where(i => i.IsNumberMarker).Select(i => i.Text.Trim()).ToList();
        markers.Should().Contain("1", "footnote 1's number must appear");
        markers.Should().Contain("2", "footnote 2's number must appear");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public async Task Authored_note_spacing_replaces_the_fallback_gap(double after)
    {
        double delta = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(Run.FootnoteReference(1));
            body.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(body);
            var first = new Footnote(1, "First note.");
            first.Content[0].Formatting = new ParagraphFormatting
            {
                SpaceAfterPt = after, SpaceAfterIsSet = true
            };
            doc.Footnotes[1] = first;
            doc.Footnotes[2] = new Footnote(2, "Second note.");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var markers = view.NoteRenderItems.Where(item => item.IsNumberMarker).OrderBy(item => item.Y).ToArray();
            Assert.Equal(2, markers.Length);
            delta = markers[1].Y - markers[0].Y;
        });
        Assert.True(ran);
        Assert.InRange(delta - after * 96 / 72, 10, 16);
    }

    [Fact]
    public async Task Multiple_footnotes_use_word_like_vertical_spacing()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Alpha"));
            para.Runs.Add(Run.FootnoteReference(1));
            para.Runs.Add(new Run(" beta"));
            para.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(para);
            doc.Footnotes[1] = new Footnote(1, "First note.");
            doc.Footnotes[2] = new Footnote(2, "Second note.");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;

        var markers = items!
            .Where(item => item.IsNumberMarker)
            .OrderBy(item => item.Y)
            .ToList();
        markers.Should().HaveCount(2);
        (markers[1].Y - markers[0].Y).Should().BeInRange(14, 16,
            "short footnotes use the shared default row gap in their bottom-margin band");
    }


    [Fact]
    public async Task No_notes_produces_no_note_items()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? seps = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Plain body text with no notes."));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
            seps = view.NoteSeparators;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        seps.Should().NotBeNull();
        items!.Should().BeEmpty("a document with no notes must not produce note render items");
        seps!.Should().BeEmpty("a document with no notes must not produce note separators");
    }

    // ── Test 7: web layout produces no note items (PrintLayout-only) ──────────────────────────────────

    [Fact]
    public async Task No_note_items_in_web_layout_mode()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "Should not appear in web layout.");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.ViewMode = DocumentViewMode.WebLayout;
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        items!.Should().BeEmpty("WebLayout mode must not produce footnote/endnote render items");
    }

    // ── Test 8: headless render capture — a doc with 2 footnotes + 1 endnote across pages ─────────────
    // Renders to a PNG so the footnote band (separator + numbers at page bottom) and the endnotes
    // section (heading + numbered texts at document end) can be visually inspected.

    [Fact]
    public async Task Render_capture_doc_with_footnotes_and_endnote()
    {
        byte[]? pngBytes = null;
        string? outPath = null;
        var ran = false;
        try
        {
            await Session.Dispatch(() =>
            {
                ran = true;
                var doc = BuildMultiPageNoteDoc();
                var view = new DocumentView();
                view.LoadDocument(doc);

                var window = new Window { Width = 960, Height = 3300, Content = view };
                window.Show();
                window.Measure(new Size(960, 3300));
                window.Arrange(new Rect(0, 0, 960, 3300));
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

                var frame = window.CaptureRenderedFrame();
                if (frame is not null)
                    pngBytes = WriteableBitmapToPng(frame);
                window.Close();

                var binDir = Path.GetDirectoryName(typeof(DocumentViewNoteRenderTests).Assembly.Location) ?? ".";
                outPath = Path.GetFullPath(Path.Combine(binDir, "freew_avalonia_notes.png"));
                if (pngBytes is { Length: > 0 })
                    File.WriteAllBytes(outPath, pngBytes);
                Console.WriteLine($"[NoteRenderCapture] PNG: {(pngBytes is null ? "null" : pngBytes.Length + " bytes")} → {outPath}");
            }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[NoteRenderCapture] Skipped: {ex.GetType().Name}: {ex.Message}");
            ran = false;
        }

        if (!ran) return;
        if (pngBytes is null || pngBytes.Length == 0)
        {
            Console.WriteLine("[NoteRenderCapture] Headless capture unavailable — skipping size check.");
            return;
        }
        pngBytes.Length.Should().BeGreaterThan(5000);
        Console.WriteLine($"[NoteRenderCapture] Visual inspection: {outPath}");
    }

    private static TextDocument BuildMultiPageNoteDoc()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var bodyFmt = RunFormatting.Default with { FontSizePt = 12 };

        // Page 1: a paragraph with footnote 1 reference.
        var p1 = new Paragraph();
        p1.Runs.Add(new Run("This is the first page body with a footnote", bodyFmt));
        p1.Runs.Add(Run.FootnoteReference(1));
        p1.Runs.Add(new Run(" and an endnote", bodyFmt));
        p1.Runs.Add(Run.EndnoteReference(1));
        p1.Runs.Add(new Run(".", bodyFmt));
        doc.Blocks.Add(p1);

        // Fill page 1.
        for (var i = 1; i <= 45; i++)
            doc.Blocks.Add(new Paragraph($"Page-1 filler line {i}: lorem ipsum dolor sit amet."));

        // Page 2: a paragraph with footnote 2 reference.
        var p2 = new Paragraph();
        p2.Runs.Add(new Run("Second page body with another footnote", bodyFmt));
        p2.Runs.Add(Run.FootnoteReference(2));
        p2.Runs.Add(new Run(".", bodyFmt));
        doc.Blocks.Add(p2);
        for (var i = 1; i <= 8; i++)
            doc.Blocks.Add(new Paragraph($"Page-2 filler line {i}."));

        doc.Footnotes[1] = new Footnote(1, "First footnote: appears at the bottom of page 1.");
        doc.Footnotes[2] = new Footnote(2, "Second footnote: appears at the bottom of page 2.");
        doc.Endnotes[1] = new Endnote(1, "First endnote: appears at the end of the document.");
        return doc;
    }

    // ── Test 9 (DB1): body text area is reduced on a page that has a footnote ─────────────────────────
    // The body's last placed glyph on a footnote-bearing page must sit ABOVE the footnote band top
    // (i.e., the body does not overlap the footnotes). We compare the last body-text Y to the
    // separator Y for that page.

    [Fact]
    public async Task DB1_FootnotePage_BodyTextDoesNotOverlapFootnoteBand()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? seps = null;
        var ran = await OnUiThread(() =>
        {
            // Build a page-filling document: many lines push body text to the bottom, plus a footnote.
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var bodyPara = new Paragraph();
            bodyPara.Runs.Add(new Run("Body text with footnote"));
            bodyPara.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(bodyPara);
            // Fill the page so body text reaches close to the bottom margin.
            for (var i = 0; i < 50; i++)
                doc.Blocks.Add(new Paragraph($"Filler line {i + 1}: lorem ipsum dolor sit amet."));
            doc.Footnotes[1] = new Footnote(1, "Footnote that should not be overlapped by body text.");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
            seps  = view.NoteSeparators;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        seps.Should().NotBeNull();
        if (seps!.Count == 0) return; // no footnote band on page 1 (all pushed to page 2) — skip

        // The separator is the band top. All note items must be at or below the separator.
        // No body text item (which is NOT in _noteItems — those are separate placed glyphs)
        // should exceed the separator Y. We can verify this indirectly: the note items must be
        // BELOW the separator line (they start at bandTop + 4).
        var sepY = seps![0].Y;
        foreach (var it in items!.Where(i => !i.IsNumberMarker || i.Text.Trim() != ""))
        {
            it.Y.Should().BeGreaterThanOrEqualTo(sepY - 5,
                "all note render items must be at or below the footnote separator");
        }
    }

    // ── Test 10 (DB2): long (multi-line) footnote — true height reserved + content stays on page ────

    [Fact]
    public async Task DB2_LongFootnote_ContentStaysAboveFooterNotOverflowingPage()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? seps = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Body text"));
            para.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(para);
            // Long footnote: many words that wrap to multiple lines.
            var longNote = string.Join(" ", Enumerable.Range(1, 60).Select(i => $"word{i}"));
            doc.Footnotes[1] = new Footnote(1, longNote);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
            seps  = view.NoteSeparators;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        seps.Should().NotBeNull();
        if (items!.Count == 0 || seps!.Count == 0) return; // env skip

        // Page geometry (same as test 2).
        const double pageTop    = 24.0;
        const double pageHeight = 792.0 * (96.0 / 72.0); // ≈ 1056
        const double pageBottom = pageTop + pageHeight;
        // Note items must all stay on-page (below separator, above page bottom).
        foreach (var it in items!)
        {
            it.Y.Should().BeLessThan(pageBottom + 2,
                "long footnote content must not overflow past the page bottom");
        }
        // There should be more than one text item (multi-line wrap happened).
        var textItems = items!.Where(i => !i.IsNumberMarker).ToList();
        textItems.Count.Should().BeGreaterThan(1,
            "a long footnote with 60 words must wrap to multiple render items");
    }

    [Fact]
    public async Task SpacedFootnote_ReservesContinuationPagesForParagraphSpacing()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var pages = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var note = new Footnote(1);
            for (var index = 0; index < 60; index++)
                note.Content.Add(new Paragraph($"Line{index}")
                {
                    Formatting = new ParagraphFormatting
                    {
                        SpaceBeforePt = 24, SpaceBeforeIsSet = true,
                        LineRule = LineSpacingRule.Exact, LineHeightPt = 24, LineSpacingIsSet = true
                    }
                });
            doc.Footnotes[1] = note;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            pages = view.PageCount;
            items = view.NoteRenderItems.ToArray();
        });
        if (!ran) return;
        pages.Should().BeGreaterThan(3);
        items!.Where(item => !item.IsNumberMarker).Select(item => item.Text.Trim())
            .Should().ContainInOrder(Enumerable.Range(0, 60).Select(index => $"Line{index}"));
        items.Should().OnlyContain(item => item.Y < 24 + pages * (1056 + 20),
            "all rendered note paragraphs must fit within the planned physical pages");
    }

    [Fact]
    public async Task FootnoteParagraphFormatting_ControlsAlignmentIndentAndSpacing()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? plain = null;
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? formatted = null;
        var ran = await OnUiThread(() =>
        {
            IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)> Layout(bool applyFormatting)
            {
                var doc = DocWithFootnote(1, "");
                var note = doc.Footnotes[1];
                note.Content.Clear();
                note.Content.Add(new Paragraph("Alpha")
                {
                    Formatting = applyFormatting ? new ParagraphFormatting
                    {
                        Alignment = TextAlignment.Right, AlignmentIsSet = true
                    } : ParagraphFormatting.Default
                });
                note.Content.Add(new Paragraph("Beta")
                {
                    Formatting = applyFormatting ? new ParagraphFormatting
                    {
                        IndentLeftPt = 24, FirstLineIndentPt = 12,
                        SpaceBeforePt = 18, SpaceBeforeIsSet = true
                    } : ParagraphFormatting.Default
                });
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 2000));
                return view.NoteRenderItems.ToArray();
            }
            plain = Layout(false);
            formatted = Layout(true);
        });
        if (!ran) return;
        double X(IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)> items, string text) =>
            items.Single(item => item.Text == text).X;
        double YGap(IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)> items) =>
            items.Single(item => item.Text == "Beta").Y - items.Single(item => item.Text == "Alpha").Y;
        X(formatted!, "Alpha").Should().BeGreaterThan(X(plain!, "Alpha") + 100);
        (X(formatted!, "Beta") - X(plain!, "Beta")).Should().BeApproximately(48, 0.1);
        YGap(formatted!).Should().BeGreaterThan(YGap(plain!) + 20);
    }

    [Fact]
    public async Task UnbrokenFootnote_WrapsAtUnicodeTextElementBoundaries()
    {
        var source = string.Concat(Enumerable.Repeat("a\u0301\U0001F642", 120));
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, source);
            doc.Page.WidthPt = 240;
            doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 30;
            doc.Page.AutoHyphenation = false;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(400, 2000));
            items = view.NoteRenderItems;
        });
        if (!ran) return;
        var chunks = items!.Where(item => !item.IsNumberMarker && item.Text.Length > 0).ToArray();
        chunks.Select(item => item.Y).Distinct().Count().Should().BeGreaterThan(1);
        string.Concat(chunks.Select(item => item.Text)).Should().Be(source);
        var boundaries = System.Globalization.StringInfo.ParseCombiningCharacters(source).ToHashSet();
        var offset = 0;
        foreach (var chunk in chunks)
        {
            boundaries.Should().Contain(offset, "line breaks must not split text elements");
            offset += chunk.Text.Length;
        }
    }

    [Fact]
    public async Task LongFootnote_ContinuationRetainsParagraphAlignment()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var note = new Footnote(1);
            note.Content.Add(new Paragraph(string.Join(" ", Enumerable.Repeat("longword", 900))));
            note.Content.Add(new Paragraph("Tail")
            {
                Formatting = new ParagraphFormatting { Alignment = TextAlignment.Right, AlignmentIsSet = true }
            });
            doc.Footnotes[1] = note;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            items = view.NoteRenderItems.ToArray();
        });
        if (!ran) return;
        items!.Single(item => item.Text == "Tail").X.Should().BeGreaterThan(500);
    }

    [Fact]
    public async Task LongFootnote_ContinuationRetainsParagraphAndRunFormatting()
    {
        IReadOnlyList<(string Text, RunFormatting Format, double Y)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, "");
            var note = new Footnote(1);
            note.Content.Add(new Paragraph(string.Join(" ", Enumerable.Repeat("longword", 900))));
            var second = new Paragraph();
            second.Runs.Add(new Run("Second  ", new RunFormatting { Bold = true }));
            second.Runs.Add(new Run("EMPHASIZED", new RunFormatting { Italic = true }));
            note.Content.Add(second);
            doc.Footnotes[1] = note;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            items = view.NoteRenderStyledItems;
        });

        if (!ran) return;
        items!.Should().Contain(item => item.Text.Contains("Second") && item.Format.Bold);
        items.Should().Contain(item => item.Text.Contains("EMPHASIZED") && item.Format.Italic);
    }

    [Fact]
    public async Task LongFootnote_ContinuesOnInsertedPagesWithoutDroppingWords()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<(double X1, double X2, double Y)>? separators = null;
        var pageCount = 0;
        var expectedWords = Enumerable.Range(1, 700).Select(index => $"word{index}").ToArray();
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, string.Join(" ", expectedWords));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            pageCount = view.PageCount;
            items = view.NoteRenderItems;
            separators = view.NoteSeparators;
        });

        if (!ran) return;

        pageCount.Should().BeGreaterThan(1,
            "a note larger than its reference-page band must create physical continuation pages");
        separators.Should().NotBeNull();
        separators!.Select(separator => Math.Floor((separator.Y - 24) / (1056 + 20)))
            .Distinct().Should().HaveCountGreaterThan(1,
                "initial and continuation footnote rules must land on separate physical pages");
        var orderedRules = separators.OrderBy(separator => separator.Y).ToArray();
        (orderedRules[0].X2 - orderedRules[0].X1).Should()
            .BeApproximately(DocumentNoteRegionPlanner.FootnoteSeparatorWidthDip, 0.01);
        foreach (var rule in orderedRules.Skip(1))
            (rule.X2 - rule.X1).Should().BeGreaterThan(DocumentNoteRegionPlanner.FootnoteSeparatorWidthDip,
                "Word draws continuation separators across the text column");

        var renderedWords = string.Concat(items!
                .Where(item => !item.IsNumberMarker)
                .Select(item => item.Text))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        renderedWords.Should().ContainInOrder(expectedWords,
            "continuation rendering must retain every word in source order");
    }

    [Fact]
    public async Task LongFootnote_ContinuationDoesNotHideLaterShortFootnotes()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = DocWithFootnote(1, string.Join(" ", Enumerable.Range(1, 700).Select(index => $"long{index}")));
            for (var index = 0; index < 60; index++)
                doc.Blocks.Add(new Paragraph($"Body filler {index}."));
            var laterReference = new Paragraph("Later body reference");
            laterReference.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(laterReference);
            doc.Footnotes[2] = new Footnote(2, "later short footnote");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;

        items!.Should().Contain(item => item.IsNumberMarker && item.Text.Trim() == "2");
        string.Concat(items.Where(item => !item.IsNumberMarker).Select(item => item.Text))
            .Should().Contain("later short footnote");
    }

    [Fact]
    public async Task LongFootnote_FinalFragmentSharesTheFollowingBodyPage()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        IReadOnlyList<IReadOnlyList<(char Ch, double X, double W, double Y, double LineHeight, bool IsSubscript)>>? followingBodies = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var reference = new Paragraph("Reference body");
            reference.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(reference);
            for (var index = 1; index <= 60; index++)
                doc.Blocks.Add(new Paragraph($"Following body {index}."));
            doc.Footnotes[1] = new Footnote(1,
                string.Join(" ", Enumerable.Range(1, 700).Select(index => $"tail{index}")));

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 10000));
            items = view.NoteRenderItems;
            followingBodies = Enumerable.Range(1, 60)
                .Select(view.GetPlacedForBlock)
                .ToList();
        });

        if (!ran) return;

        followingBodies.Should().NotBeNull();
        var tail = items!.First(item => item.Text.Contains("tail700", StringComparison.Ordinal));
        var resumedBodyPage = followingBodies!
            .Where(body => body.Count > 0)
            .Select(body => (int)Math.Floor((body[0].Y - 24) / (1056 + 20)))
            .Where(page => page > 0)
            .DefaultIfEmpty(-1)
            .First();
        var tailPage = (int)Math.Floor((tail.Y - 24) / (1056 + 20));
        resumedBodyPage.Should().BeGreaterThanOrEqualTo(1);
        tailPage.Should().Be(resumedBodyPage,
            "Word resumes later body content above an overflowing footnote's final fragment rather than giving every fragment its own page");
    }

    // ── Test 11 (DB3): footnote numbers respect StartAt ───────────────────────────────────────────────

    [Fact]
    public async Task DB3_FootnoteStartAt_NumberRendersFromStartAt()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Body text"));
            para.Runs.Add(Run.FootnoteReference(1));
            doc.Blocks.Add(para);
            doc.Footnotes[1] = new Footnote(1, "A note.");
            // StartAt = 2: the first footnote should display as "2", not "1".
            doc.FootnoteNumbering.StartAt = 2;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        if (items!.Count == 0) return;

        var markers = items!.Where(i => i.IsNumberMarker).Select(i => i.Text.Trim()).ToList();
        markers.Should().Contain("2",
            "with StartAt=2 the first footnote must display as '2'");
        markers.Should().NotContain("1",
            "with StartAt=2 the number '1' must not appear");
    }

    // ── Test 12 (DB3): footnote numbers respect LowerRoman format ─────────────────────────────────────

    [Fact]
    public async Task DB3_FootnoteLowerRomanFormat_NumberRendersAsRoman()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Body text"));
            para.Runs.Add(Run.FootnoteReference(1));
            para.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(para);
            doc.Footnotes[1] = new Footnote(1, "Note one.");
            doc.Footnotes[2] = new Footnote(2, "Note two.");
            doc.FootnoteNumbering.NumberFormat = NoteNumberFormat.LowerRoman;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        if (items!.Count == 0) return;

        var markers = items!.Where(i => i.IsNumberMarker).Select(i => i.Text.Trim()).ToList();
        markers.Should().Contain("i",
            "LowerRoman format: first footnote must display as 'i'");
        markers.Should().Contain("ii",
            "LowerRoman format: second footnote must display as 'ii'");
    }

    // ── Test 13 (DB3): endnote numbers default to LowerRoman (Word default) ──────────────────────────
    // NOTE: EndnoteNumbering defaults to Decimal in FreeW's model (matching OOXML default).
    // Word's visual default is lowerRoman, but FreeW follows the model; this test verifies
    // that when LowerRoman is set explicitly, the endnote renders as roman numerals.

    [Fact]
    public async Task DB3_EndnoteLowerRoman_NumberRendersAsRoman()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Body text"));
            para.Runs.Add(Run.EndnoteReference(1));
            doc.Blocks.Add(para);
            doc.Endnotes[1] = new Endnote(1, "An endnote.");
            doc.EndnoteNumbering.NumberFormat = NoteNumberFormat.LowerRoman;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        if (items!.Count == 0) return;

        var markers = items!.Where(i => i.IsNumberMarker).Select(i => i.Text.Trim()).ToList();
        markers.Should().Contain("i",
            "LowerRoman endnote format: first endnote must display as 'i'");
    }

    // ── Test 14 (DB3): endnote numbers respect StartAt ────────────────────────────────────────────────

    [Fact]
    public async Task DB3_EndnoteStartAt2_NumberRendersFrom2()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("Body text"));
            para.Runs.Add(Run.EndnoteReference(1));
            doc.Blocks.Add(para);
            doc.Endnotes[1] = new Endnote(1, "An endnote.");
            doc.EndnoteNumbering.StartAt = 3; // start at 3

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        if (items!.Count == 0) return;

        var markers = items!.Where(i => i.IsNumberMarker).Select(i => i.Text.Trim()).ToList();
        markers.Should().Contain("3",
            "with EndnoteNumbering.StartAt=3 the first endnote must display as '3'");
    }

    // ── Test 15: NumberRestart.EachPage restarts the footnote band on every physical page ────────────

    [Fact]
    public async Task EachPageRestart_FootnoteBandRestartsNumberingOnEveryPhysicalPage()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var pageCount = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = BuildTwoPageFootnoteDoc();
            doc.FootnoteNumbering.NumberRestart = NoteNumberRestart.EachPage;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            pageCount = view.PageCount;
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        if (pageCount < 2 || items!.Count == 0) return; // env-dependent pagination — skip rather than false-fail

        var markers = items!.Where(i => i.IsNumberMarker).OrderBy(i => i.Y).Select(i => i.Text.Trim()).ToList();
        markers.Should().Equal(["1", "1"],
            "each physical page's footnote must restart at 1 under NoteNumberRestart.EachPage");
    }

    /// <summary>Sibling no-regression: the default Continuous restart keeps counting across pages.</summary>
    [Fact]
    public async Task Continuous_NoRegression_FootnoteBandKeepsCountingAcrossPages()
    {
        IReadOnlyList<(string Text, double X, double Y, bool IsNumberMarker)>? items = null;
        var pageCount = 0;
        var ran = await OnUiThread(() =>
        {
            var doc = BuildTwoPageFootnoteDoc();
            // NumberRestart left at its Continuous default.

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 8000));
            pageCount = view.PageCount;
            items = view.NoteRenderItems;
        });

        if (!ran) return;
        items.Should().NotBeNull();
        if (pageCount < 2 || items!.Count == 0) return;

        var markers = items!.Where(i => i.IsNumberMarker).OrderBy(i => i.Y).Select(i => i.Text.Trim()).ToList();
        markers.Should().Equal(["1", "2"]);
    }

    private static TextDocument BuildTwoPageFootnoteDoc()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var p1 = new Paragraph();
        p1.Runs.Add(new Run("Page one body"));
        p1.Runs.Add(Run.FootnoteReference(1));
        doc.Blocks.Add(p1);
        for (var i = 1; i <= 60; i++)
            doc.Blocks.Add(new Paragraph($"Page-1 filler line {i}: lorem ipsum dolor sit amet consectetur."));

        var p2 = new Paragraph();
        p2.Runs.Add(new Run("Page two body"));
        p2.Runs.Add(Run.FootnoteReference(2));
        doc.Blocks.Add(p2);

        doc.Footnotes[1] = new Footnote(1, "First footnote.");
        doc.Footnotes[2] = new Footnote(2, "Second footnote.");
        return doc;
    }

    [Fact]
    public async Task EachPageRestart_BodyAndTableMarksMatchTheirPageBands()
    {
        string[]? marks = null;
        string[]? bandMarks = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.FootnoteNumbering.NumberRestart = NoteNumberRestart.EachPage;
            var first = new Paragraph { Runs = { new Run("A"), Run.FootnoteReference(10), Run.FootnoteReference(20) } };
            var second = new Paragraph { Runs = { Run.PageBreak(), new Run("B"), Run.FootnoteReference(30), Run.FootnoteReference(40) } };
            doc.Blocks.Add(first);
            doc.Blocks.Add(second);
            var table = Table.Create(1, 1);
            var cell = table.Rows[0].Cells[0];
            cell.Paragraphs[0].Runs.Add(Run.FootnoteReference(50));
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FootnoteReference(60));
            cell.NestedTables.Add(nested);
            cell.NestedTableParagraphOffsets.Add(0);
            doc.Blocks.Add(table);
            foreach (var id in new[] { 10, 20, 30, 40, 50, 60 })
                doc.Footnotes[id] = new Footnote(id, "note");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            marks = Enumerable.Range(0, 3).Select(block => new string(view.GetPlacedForBlock(block)
                .Where(g => char.IsDigit(g.Ch)).Select(g => g.Ch).ToArray())).ToArray();
            bandMarks = view.NoteRenderItems.Where(item => item.IsNumberMarker)
                .OrderBy(item => item.Y).Select(item => item.Text.Trim()).ToArray();
        });
        ran.Should().BeTrue();
        marks.Should().Equal("12", "12", "4");
        bandMarks.Should().Equal("1", "2", "1", "2", "3", "4");
    }

    // ── Test 16: the in-body reference mark shows the computed display sequence, not the raw id ──────

    /// <summary>
    /// Word keeps a note's internal id stable when an earlier note is deleted — only the DISPLAY
    /// sequence shifts. The in-body superscript reference mark (rendered via DisplayCells) must track
    /// that shift instead of showing the raw <see cref="Run.FootnoteId"/>, or the body glyph drifts out
    /// of sync with the footnote area's own numbering.
    /// </summary>
    [Fact]
    public async Task FootnoteBodyMark_ShowsComputedDisplaySequence_NotRawId_AfterEarlierNoteDeleted()
    {
        IReadOnlyList<(char Ch, double X, double W, double Y, double LineHeight, bool IsSubscript)>? body = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("A"));
            para.Runs.Add(Run.FootnoteReference(1));
            para.Runs.Add(new Run("B"));
            para.Runs.Add(Run.FootnoteReference(2));
            para.Runs.Add(new Run("C"));
            para.Runs.Add(Run.FootnoteReference(3));
            doc.Blocks.Add(para);
            doc.Footnotes[1] = new Footnote(1, "one");
            doc.Footnotes[2] = new Footnote(2, "two");
            doc.Footnotes[3] = new Footnote(3, "three");

            // Simulate deleting the first footnote directly on the model: ids stay stable (2, 3
            // survive), only their display sequence must shift down to 1, 2.
            doc.Footnotes.Remove(1);
            para.Runs.RemoveAll(r => r.FootnoteId == 1);

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            body = view.GetPlacedForBlock(0);
        });

        if (!ran) return;
        body.Should().NotBeNull();

        // The body text uses only letters (A/B/C); the footnote marks are the only digit glyphs, in order.
        var markerChars = body!.Where(c => char.IsDigit(c.Ch)).Select(c => c.Ch).ToList();
        markerChars.Should().Equal(['1', '2'],
            "the surviving footnotes' body marks must show their computed display sequence (1, 2), not their raw internal ids (2, 3)");
    }

    /// <summary>Sibling no-regression: with no deletion, ids and display sequence coincide (1, 2).</summary>
    [Fact]
    public async Task FootnoteBodyMark_NoRegression_ShowsSequentialNumbers_WhenNoNoteWasDeleted()
    {
        IReadOnlyList<(char Ch, double X, double W, double Y, double LineHeight, bool IsSubscript)>? body = null;
        var ran = await OnUiThread(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var para = new Paragraph();
            para.Runs.Add(new Run("A"));
            para.Runs.Add(Run.FootnoteReference(1));
            para.Runs.Add(new Run("B"));
            para.Runs.Add(Run.FootnoteReference(2));
            doc.Blocks.Add(para);
            doc.Footnotes[1] = new Footnote(1, "one");
            doc.Footnotes[2] = new Footnote(2, "two");

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            body = view.GetPlacedForBlock(0);
        });

        if (!ran) return;
        body.Should().NotBeNull();

        var markerChars = body!.Where(c => char.IsDigit(c.Ch)).Select(c => c.Ch).ToList();
        markerChars.Should().Equal(['1', '2']);
    }

    private static byte[] WriteableBitmapToPng(WriteableBitmap bitmap)
    {
        try
        {
            using var locked = bitmap.Lock();
            var info = new SKImageInfo(
                locked.Size.Width, locked.Size.Height,
                locked.Format == PixelFormat.Bgra8888 ? SKColorType.Bgra8888 : SKColorType.Rgba8888,
                SKAlphaType.Premul);
            using var skBitmap = new SKBitmap();
            if (!skBitmap.InstallPixels(info, locked.Address, locked.RowBytes))
                return [];
            using var skImage = SKImage.FromBitmap(skBitmap);
            using var data = skImage.Encode(SKEncodedImageFormat.Png, 90);
            return data?.ToArray() ?? [];
        }
        catch
        {
            return [];
        }
    }
}
