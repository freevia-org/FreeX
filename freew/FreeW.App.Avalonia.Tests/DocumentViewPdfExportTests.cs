using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// Paired with WPF's HeaderFooterPaginatorTests: PDF export must retain the text regions that the
/// paginated editor and print preview already show, not only the body glyph stream.
/// </summary>
public sealed class DocumentViewPdfExportTests
{
    [Fact]
    public Task BuildPdfContent_UsesAuthoredTableBorderColorsAndWidths() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(2, 1);
        table.Borders = new TableBorders
        {
            Top = new(ColorToken: "123456", WidthPt: 2),
            InsideHorizontal = new(BorderLineStyle.Single, "ABCDEF", 1)
        };
        doc.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(doc);
        var lines = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfLine>().ToArray();
        lines.Should().Contain(line => line.Color == new PdfColor(0x12, 0x34, 0x56) && Math.Abs(line.LineWidth - 2) < 0.01);
        lines.Should().Contain(line => line.Color == new PdfColor(0xAB, 0xCD, 0xEF));
        lines.Should().NotContain(line => line.Color == new PdfColor(0x9A, 0x9A, 0x9A));
    }, CancellationToken.None);

    [Fact]
    public Task ImportedApplicationDefaultLineSpacingMatchesWordMultiple() => Session.Dispatch(() =>
    {
        double LinePitch(bool applicationDefault)
        {
            var document = TextDocument.CreateEmpty();
            document.UseWordApplicationDefaultLineSpacing = applicationDefault;
            document.UseWordApplicationDefaultRunFormatting = false;
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph(string.Join(" ", Enumerable.Repeat("layout", 100))));
            var view = new DocumentView();
            view.LoadDocument(document);
            var baselines = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Select(text => text.Y).Distinct().OrderDescending().Take(2).ToArray();
            baselines.Should().HaveCount(2);
            return baselines[0] - baselines[1];
        }

        var single = LinePitch(false);
        LinePitch(true).Should().BeApproximately(single * ParagraphFormatting.Default.LineSpacing, 0.01);
    }, CancellationToken.None);

    [Fact]
    public Task PdfPreservesTrailingBlankPrintPages() => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("First page"));
        document.Blocks.Add(new Paragraph
        {
            Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
        });
        document.Blocks.Add(new Paragraph
        {
            Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
        });

        var view = new DocumentView();
        view.LoadDocument(document);
        var pdf = view.BuildPdfContent();
        view.PageCount.Should().Be(3);
        pdf.Pages.Should().HaveCount(view.PageCount);
        pdf.Pages.Skip(1).Should().OnlyContain(page => !page.Ops.OfType<PdfText>().Any());
    }, CancellationToken.None);

    [Fact]
    public Task BidiScriptRuns_UseShiftedPdfBaselines() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph { Runs = {
            new Run("א"),
            new Run("ב", RunFormatting.Default with { VerticalAlign = VerticalAlign.Superscript }),
            new Run("ג", RunFormatting.Default with { VerticalAlign = VerticalAlign.Subscript })
        } });
        var view = new DocumentView();
        view.LoadDocument(doc);
        var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
        var normal = text.Single(item => item.Text == "א");
        text.Single(item => item.Text == "ב").Y.Should().BeGreaterThan(normal.Y);
        text.Single(item => item.Text == "ג").Y.Should().BeLessThan(normal.Y);
    }, CancellationToken.None);

    [Fact]
    public async Task PdfHeadingNavigation_ExcludesInheritedHiddenCharacterText()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Styles["HiddenHeadingText"] = new DocumentStyle
            {
                Id = "HiddenHeadingText", Name = "Hidden Heading Text", Type = StyleType.Character,
                Run = new RunFormatting { Hidden = true }
            };
            var heading = new Paragraph { StyleId = "Heading1" };
            heading.Runs.Add(new Run("Public heading"));
            heading.Runs.Add(new Run(" secret") { StyleId = "HiddenHeadingText" });
            document.Blocks.Add(heading);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.BuildPdfContent().Properties!.Outlines.Select(item => item.Title)
                .Should().Equal("Public heading");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PdfHeadingNavigationIncludesTableAndNestedTableParagraphs()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Body heading") { StyleId = "Heading1" });
            document.Blocks.Add(new Paragraph("Next page")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var table = Table.Create(1, 2);
            var cellHeading = table.Rows[0].Cells[0].Paragraphs[0];
            cellHeading.StyleId = "Heading2";
            cellHeading.Runs.Clear();
            cellHeading.Runs.Add(new Run("Cell heading"));
            var nested = Table.Create(1, 1);
            var nestedHeading = nested.Rows[0].Cells[0].Paragraphs[0];
            nestedHeading.StyleId = "Heading3";
            nestedHeading.Runs.Clear();
            nestedHeading.Runs.Add(new Run("Nested heading"));
            table.Rows[0].Cells[0].NestedTables.Add(nested);
            table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
            document.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(document);
            var outlines = view.BuildPdfContent().Properties!.Outlines;
            outlines.Select(item => (item.Title, item.Level, item.PageIndex))
                .Should().Equal(("Body heading", 1, 0), ("Cell heading", 2, 1), ("Nested heading", 3, 1));
            outlines.Should().OnlyContain(item => item.X >= 0 && item.Y >= 0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PdfExportsDocumentMetadataAndHeadingNavigation()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Properties.Title = "Report";
            document.Properties.Subject = "Planning";
            document.Properties.Keywords = "alpha; beta";
            document.Properties.Language = "en-GB";
            document.Blocks.Add(new Paragraph("Opening") { StyleId = "Heading1" });
            document.Blocks.Add(new Paragraph("Body"));
            document.Blocks.Add(new Paragraph("Next")
            {
                StyleId = "Heading2",
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            pdf.Properties!.Title.Should().Be("Report");
            pdf.Properties.Subject.Should().Be("Planning");
            pdf.Properties.Keywords.Should().Be("alpha; beta");
            pdf.Properties.Language.Should().Be("en-GB");
            pdf.Properties.Outlines.Select(item => (item.Title, item.PageIndex, item.Level))
                .Should().Equal(("Opening", 0, 1), ("Next", 1, 2));
            pdf.Properties.Outlines.Should().OnlyContain(item => item.X >= 0 && item.Y >= 0);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task InternalLinksResolveToTableAndNestedTableBookmarkDestinations()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph
            {
                Runs = { new Run("Jump") { HyperlinkAnchor = "nestedTarget" } }
            });
            document.Blocks.Add(new Paragraph("Next page")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].Paragraphs[0].BookmarkNames.Add("cellTarget");
            var inner = Table.Create(1, 1);
            var target = inner.Rows[0].Cells[0].Paragraphs[0];
            target.Runs.Clear();
            target.Runs.Add(new Run("Prefix "));
            target.Runs.Add(new Run("Target", RunFormatting.Default with { Bold = true }));
            target.BookmarkNames.Add("nestedTarget");
            target.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 1, "nestedTarget"));
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);

            var view = new DocumentView();
            view.LoadDocument(document);
            var pdf = view.BuildPdfContent();
            pdf.Pages[0].LinkOverlays!.Should().Contain(link => link.DestinationName == "nestedTarget");
            var destinations = pdf.Pages.Skip(1).SelectMany(page => page.NamedDestinations ?? []).ToArray();
            destinations.Select(destination => destination.Name).Should().Contain("cellTarget").And.Contain("nestedTarget");
            var nested = destinations.Single(destination => destination.Name == "nestedTarget");
            var page = pdf.Pages.Single(page => page.NamedDestinations?.Contains(nested) == true);
            var text = page.Ops.OfType<PdfText>().First(op => op.Text.StartsWith("Target", StringComparison.Ordinal));
            nested.X.Should().BeApproximately(text.X, 0.1);
            Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(pdf)).Should().Contain("/Dest [");
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(DocumentViewMode.PrintLayout)]
    [InlineData(DocumentViewMode.WebLayout)]
    public Task PageBackground_IsFirstOnEachExportedPage_AndCanBeExcludedForPrinting(
        DocumentViewMode mode) => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Page.BackgroundColorHex = "#123456";
        var view = new DocumentView { ViewMode = mode };
        view.LoadDocument(doc);

        var exported = view.BuildPdfContent();
        exported.Pages.Should().NotBeEmpty();
        foreach (var page in exported.Pages)
        {
            var background = page.Ops[0].Should().BeOfType<PdfFillRect>().Subject;
            background.Color.Should().Be(new PdfColor(0x12, 0x34, 0x56));
            background.Width.Should().Be(page.WidthPoints);
            background.Height.Should().Be(page.HeightPoints);
        }

        view.BuildPdfContent(includePageBackground: false).Pages
            .SelectMany(page => page.Ops).OfType<PdfFillRect>()
            .Should().NotContain(rect => rect.Color == new PdfColor(0x12, 0x34, 0x56));
    }, CancellationToken.None);

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    public Task ParagraphSpacing_SuppressesOnlyContextualOrAutomaticListGaps(
        bool contextual, bool sameStyle, bool autoList, bool suppressed) => Session.Dispatch(() =>
    {
        double Gap(bool withSpacing)
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var format = ParagraphFormatting.Default with
            {
                ListKind = autoList ? ListKind.Bullet : ListKind.None,
                ContextualSpacing = contextual,
                SpaceBeforeIsSet = true, SpaceAfterIsSet = true,
                SpaceBeforePt = withSpacing ? 24 : 0, SpaceAfterPt = withSpacing ? 18 : 0,
                BeforeAutoSpacing = autoList, AfterAutoSpacing = autoList
            };
            doc.Blocks.Add(new Paragraph("A") { StyleId = "StyleA", Formatting = format });
            doc.Blocks.Add(new Paragraph("B") { StyleId = sameStyle ? "StyleA" : "StyleB", Formatting = format });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            return text.Single(item => item.Text == "A").Y - text.Single(item => item.Text == "B").Y;
        }

        (Gap(true) - Gap(false)).Should().BeApproximately(suppressed ? 0 : 24, 0.5);
    }, CancellationToken.None);

    [Theory]
    [InlineData(30, 12, 30)]
    [InlineData(12, 30, 30)]
    [InlineData(0, 15, 15)]
    [InlineData(15, 0, 15)]
    public Task AdjacentParagraphs_UseTheLargerSpacing(double after, double before, double expected) => Session.Dispatch(() =>
    {
        double Gap(double firstAfter, double secondBefore)
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("A") { Formatting = ParagraphFormatting.Default with
                { SpaceAfterPt = firstAfter, SpaceAfterIsSet = true } });
            doc.Blocks.Add(new Paragraph("B") { Formatting = ParagraphFormatting.Default with
                { SpaceBeforePt = secondBefore, SpaceBeforeIsSet = true } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            return text.Single(item => item.Text == "A").Y - text.Single(item => item.Text == "B").Y;
        }

        (Gap(after, before) - Gap(0, 0)).Should().BeApproximately(expected, 0.5);
    }, CancellationToken.None);

    [Fact]
    public Task ImportedList_UsesNumberingIndentAndHangingMarkerStop() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("X")
        {
            Formatting = ParagraphFormatting.Default with
            {
                ListKind = ListKind.Number, ListLevelIndentLeftPt = 72,
                ListLevelFirstLineIndentPt = -54
            }
        });
        var view = new DocumentView();
        view.LoadDocument(doc);
        var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
        var marker = text.Single(item => item.Text == "1.");
        var body = text.Single(item => item.Text == "X");
        (body.X - marker.X).Should().BeApproximately(54, 0.5);
        body.X.Should().BeApproximately(doc.Page.MarginLeftPt + 72, 0.5);
    }, CancellationToken.None);

    [Theory]
    [InlineData(DocumentViewMode.WebLayout)]
    [InlineData(DocumentViewMode.Draft)]
    public Task BuildPdfContent_PreservesReviewPolicyWhenReprojecting(DocumentViewMode mode) => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph
        {
            Runs =
            {
                new Run("Visible "),
                new Run("SECRET") { Revision = RevisionKind.Deleted },
                new Run("INSERTED") { Revision = RevisionKind.Inserted }
            }
        });
        var view = new DocumentView { ViewMode = mode };
        view.LoadDocument(doc);
        string Text() => string.Concat(FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops))
            .OfType<PdfText>().Select(text => text.Text));

        view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
        Text().Should().Contain("INSERTED").And.NotContain("SECRET");
        view.ApplyDisplayForReview(ReviewDisplayMode.Original);
        Text().Should().Contain("SECRET").And.NotContain("INSERTED");
        view.ApplyDisplayForReview(ReviewDisplayMode.AllMarkup);
        Text().Should().Contain("SECRET").And.Contain("INSERTED");
    }, CancellationToken.None);

    [Fact]
    public Task DeletedListParagraph_CollapsesOnlyInFinalView() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var deleted = new Paragraph { MarkRevision = RevisionKind.Deleted };
        deleted.Runs.Add(new Run("Deleted") { Revision = RevisionKind.Deleted });
        deleted.Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number };
        doc.Blocks.Add(deleted);
        doc.Blocks.Add(new Paragraph("X"));
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.ApplyDisplayForReview(ReviewDisplayMode.NoMarkup);
        var finalY = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .Single(item => item.Text == "X").Y;
        view.ApplyDisplayForReview(ReviewDisplayMode.AllMarkup);
        view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .Single(item => item.Text == "X").Y.Should().BeLessThan(finalY);
    }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RendersPreservedDrawingPreviewWithoutReplacingTheDrawing() =>
        Session.Dispatch(() =>
        {
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
            var drawing = new PreservedDrawing("<w:drawing />", []);
            var run = Run.FromPreservedDrawing(drawing);
            run.PreservedDrawingPreview = new InlineImage(png, 144, 72);
            var paragraph = new Paragraph { Runs = { new Run("Before"), run, new Run("After") } };
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            var image = ops.OfType<PdfImage>().Should().ContainSingle().Subject;
            image.Width.Should().BeApproximately(144, 0.1);
            image.Height.Should().BeApproximately(72, 0.1);
            ops.OfType<PdfText>().Select(text => text.Text).Should().Contain("Before").And.Contain("After");
            run.PreservedDrawing.Should().BeSameAs(drawing);
            run.Image.Should().BeNull();
        }, CancellationToken.None);

    [Fact]
    public Task NestedTableLinks_AreStyledHitTestedAndExported() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var inner = Table.Create(1, 1);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("A") { HyperlinkUrl = "https://example.test/", HyperlinkTooltip = "Visit" });
            paragraph.Runs.Add(new Run("B") { HyperlinkAnchor = "Details" });
            paragraph.Runs.Add(new Run("C"));
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var links = view.BuildPdfContent().Pages.SelectMany(page => page.LinkOverlays ?? []).ToArray();
            links.Should().ContainSingle(link => link.Uri == "https://example.test/" && link.Tooltip == "Visit");
            links.Should().ContainSingle(link => link.DestinationName == "Details");
            links.Should().HaveCount(2);
            var marker = view.LayoutMarkersForTest.Single(item => item.Text == "A");
            marker.Fmt.Underline.Should().BeTrue();
            marker.Fmt.ColorHex.Should().Be("#0563C1");
            var hitTest = typeof(DocumentView).GetMethod("TryHitTestHyperlink",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            object?[] hit = [new Point(marker.X + 1, marker.Y + 1), null];
            ((bool)hitTest.Invoke(view, hit)!).Should().BeTrue();
            var url = hit[1]!.GetType().GetProperty("Url")!.GetValue(hit[1]);
            url.Should().Be("https://example.test/");
            var plain = view.LayoutMarkersForTest.Single(item => item.Text == "C");
            hit = [new Point(plain.X + 1, plain.Y + 1), null];
            ((bool)hitTest.Invoke(view, hit)!).Should().BeFalse();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExactRowClipsGeneratedHyphensAndLinkOverlays() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 100;
            doc.Page.HeightPt = 300;
            doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 20;
            doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 20;
            doc.Page.AutoHyphenation = true;
            var table = Table.Create(1, 1);
            table.Rows[0].HeightPt = 18;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("characteristically", RunFormatting.Default with { FontSizePt = 24 })
            {
                HyperlinkUrl = "https://example.test/"
            });
            table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.AutomaticHyphenGlyphs.Should().NotBeEmpty();
            var hyphens = (System.Collections.IEnumerable)typeof(DocumentView)
                .GetField("_automaticHyphenGlyphs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(view)!;
            var hyphenClips = hyphens.Cast<object>().Select(glyph =>
                ((double Top, double Bottom)?)glyph.GetType().GetProperty("PaintClip")!.GetValue(glyph)).ToArray();
            hyphenClips.Should().OnlyContain(clip => clip.HasValue);
            hyphenClips.Should().Contain(clip => clip!.Value.Bottom <= 0,
                "hyphens on later lines must have no visible paint area");
            var page = view.BuildPdfContent().Pages.Single();
            var clips = page.Ops.OfType<PdfClipGroup>().ToArray();
            clips.SelectMany(clip => clip.Ops).OfType<PdfText>()
                .Should().Contain(text => text.Text.Contains('-'));
            page.Ops.OfType<PdfText>().Should().NotContain(text => text.Text.Contains('-'));
            var links = page.LinkOverlays!.ToArray();
            links.Should().NotBeEmpty();
            var top = doc.Page.HeightPt - (clips[0].Y + clips[0].Height);
            var bottom = doc.Page.HeightPt - clips[0].Y;
            links.Should().OnlyContain(link => link.Y >= top - 0.001 && link.Y + link.Height <= bottom + 0.001);
            paragraph.PlainText.Should().Be("characteristically");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExactRowClipsUseOwningSectionWidth() =>
        Session.Dispatch(() =>
        {
            foreach (var (firstWidth, finalWidth) in new[] { (800d, 400d), (400d, 800d) })
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = finalWidth;
                var firstPage = new PageSettings { WidthPt = firstWidth, HeightPt = 600 };
                var table = Table.Create(1, 1);
                table.Rows[0].HeightPt = 8;
                table.Rows[0].HeightRule = TableRowHeightRule.Exact;
                table.Rows[0].Cells[0] = new TableCell("first\nsecond");
                doc.Blocks.Add(table);
                doc.Blocks.Add(new Paragraph("Section end")
                {
                    SectionBreak = new Section(firstPage, SectionBreakKind.NextPage)
                });
                doc.Blocks.Add(new Paragraph("Final section"));
                var view = new DocumentView();
                view.LoadDocument(doc);
                var pages = view.BuildPdfContent().Pages;
                pages.Count.Should().BeGreaterThanOrEqualTo(2);
                var clips = pages[0].Ops.OfType<PdfClipGroup>()
                    .Where(clip => clip.Ops.OfType<PdfText>().Any()).ToArray();
                clips.Should().NotBeEmpty();
                clips.Should().OnlyContain(clip => Math.Abs(clip.Width - firstWidth) < 0.001);
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ClipsExactRowTextButNotAtLeastText() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(2, 1);
            table.Rows[0].HeightPt = 8;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            table.Rows[0].Cells[0] = new TableCell("first\nsecond\nthird");
            table.Rows[1].HeightPt = 8;
            table.Rows[1].HeightRule = TableRowHeightRule.AtLeast;
            table.Rows[1].Cells[0] = new TableCell("growing\nrow");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var clips = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfClipGroup>().ToArray();
            clips.Should().NotBeEmpty();
            clips.Should().OnlyContain(clip => clip.Height <= 8);
            clips.SelectMany(clip => clip.Ops).OfType<PdfText>().Should().NotBeEmpty();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_DiagonalWavePreservesOpacity() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Borders = new CellBorders
            {
                TopLeftToBottomRight = new CellBorderEdge(BorderLineStyle.Wave, "#123456", 1),
                TopRightToBottomLeft = new CellBorderEdge(BorderLineStyle.Single, "#ABCDEF", 1)
            };
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            var wave = ops.OfType<PdfOpacityGroup>().Single();
            wave.Opacity.Should().Be(TableCellBorderVisualPlanner.WaveStrokeOpacity);
            wave.Ops.OfType<PdfLine>().Should().NotBeEmpty().And.OnlyContain(line => line.Color == new PdfColor(0x12, 0x34, 0x56));
            ops.OfType<PdfLine>().Should().Contain(line => line.Color == new PdfColor(0xAB, 0xCD, 0xEF));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsBothDiagonalsAcrossMergedCell() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(2, 1);
            table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
            table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
            table.Rows[0].Cells[0].Borders = new CellBorders
            {
                TopLeftToBottomRight = new CellBorderEdge(BorderLineStyle.Single, "#123456", 1.5),
                TopRightToBottomLeft = new CellBorderEdge(BorderLineStyle.Double, "#ABCDEF", 1)
            };
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var lines = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfLine>().ToArray();
            var down = lines.Single(line => line.Color == new PdfColor(0x12, 0x34, 0x56));
            down.X2.Should().BeGreaterThan(down.X1);
            down.Y2.Should().BeLessThan(down.Y1);
            lines.Where(line => line.Color == new PdfColor(0xAB, 0xCD, 0xEF))
                .Should().HaveCount(2).And.OnlyContain(line => line.X2 < line.X1 && line.Y2 < line.Y1);
        }, CancellationToken.None);

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(DropCapPosition.Dropped)]
    [InlineData(DropCapPosition.InMargin)]
    public Task BuildPdfContent_PositionsDropCapOutsideTheBodyFlow(DropCapPosition position) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph("Alpha " + string.Join(" ", Enumerable.Repeat("body", 100)));
            DropCap.ApplyDropCap(paragraph, position);
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var cap = text.Single(op => op.Text == "A" && op.FontSize == DropCap.DefaultSizePt);
            var body = text.First(op => op.Text.StartsWith("lpha", StringComparison.Ordinal));
            cap.X.Should().BeLessThan(body.X);
            var bodyLines = text.Where(op => op.FontSize == body.FontSize).Select(op => op.Y).Distinct().OrderDescending().ToArray();
            bodyLines.Should().HaveCountGreaterThan(3);
            (bodyLines[0] - bodyLines[1]).Should().BeLessThan(30,
                "the enlarged cap must not increase the first body line's height");
            if (position == DropCapPosition.InMargin)
            {
                cap.X.Should().BeLessThan(document.Page.MarginLeftPt);
                body.X.Should().BeApproximately(document.Page.MarginLeftPt, 1);
            }
            else
            {
                cap.X.Should().BeApproximately(document.Page.MarginLeftPt, 1);
                body.X.Should().BeGreaterThan(document.Page.MarginLeftPt);
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsEquationsInContinuedNotes() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(Run.FootnoteReference(1));
            body.Runs.Add(Run.EndnoteReference(2));
            document.Blocks.Add(body);

            var footnote = new Footnote(1);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(string.Join(" ", Enumerable.Range(1, 700).Select(i => $"word{i}")) + " "));
            paragraph.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("a", "b")])));
            footnote.Content.Add(paragraph);
            document.Footnotes[1] = footnote;
            var endnote = new Endnote(2);
            var endParagraph = new Paragraph();
            endParagraph.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("c", "d")])));
            endnote.Content.Add(endParagraph);
            document.Endnotes[2] = endnote;

            var view = new DocumentView();
            view.LoadDocument(document);
            var pdf = view.BuildPdfContent();
            pdf.Pages.Count.Should().BeGreaterThan(1);
            var ops = FlattenPdfOps(pdf.Pages.SelectMany(page => page.Ops)).ToArray();
            var text = ops.OfType<PdfText>().Select(op => op.Text).ToArray();
            foreach (var part in new[] { "a", "b", "c", "d" })
                text.Should().Contain(part);
            text.Should().NotContain(part => part.Contains('\uFFFC'));
            ops.OfType<PdfLine>().Should().HaveCountGreaterThanOrEqualTo(2);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesFormattingAcrossNoteContinuation() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(Run.FootnoteReference(1));
            body.Runs.Add(Run.EndnoteReference(2));
            document.Blocks.Add(body);

            var note = new Footnote(1);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(string.Join(" ", Enumerable.Range(1, 700).Select(i => $"word{i}")) + " "));
            paragraph.Runs.Add(new Run("boldtail", RunFormatting.Default with { Bold = true, ColorHex = "#AA1122" }));
            note.Content.Add(paragraph);
            document.Footnotes[1] = note;
            var endnote = new Endnote(2);
            var endParagraph = new Paragraph();
            endParagraph.Runs.Add(new Run("italictail", RunFormatting.Default with { Italic = true }));
            endnote.Content.Add(endParagraph);
            document.Endnotes[2] = endnote;

            var view = new DocumentView();
            view.LoadDocument(document);
            var pdf = view.BuildPdfContent();
            pdf.Pages.Count.Should().BeGreaterThan(1);
            var text = pdf.Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            text.Should().Contain(op => op.Text.Contains("boldtail") && op.Face == PdfFontFace.Bold
                && op.Color == new PdfColor(0xAA, 0x11, 0x22));
            text.Should().Contain(op => op.Text.Contains("italictail") && op.Face == PdfFontFace.Italic);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsHeaderAndFooterEquationsAsGeometry() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            var header = new HeaderFooter();
            var headerParagraph = new Paragraph();
            headerParagraph.Runs.Add(new Run("Header\t"));
            headerParagraph.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("a", "b")])));
            header.Paragraphs.Add(headerParagraph);
            document.FinalSectionHeadersFooters.Header = header;
            var footer = new HeaderFooter();
            var footerParagraph = new Paragraph();
            footerParagraph.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("c", "d")])));
            footer.Paragraphs.Add(footerParagraph);
            document.FinalSectionHeadersFooters.Footer = footer;

            var view = new DocumentView();
            view.LoadDocument(document);
            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            var text = ops.OfType<PdfText>().Select(op => op.Text).ToArray();
            foreach (var part in new[] { "a", "b", "c", "d" })
                text.Should().Contain(part);
            ops.OfType<PdfLine>().Should().HaveCountGreaterThanOrEqualTo(2);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsFractionGeometryInBodyAndNestedCells() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var equation = new Equation([MathRun.Fraction("a", "b")]);
            var body = new Paragraph();
            body.Runs.Add(new Run("Before "));
            body.Runs.Add(Run.FromEquation(equation));
            body.Runs.Add(new Run(" after"));
            document.Blocks.Add(body);

            var inner = Table.Create(1, 1);
            var cellParagraph = inner.Rows[0].Cells[0].Paragraphs[0];
            cellParagraph.Runs.Clear();
            cellParagraph.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("c", "d")])));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);

            var view = new DocumentView();
            view.LoadDocument(document);
            var pdf = view.BuildPdfContent();
            var ops = FlattenPdfOps(pdf.Pages.SelectMany(page => page.Ops)).ToArray();
            var text = ops.OfType<PdfText>().Select(op => op.Text).ToArray();
            foreach (var part in new[] { "a", "b", "c", "d" })
                text.Should().Contain(part);
            text.Should().Contain("Before ");
            text.Should().Contain(" after");
            text.Should().NotContain(part => part.Contains('\uFFFC'));
            ops.OfType<PdfLine>().Should().HaveCountGreaterThanOrEqualTo(2);
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_StacksPairedScriptsAndPreservesNestedBases() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromEquation(new Equation([
                MathRun.SubSuperscript("BASE", "LOW", "HIGH"),
                MathRun.Superscript(new Equation([MathRun.Fraction("num", "den")]), Equation.FromText("power"))])));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var ops = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToArray();
            var text = ops.OfType<PdfText>().ToArray();
            var basis = text.Single(t => t.Text == "BASE");
            var lower = text.Single(t => t.Text == "LOW");
            var upper = text.Single(t => t.Text == "HIGH");
            lower.X.Should().BeApproximately(upper.X, 0.01);
            lower.Y.Should().BeLessThan(basis.Y);
            upper.Y.Should().BeGreaterThan(basis.Y);
            text.Should().Contain(t => t.Text == "num");
            text.Should().Contain(t => t.Text == "den");
            text.Should().Contain(t => t.Text == "power");
            ops.OfType<PdfLine>().Should().NotBeEmpty("the nested fraction retains its bar");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ReservesHeightForStructuredNAryOperand() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var operand = new Equation([MathRun.Fraction(
                Equation.FromText("numerator"),
                new Equation([MathRun.Fraction("innerTop", "innerBottom")]))]);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromEquation(new Equation([MathRun.NAry("\u2211", null, null, operand)])));
            doc.Blocks.Add(paragraph);
            doc.Blocks.Add(new Paragraph("Z"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).OfType<PdfText>().ToArray();
            var bottom = text.Single(t => t.Text == "innerBottom");
            var following = text.Single(t => t.Text == "Z");
            bottom.Y.Should().BeGreaterThan(following.Y, "the next paragraph must follow the entire operand");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ReservesSpaceForStructuredNAryLimits() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var upper = new Equation([MathRun.Fraction("upperNum", "upperDen")]);
            var lower = new Equation([MathRun.Fraction("lowerNum", "lowerDen")]);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromEquation(new Equation([
                MathRun.NAry("\u2211", lower, upper, Equation.FromText("operand"))])));
            doc.Blocks.Add(paragraph);
            doc.Blocks.Add(new Paragraph("Z"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).OfType<PdfText>().ToArray();
            var upperNum = text.Single(t => t.Text == "upperNum");
            var upperDen = text.Single(t => t.Text == "upperDen");
            var lowerNum = text.Single(t => t.Text == "lowerNum");
            var lowerDen = text.Single(t => t.Text == "lowerDen");
            var following = text.Single(t => t.Text == "Z");
            upperNum.Y.Should().BeGreaterThan(upperDen.Y);
            upperDen.Y.Should().BeGreaterThan(lowerNum.Y);
            lowerNum.Y.Should().BeGreaterThan(lowerDen.Y);
            lowerDen.Y.Should().BeGreaterThan(following.Y, "the next paragraph must follow the complete limit stack");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_CentersUpperAndLowerEquationLimits() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromEquation(new Equation([
                MathRun.UpperLimit("B", "UpperLimit"), MathRun.LowerLimit("C", "LowerLimit")])));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var text = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).OfType<PdfText>().ToArray();
            var upper = text.Single(t => t.Text == "UpperLimit");
            var b = text.Single(t => t.Text == "B");
            var lower = text.Single(t => t.Text == "LowerLimit");
            var c = text.Single(t => t.Text == "C");
            upper.Y.Should().BeGreaterThan(b.Y);
            lower.Y.Should().BeLessThan(c.Y);
            upper.X.Should().BeLessThan(b.X);
            lower.X.Should().BeLessThan(c.X);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ClipsNestedAndDirectEquationsToExactRows() =>
        Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            outer.Rows[0].HeightPt = 8;
            outer.Rows[0].HeightRule = TableRowHeightRule.Exact;
            var direct = outer.Rows[0].Cells[0].Paragraphs[0];
            direct.Runs.Clear();
            direct.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("direct", "denominator")])));
            var inner = Table.Create(1, 1);
            var nested = inner.Rows[0].Cells[0].Paragraphs[0];
            nested.Runs.Clear();
            nested.Runs.Add(Run.FromEquation(new Equation([MathRun.Fraction("nested", "denominator")])));
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var ops = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToArray();
            var clips = ops.OfType<PdfClipGroup>().ToArray();
            clips.Should().Contain(clip => clip.Height <= 8 && FlattenPdfOps(clip.Ops).OfType<PdfText>().Any(t => t.Text == "direct"));
            clips.Should().Contain(clip => clip.Height <= 8 && FlattenPdfOps(clip.Ops).OfType<PdfText>().Any(t => t.Text == "nested"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesListLabelsAndNestedCellText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("List item")
            {
                Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number }
            });
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("Nested italic text", RunFormatting.Default with { Italic = true }));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);

            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            text.Should().Contain(op => op.Text == "1.");
            string.Concat(text.Where(op => op.Face == PdfFontFace.Italic).Select(op => op.Text))
                .Should().Contain("Nested italic text");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesHeaderFooterFootnoteAndSeparator() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(new Run("Body text "));
            body.Runs.Add(Run.FootnoteReference(1));
            document.Blocks.Add(body);
            document.FinalSectionHeadersFooters.Header = new HeaderFooter("Header text");
            document.FinalSectionHeadersFooters.Footer = new HeaderFooter("Footer text");
            document.Footnotes[1] = new Footnote(1, "Footnote body");

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var text = pdf.Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(op => op.Text).ToArray();

            text.Should().Contain("Header text");
            text.Should().Contain("Footer text");
            text.Should().Contain("Footnote ");
            text.Should().Contain("body");
            pdf.Pages.SelectMany(page => page.Ops).Should().Contain(op => op is PdfLine);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsPatternedBodyCharacterShading() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Patterned", RunFormatting.Default with
            {
                HighlightColorHex = "#FF0000",
                CharacterShadingHex = "#00FF00",
                CharacterShadingPattern = ShadingPattern.Pct25,
            }));
            paragraph.Runs.Add(new Run(" Solid", RunFormatting.Default with
            {
                CharacterShadingHex = "#FFFF00",
                CharacterShadingPattern = ShadingPattern.Solid,
            }));
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.SelectMany(p => p.Ops).ToList();
            var pattern = ops.OfType<PdfFillRectPattern>().Single(p => p.Pattern.CustomRecipe is not null);
            pattern.Pattern.Background.Should().Be(new PdfColor(0, 255, 0));
            pattern.Pattern.Foreground.Should().Be(PdfColor.Black);
            pattern.Pattern.CustomRecipe!.Primitives.Should().NotBeEmpty();
            ops.IndexOf(pattern).Should().BeLessThan(ops.FindIndex(p => p is PdfText t && t.Text == "Patterned"));
            ops.OfType<PdfFillRect>().Should().Contain(p => p.Color == new PdfColor(255, 255, 0));
            SkiaPdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsRunBackgroundPrecedenceAndItalicFace() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Highlighted", RunFormatting.Default with
            {
                HighlightColorHex = "#FFFF00",
                Italic = true,
            }));
            paragraph.Runs.Add(new Run(" Shaded", RunFormatting.Default with
            {
                HighlightColorHex = "#FF0000",
                CharacterShadingHex = "#00FF00",
            }));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            var ops = pdf.Pages[0].Ops.ToList();
            var fills = ops.OfType<PdfFillRect>().ToList();
            fills.Select(fill => fill.Color).Should().Contain(new PdfColor(0xFF, 0xFF, 0x00));
            fills.Select(fill => fill.Color).Should().Contain(new PdfColor(0x00, 0xFF, 0x00));
            fills.Select(fill => fill.Color).Should().NotContain(new PdfColor(0xFF, 0x00, 0x00),
                "character shading takes precedence over highlight in live Print Layout");
            fills.Should().OnlyContain(fill => fill.Width > 0 && fill.Height > 0);

            var italic = ops.OfType<PdfText>().Single(text => text.Text == "Highlighted");
            italic.Face.Should().Be(PdfFontFace.Italic);
            ops.IndexOf(fills.Single(fill => fill.Color == new PdfColor(0xFF, 0xFF, 0x00)))
                .Should().BeLessThan(ops.IndexOf(italic));
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesResolvedRunFontFamilies() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Serif", RunFormatting.Default with
            {
                FontFamily = "Times New Roman",
            }));
            paragraph.Runs.Add(new Run("Mono", RunFormatting.Default with
            {
                FontFamily = "Courier New",
            }));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var text = view.BuildPdfContent().Pages[0].Ops.OfType<PdfText>().ToArray();

            text.Should().Contain(item => item.Text == "Serif" && item.FontFamily == "Times New Roman");
            text.Should().Contain(item => item.Text == "Mono" && item.FontFamily == "Courier New");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsUnderlineStrikeAndHyperlinkVisualStyle() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Under", RunFormatting.Default with
            {
                Underline = true,
                ColorHex = "#CC0000",
            }));
            paragraph.Runs.Add(new Run(" Strike", RunFormatting.Default with
            {
                Strikethrough = true,
                ColorHex = "#0055AA",
            }));
            paragraph.Runs.Add(new Run(" Link")
            {
                HyperlinkUrl = "https://example.com",
            });
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            var ops = pdf.Pages[0].Ops.ToList();
            var underlineText = ops.OfType<PdfText>().Single(text => text.Text == "Under");
            var strikeText = ops.OfType<PdfText>().Single(text => text.Text == " Strike");
            var linkText = ops.OfType<PdfText>().Single(text => text.Text == " Link");
            linkText.Color.Should().Be(new PdfColor(0x05, 0x63, 0xC1));

            var underline = ops.OfType<PdfLine>().Single(line => line.Color == underlineText.Color);
            var strike = ops.OfType<PdfLine>().Single(line => line.Color == strikeText.Color);
            var linkUnderline = ops.OfType<PdfLine>().Single(line => line.Color == linkText.Color);
            strike.Y1.Should().BeGreaterThan(underline.Y1);
            underline.X1.Should().BeApproximately(underlineText.X, 0.001);
            linkUnderline.X1.Should().BeApproximately(linkText.X, 0.001);
            new[] { underline, strike, linkUnderline }.Should().OnlyContain(line =>
                line.X2 > line.X1 && line.LineWidth > 0 && Math.Abs(line.Y1 - line.Y2) < 0.001);
            ops.IndexOf(underline).Should().BeGreaterThan(ops.IndexOf(underlineText));
            ops.IndexOf(strike).Should().BeGreaterThan(ops.IndexOf(strikeText));
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsExternalAndCrossPageBookmarkHyperlinks() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("First")
            {
                HyperlinkUrl = "https://first.example/path",
                HyperlinkTooltip = "First tip",
            });
            paragraph.Runs.Add(new Run("Second")
            {
                HyperlinkUrl = "https://second.example/path",
                HyperlinkTooltip = "Second tip",
            });
            paragraph.Runs.Add(new Run("Bookmark")
            {
                HyperlinkAnchor = "Target1",
                HyperlinkTooltip = "Jump to target",
            });
            document.Blocks.Add(paragraph);
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            for (var index = 0; index < 12; index++)
                document.Blocks.Add(new Paragraph($"Filler {index + 1}"));
            var target = new Paragraph();
            target.Runs.Add(new Run("Prefix "));
            target.Runs.Add(new Run("Target paragraph", RunFormatting.Default with { Bold = true }));
            target.BookmarkNames.Add("Target1");
            target.BookmarkBoundaries.Add(new BookmarkBoundary(
                "target-pair",
                BookmarkBoundaryKind.Start,
                RunIndex: 1,
                Name: "Target1"));
            target.BookmarkBoundaries.Add(new BookmarkBoundary(
                "target-pair",
                BookmarkBoundaryKind.End,
                RunIndex: 2));
            document.Blocks.Add(target);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            pdf.Pages.Should().HaveCountGreaterThan(1);
            var links = pdf.Pages[0].LinkOverlays.Should().NotBeNull().And.Subject!.ToArray();
            links.Should().HaveCount(3);
            links.Take(2).Select(link => link.Uri).Should().Equal(
                "https://first.example/path",
                "https://second.example/path");
            links.Take(2).Select(link => link.Tooltip).Should().Equal("First tip", "Second tip");
            links[2].Uri.Should().BeNull();
            links[2].DestinationName.Should().Be("Target1");
            links[2].Tooltip.Should().Be("Jump to target");
            links.Should().OnlyContain(link =>
                link.X >= 0
                && link.Y >= 0
                && link.Width > 0
                && link.Height > 0
                && link.X + link.Width <= pdf.Pages[0].WidthPoints
                && link.Y + link.Height <= pdf.Pages[0].HeightPoints);
            links[1].X.Should().BeGreaterThan(links[0].X + links[0].Width - 0.01);
            var destinationPage = pdf.Pages
                .Skip(1)
                .Single(page => page.NamedDestinations is { Count: > 0 });
            var destination = destinationPage.NamedDestinations.Should().ContainSingle().Which;
            destination.Name.Should().Be("Target1");
            var targetText = destinationPage.Ops.OfType<PdfText>()
                .First(text => text.Face == PdfFontFace.Bold
                    && text.Text.Contains("Target", StringComparison.Ordinal));
            destination.X.Should().BeApproximately(targetText.X, 0.01);

            var portable = Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(pdf));
            portable.Should().Contain("/URI (https://first.example/path)");
            portable.Should().Contain("/URI (https://second.example/path)");
            portable.Should().Contain("/Dest [");
            portable.Should().Contain("/Contents (Jump to target)");

            var skia = Encoding.Latin1.GetString(SkiaPdfWriter.WriteToBytes(pdf));
            skia.Should().Contain("/URI (https://first.example/path)");
            skia.Should().Contain("/URI (https://second.example/path)");
            skia.Should().Contain("Target1");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsSelectiveCharacterBorderPath() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Selective border", RunFormatting.Default with
            {
                CharacterBorder = new ParagraphBorder("#7F6000", 1.5)
                {
                    LineStyle = BorderLineStyle.Dotted,
                    Top = false,
                    Left = true,
                    Bottom = true,
                    Right = false,
                },
            }));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            var ops = pdf.Pages[0].Ops.ToList();
            var text = ops.OfType<PdfText>().Single(item => item.Text == "Selective border");
            var border = ops.OfType<PdfPath>().Single(path => path.StrokeColor == new PdfColor(0x7F, 0x60, 0x00));
            border.Contours.Should().HaveCount(2, "only the authored left and bottom edges are visible");
            border.Contours.Should().OnlyContain(contour => contour.Segments.Count == 1 && !contour.Closed);
            border.StrokeWidth.Should().BeApproximately(1.5, 0.001);
            border.StrokeDash.Should().NotBeNull();
            border.StrokeDash!.Segments.Should().Equal(0.75, 1.5);
            ops.IndexOf(border).Should().BeGreaterThan(ops.IndexOf(text));
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsWaveCharacterBorder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Wave border", RunFormatting.Default with
            {
                CharacterBorder = new ParagraphBorder("#7F6000", 1, BottomOnly: true)
                {
                    LineStyle = BorderLineStyle.Wave,
                },
            }));
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            var group = view.BuildPdfContent().Pages[0].Ops.OfType<PdfOpacityGroup>()
                .Single(op => op.Opacity == TableCellBorderVisualPlanner.WaveStrokeOpacity);
            var path = group.Ops.OfType<PdfPath>().Single();
            path.StrokeColor.Should().Be(new PdfColor(0x7F, 0x60, 0x00));
            path.Contours.Should().ContainSingle();
            path.Contours[0].Segments.Count.Should().BeGreaterThan(2);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsBothStrokesOfDoubleCharacterBorder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Double border", RunFormatting.Default with
            {
                CharacterBorder = new ParagraphBorder("#7F6000", 1.5)
                {
                    LineStyle = BorderLineStyle.Double,
                    Left = false,
                    Right = false,
                },
            }));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            var border = view.BuildPdfContent().Pages[0].Ops.OfType<PdfPath>()
                .Single(path => path.StrokeColor == new PdfColor(0x7F, 0x60, 0x00));
            border.Contours.Should().HaveCount(4, "top and bottom each have two strokes");
            border.StrokeDash.Should().BeNull();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsSuperscriptAndSubscriptScaleAndBaselines() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Base", RunFormatting.Default with { FontSizePt = 12 }));
            paragraph.Runs.Add(new Run("Super", RunFormatting.Default with
            {
                FontSizePt = 12,
                VerticalAlign = VerticalAlign.Superscript,
            }));
            paragraph.Runs.Add(new Run("Sub", RunFormatting.Default with
            {
                FontSizePt = 12,
                VerticalAlign = VerticalAlign.Subscript,
            }));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            var text = pdf.Pages[0].Ops.OfType<PdfText>().ToDictionary(item => item.Text);
            text["Base"].FontSize.Should().BeApproximately(12, 0.001);
            text["Super"].FontSize.Should().BeApproximately(12 * 0.583, 0.001);
            text["Sub"].FontSize.Should().BeApproximately(12 * 0.583, 0.001);
            text["Super"].Y.Should().BeGreaterThan(text["Base"].Y);
            text["Super"].Y.Should().BeGreaterThan(text["Sub"].Y);
            Math.Abs(text["Sub"].Y - text["Base"].Y).Should().BeGreaterThan(0.01);
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsResolvedFirstEvenAndDefaultHeaderImages() =>
        Session.Dispatch(() =>
        {
            var firstBytes = SolidPng(SKColors.Red);
            var evenBytes = SolidPng(SKColors.Green);
            var defaultBytes = SolidPng(SKColors.Blue);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 24;
            document.Page.MarginBottomPt = 18;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            document.Page.DifferentFirstPage = true;
            document.Page.DifferentOddEvenPages = true;
            document.FinalSectionHeadersFooters.FirstHeader = ImageHeader(firstBytes, TextAlignment.Left);
            document.FinalSectionHeadersFooters.EvenHeader = ImageHeader(evenBytes, TextAlignment.Center);
            document.FinalSectionHeadersFooters.Header = ImageHeader(defaultBytes, TextAlignment.Right);
            for (var index = 0; index < 60; index++)
            {
                document.Blocks.Add(new Paragraph($"Header image page {index + 1}")
                {
                    Formatting = ParagraphFormatting.Default with
                    {
                        SpaceAfterPt = 0,
                        SpaceAfterIsSet = true,
                    },
                });
            }

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            pdf.Pages.Should().HaveCountGreaterThanOrEqualTo(3);
            var first = pdf.Pages[0].Ops.OfType<PdfImage>().Single();
            var even = pdf.Pages[1].Ops.OfType<PdfImage>().Single();
            var defaultOdd = pdf.Pages[2].Ops.OfType<PdfImage>().Single();
            first.ImageBytes.Should().Equal(firstBytes);
            even.ImageBytes.Should().Equal(evenBytes);
            defaultOdd.ImageBytes.Should().Equal(defaultBytes);
            first.X.Should().BeLessThan(even.X);
            even.X.Should().BeLessThan(defaultOdd.X);
            new[] { first, even, defaultOdd }.Should().OnlyContain(image =>
                image.Y >= 0 && image.Y + image.Height <= document.Page.HeightPt);
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task Save_SurfacesImageDiagnostics_WhenInlineImageBytesAreUndecodable() =>
        Session.Dispatch(() =>
        {
            // R133-imageDiagnostics-wiring: an inline picture with bytes the PDF writer cannot decode
            // (corrupt/unrecognized format) used to be silently omitted from the page with no trace
            // anywhere -- the shared writer's imageDiagnostics sink existed since r132 but no
            // production caller ever passed a collection in. This exercises the exact seam FreeW's
            // File -> Export to PDF / Print uses (FreeWAvaloniaPdfExport.Save) and asserts the loss
            // reaches the caller instead of being discarded.
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(new InlineImage([0x00, 0x01, 0x02, 0x03, 0x04], 30, 12)
            {
                Wrapping = ImageWrapping.Inline,
            }));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            using var stream = new MemoryStream();
            var result = FreeWAvaloniaPdfExport.Save(view, stream);

            result.ImageDiagnostics.Should().NotBeEmpty(
                "the undecodable inline image's bytes must be surfaced, not silently dropped");
        }, CancellationToken.None);

    [Fact]
    public Task Save_NoImageDiagnostics_WhenNoPicturesAreEmbedded() =>
        Session.Dispatch(() =>
        {
            // Sibling no-regression: an export with no embedded pictures at all must not spuriously
            // report image warnings -- the diagnostics collection stays empty.
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Plain text, no pictures."));

            var view = new DocumentView();
            view.LoadDocument(document);

            using var stream = new MemoryStream();
            var result = FreeWAvaloniaPdfExport.Save(view, stream);

            result.ImageDiagnostics.Should().BeEmpty();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ClipsNestedBidiTextToExactRow() =>
        Session.Dispatch(() =>
        {
            const string text = "\u05E9\u05DC\u05D5\u05DD";
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            outer.Rows[0].HeightPt = 8;
            outer.Rows[0].HeightRule = TableRowHeightRule.Exact;
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run(text));
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var ops = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToArray();
            var screenClips = view.NestedBidiClipsForTest;
            screenClips.Should().NotBeEmpty();
            screenClips.Should().OnlyContain(c => c.ClipTop.HasValue && c.ClipBottom.HasValue
                && c.ClipBottom.Value - c.ClipTop.Value <= 8 * 96.0 / 72.0);
            ops.OfType<PdfClipGroup>().Should().Contain(clip => clip.Height <= 8
                && FlattenPdfOps(clip.Ops).OfType<PdfText>().Any(t => t.Text.Contains(text)));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesLogicalBidiTextAndShapedPositions() =>
        Session.Dispatch(() =>
        {
            const string text = "abc \u05E9\u05B8\u05DC\u05D5\u05DD 123";
            var document = TextDocument.CreateEmpty();
            document.Paragraphs.Single().Runs.Add(new Run(text, RunFormatting.Default));
            var view = new DocumentView();
            view.LoadDocument(document);

            var labels = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops))
                .OfType<PdfText>().ToList();
            string.Concat(labels.Select(label => label.Text)).Should().Be(text);
            labels.Should().Contain(label => label.Glyphs != null && label.Glyphs.Count > 0);
            labels.Select(label => label.X).Distinct().Count().Should().BeGreaterThan(1);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesTableSurfacesBeforeCellText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 2);
            table.Formatting = TableFormatting.Default with { Borders = true };
            table.Rows[0].Cells[0] = new TableCell("Red cell")
            {
                ShadingColorHex = "#FF0000",
                Borders = new CellBorders
                {
                    Top = new CellBorderEdge(BorderLineStyle.Double, "#00AA00", 1.0),
                },
            };
            table.Rows[0].Cells[1] = new TableCell("Blue cell")
            {
                ShadingColorHex = "#0000FF",
            };
            document.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages[0].Ops.ToList();
            var firstTextIndex = ops.FindIndex(op => op is PdfText text && text.Text.Contains("Red", StringComparison.Ordinal));

            ops.OfType<PdfFillRect>().Select(op => op.Color).Should().Contain(new PdfColor(0xFF, 0x00, 0x00));
            ops.OfType<PdfFillRect>().Select(op => op.Color).Should().Contain(new PdfColor(0x00, 0x00, 0xFF));
            ops.OfType<PdfStrokeRect>().Should().NotBeEmpty();
            ops.OfType<PdfLine>().Should().Contain(line => line.Color == new PdfColor(0x00, 0xAA, 0x00));
            firstTextIndex.Should().BeGreaterThan(0);
            ops.Take(firstTextIndex).Any(op => op is PdfFillRect or PdfStrokeRect or PdfLine).Should().BeTrue();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesStyledCellBorderGeometry() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Borders = new CellBorders
            {
                Top = new CellBorderEdge(BorderLineStyle.Wave, "#123456", 1),
                Bottom = new CellBorderEdge(BorderLineStyle.Dashed, "#234567", 1),
                Left = new CellBorderEdge(BorderLineStyle.Dotted, "#345678", 1)
            };
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);

            var ops = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToList();
            var wave = ops.OfType<PdfPath>().Single(path => path.StrokeColor == new PdfColor(0x12, 0x34, 0x56));
            wave.Contours.Single().Segments.Count.Should().BeGreaterThan(2);
            ops.OfType<PdfOpacityGroup>().Should().Contain(group => group.Opacity == TableCellBorderVisualPlanner.WaveStrokeOpacity);
            ops.OfType<PdfPath>().Should().Contain(path => path.StrokeColor == new PdfColor(0x23, 0x45, 0x67)
                && path.StrokeDash != null);
            ops.OfType<PdfPath>().Should().Contain(path => path.StrokeColor == new PdfColor(0x34, 0x56, 0x78)
                && path.StrokeDash != null);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ClipsTableSurfacesToOwningPages() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;

            var table = Table.Create(18, 1);
            table.Formatting = TableFormatting.Default with { Borders = true };
            for (var row = 0; row < table.Rows.Count; row++)
            {
                table.Rows[row].Cells[0] = new TableCell($"Row {row + 1}")
                {
                    ShadingColorHex = row % 2 == 0 ? "#EEEEEE" : null,
                };
            }
            document.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            pdf.Pages.Should().HaveCountGreaterThan(1);
            foreach (var page in pdf.Pages)
            {
                foreach (var op in page.Ops.OfType<PdfFillRect>())
                {
                    op.X.Should().BeGreaterThanOrEqualTo(0);
                    op.Y.Should().BeGreaterThanOrEqualTo(0);
                    (op.X + op.Width).Should().BeLessThanOrEqualTo(page.WidthPoints + 0.01);
                    (op.Y + op.Height).Should().BeLessThanOrEqualTo(page.HeightPoints + 0.01);
                }

                foreach (var op in page.Ops.OfType<PdfStrokeRect>())
                {
                    op.X.Should().BeGreaterThanOrEqualTo(0);
                    op.Y.Should().BeGreaterThanOrEqualTo(0);
                    (op.X + op.Width).Should().BeLessThanOrEqualTo(page.WidthPoints + 0.01);
                    (op.Y + op.Height).Should().BeLessThanOrEqualTo(page.HeightPoints + 0.01);
                }
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsWaveParagraphBorder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Wave paragraph border")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    Border = new ParagraphBorder("#C00000", 1, BottomOnly: true) { LineStyle = BorderLineStyle.Wave },
                },
            });
            var view = new DocumentView();
            view.LoadDocument(document);
            var group = view.BuildPdfContent().Pages[0].Ops.OfType<PdfOpacityGroup>()
                .Single(op => op.Opacity == TableCellBorderVisualPlanner.WaveStrokeOpacity);
            var path = group.Ops.OfType<PdfPath>().Single();
            path.StrokeColor.Should().Be(new PdfColor(0xC0, 0x00, 0x00));
            path.Contours.Should().ContainSingle();
            path.Contours[0].Segments.Count.Should().BeGreaterThan(2);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsDoubleParagraphBorderEdges() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Double paragraph border")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    Border = new ParagraphBorder("#C00000", 1.5) { LineStyle = BorderLineStyle.Double, Right = false },
                },
            });
            var view = new DocumentView();
            view.LoadDocument(document);
            var border = view.BuildPdfContent().Pages[0].Ops.OfType<PdfPath>()
                .Single(path => path.StrokeColor == new PdfColor(0xC0, 0x00, 0x00));
            border.Contours.Should().HaveCount(6, "each of the three authored edges has two strokes");
            border.StrokeDash.Should().BeNull();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesParagraphShadingAndSelectiveDashedBordersBeforeText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Shaded bordered paragraph")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    ShadingColorHex = "#D9EAD3",
                    Border = new ParagraphBorder("#C00000", 1.5)
                    {
                        LineStyle = BorderLineStyle.Dashed,
                        Right = false,
                    },
                    SpaceAfterPt = 0,
                    SpaceAfterIsSet = true,
                },
            });
            document.Blocks.Add(new Paragraph("Bottom rule")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    Border = new ParagraphBorder("#0070C0", 1, BottomOnly: true)
                    {
                        LineStyle = BorderLineStyle.Dotted,
                    },
                    SpaceAfterPt = 0,
                    SpaceAfterIsSet = true,
                },
            });

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.Single().Ops.ToList();
            var shading = ops.OfType<PdfFillRect>()
                .Single(fill => fill.Color == new PdfColor(0xD9, 0xEA, 0xD3));
            var dashed = ops.OfType<PdfPath>()
                .Single(path => path.StrokeColor == new PdfColor(0xC0, 0x00, 0x00));
            var bottomOnly = ops.OfType<PdfPath>()
                .Single(path => path.StrokeColor == new PdfColor(0x00, 0x70, 0xC0));
            var firstText = ops.OfType<PdfText>()
                .Single(text => text.Text.Contains("Shaded bordered paragraph", StringComparison.Ordinal));

            shading.Width.Should().BeGreaterThan(0);
            shading.Height.Should().BeGreaterThan(0);
            dashed.Contours.Should().HaveCount(3);
            dashed.StrokeWidth.Should().Be(1.5);
            dashed.StrokeDash.Should().NotBeNull();
            dashed.StrokeDash!.Segments.Should().Equal(6, 4.5);
            bottomOnly.Contours.Should().ContainSingle();
            bottomOnly.StrokeWidth.Should().Be(1);
            bottomOnly.StrokeDash.Should().NotBeNull();
            bottomOnly.StrokeDash!.Segments.Should().Equal(1, 2);
            ops.IndexOf(shading).Should().BeLessThan(ops.IndexOf(firstText));
            ops.IndexOf(dashed).Should().BeLessThan(ops.IndexOf(firstText));
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var greenPixels = 0;
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red == 0xD9 && pixel.Green == 0xEA && pixel.Blue == 0xD3)
                    greenPixels++;
            }
            greenPixels.Should().BeGreaterThan(100);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_DoesNotEmitParagraphSurfacesWithoutAuthoredDecoration() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            var view = new DocumentView();
            view.LoadDocument(document);

            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            ops.OfType<PdfFillRect>().Should().BeEmpty();
            ops.OfType<PdfPath>().Should().BeEmpty();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RepeatsResolvedColumnRulesOnEveryPage() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            document.Page.ColumnCount = 3;
            document.Page.ColumnSpacingPt = 12;
            document.Page.ColumnsLineBetween = true;
            for (var index = 0; index < 40; index++)
            {
                document.Blocks.Add(new Paragraph($"Column line {index + 1}")
                {
                    Formatting = ParagraphFormatting.Default with
                    {
                        SpaceAfterPt = 0,
                        SpaceAfterIsSet = true,
                    },
                });
            }

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            pdf.Pages.Should().HaveCountGreaterThan(1);
            foreach (var page in pdf.Pages)
            {
                var rules = page.Ops.OfType<PdfLine>()
                    .Where(line => line.Color == PdfColor.Black && Math.Abs(line.X1 - line.X2) < 0.001)
                    .ToArray();
                rules.Should().HaveCount(2);
                rules.Select(rule => rule.X1).Should().BeInAscendingOrder();
                rules.Should().OnlyContain(rule => rule.X1 > 18 && rule.X1 < 242);
                rules.Should().OnlyContain(rule => Math.Abs(rule.Y1 - 18) < 0.001);
                rules.Should().OnlyContain(rule => Math.Abs(rule.Y2 - 162) < 0.001);
                rules.Should().OnlyContain(rule => Math.Abs(rule.LineWidth - 0.75) < 0.001);
            }

            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_DoesNotEmitColumnRulesWhenSeparatorIsDisabled() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.ColumnCount = 2;
            document.Page.ColumnsLineBetween = false;
            var view = new DocumentView();
            view.LoadDocument(document);

            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfLine>()
                .Should().NotContain(line => line.Color == PdfColor.Black && Math.Abs(line.X1 - line.X2) < 0.001);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesPageBorderOnEveryPageInFrontOfDocumentContent() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            document.Page.PageBorder = new PageBorder("#24536B", 1.5)
            {
                SpacePt = 12,
                LineStyle = BorderLineStyle.Dashed,
            };
            for (var i = 0; i < 30; i++)
                document.Blocks.Add(new Paragraph($"Bordered line {i + 1}"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            pdf.Pages.Should().HaveCountGreaterThan(1);
            foreach (var page in pdf.Pages)
            {
                var border = page.Ops[^1].Should().BeOfType<PdfStrokeRect>().Subject;
                border.X.Should().BeApproximately(13.125, 0.001);
                border.Y.Should().BeApproximately(13.125, 0.001);
                border.Width.Should().BeApproximately(233.75, 0.001);
                border.Height.Should().BeApproximately(153.75, 0.001);
                border.Color.Should().Be(new PdfColor(0x24, 0x53, 0x6B));
                border.LineWidth.Should().Be(1.5);
                border.Dash.Should().NotBeNull();
                border.Dash!.Segments.Should().Equal(4.5, 3.0);
                border.Dash.Phase.Should().Be(0);
            }

            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).First());
            var borderPixels = 0;
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red == 0x24 && pixel.Green == 0x53 && pixel.Blue == 0x6B)
                    borderPixels++;
            }
            borderPixels.Should().BeGreaterThan(100);
        }, CancellationToken.None);

    [Theory]
    [InlineData(PageBorderZOrder.Front, false)]
    [InlineData(PageBorderZOrder.Behind, true)]
    public Task BuildPdfContent_RespectsPageBorderZOrder(
        PageBorderZOrder zOrder,
        bool borderIsFirst) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.PageBorder = new PageBorder("#24536B", 1.5)
            {
                SpacePt = 12,
                ZOrder = zOrder,
            };
            document.Blocks.Add(new Paragraph("Body text above or below the authored border."));

            var view = new DocumentView();
            view.LoadDocument(document);

            var ops = view.BuildPdfContent().Pages.Single().Ops;
            var borderIndex = ops
                .Select((op, index) => (op, index))
                .Single(item => item.op is PdfStrokeRect stroke
                    && stroke.Color == new PdfColor(0x24, 0x53, 0x6B))
                .index;

            borderIndex.Should().Be(borderIsFirst ? 0 : ops.Count - 1);
        }, CancellationToken.None);

    [Theory]
    [InlineData(PageBorderDisplay.FirstPage, true)]
    [InlineData(PageBorderDisplay.NotFirstPage, false)]
    public Task BuildPdfContent_RespectsPageBorderDisplay(
        PageBorderDisplay display,
        bool firstPageHasBorder) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.PageBorder = new PageBorder("#24536B", 1.5)
            {
                SpacePt = 12,
                Display = display,
            };
            for (var i = 0; i < 30; i++)
                document.Blocks.Add(new Paragraph($"Bordered line {i + 1}"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            pdf.Pages.Should().HaveCountGreaterThan(1);
            var borderPresence = pdf.Pages
                .Select(page => page.Ops.OfType<PdfStrokeRect>()
                    .Any(border => border.Color == new PdfColor(0x24, 0x53, 0x6B)))
                .ToArray();

            borderPresence[0].Should().Be(firstPageHasBorder);
            borderPresence.Skip(1).Should().OnlyContain(present => present != firstPageHasBorder);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesTextOffsetAndDoublePageBorderGeometry() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.MarginLeftPt = 72;
            document.Page.MarginRightPt = 54;
            document.Page.MarginBottomPt = 60;
            document.Page.HeaderDistancePt = 36;
            document.PageBordersDoNotSurroundFooter = true;
            document.Page.PageBorder = new PageBorder("#A020F0", 2)
            {
                OffsetFrom = PageBorderOffsetFrom.Text,
                SpacePt = 6,
                LineStyle = BorderLineStyle.Double,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var borders = view.BuildPdfContent().Pages.Single().Ops.OfType<PdfStrokeRect>().ToArray();

            borders.Should().HaveCount(2);
            borders[0].Should().Be(new PdfStrokeRect(65, 53, 500, 710, new PdfColor(0xA0, 0x20, 0xF0), 2));
            borders[1].Should().Be(new PdfStrokeRect(68.125, 56.125, 493.75, 703.75, new PdfColor(0xA0, 0x20, 0xF0), 2));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesRunBaselinePositionForBodyAndHeader() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(new Run("BodyBase"));
            body.Runs.Add(new Run("BodyRaised", RunFormatting.Default with { PositionPt = 3 }));
            document.Blocks.Add(body);

            var headerParagraph = new Paragraph();
            headerParagraph.Runs.Add(new Run("HeaderBase"));
            headerParagraph.Runs.Add(new Run("HeaderLowered", RunFormatting.Default with { PositionPt = -2 }));
            document.FinalSectionHeadersFooters.Header = new HeaderFooter();
            document.FinalSectionHeadersFooters.Header.Paragraphs.Add(headerParagraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var bodyBase = text.Single(item => item.Text == "BodyBase");
            var bodyRaised = text.Single(item => item.Text == "BodyRaised");
            var headerBase = text.Single(item => item.Text == "HeaderBase");
            var headerLowered = text.Single(item => item.Text == "HeaderLowered");

            bodyRaised.Y.Should().BeApproximately(bodyBase.Y + 3, 0.001);
            headerLowered.Y.Should().BeApproximately(headerBase.Y - 2, 0.001);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsDoubleStrikeAsTwoLinesAndPreservesSingleStrikeControl() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Double", RunFormatting.Default with
            {
                DoubleStrikethrough = true,
                ColorHex = "#CC0000",
            }));
            paragraph.Runs.Add(new Run(" Single", RunFormatting.Default with
            {
                Strikethrough = true,
                ColorHex = "#0055AA",
            }));
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);

            var ops = view.BuildPdfContent().Pages[0].Ops;
            var doubleLines = ops.OfType<PdfLine>()
                .Where(line => line.Color == new PdfColor(0xCC, 0x00, 0x00))
                .ToArray();
            var singleLines = ops.OfType<PdfLine>()
                .Where(line => line.Color == new PdfColor(0x00, 0x55, 0xAA))
                .ToArray();

            doubleLines.Should().HaveCount(2);
            doubleLines.Select(line => line.Y1).Should().OnlyHaveUniqueItems();
            singleLines.Should().ContainSingle();
            doubleLines.Concat(singleLines).Should().OnlyContain(line =>
                line.X2 > line.X1 && line.LineWidth > 0 && Math.Abs(line.Y1 - line.Y2) < 0.001);
        }, CancellationToken.None);

    [Fact]
    public Task HiddenText_RemainsAddressableButIsSuppressedAcrossLiveLayoutAndPdf() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();

            var body = new Paragraph();
            body.Runs.Add(new Run("A"));
            body.Runs.Add(new Run("23456789", RunFormatting.Default with { Hidden = true }));
            body.Runs.Add(new Run("B"));
            body.Runs.Add(Run.FootnoteReference(1));
            document.Blocks.Add(body);

            var table = Table.Create(1, 1);
            var cellParagraph = new Paragraph();
            cellParagraph.Runs.Add(new Run("C"));
            cellParagraph.Runs.Add(new Run("JKLMNOPQ", RunFormatting.Default with { Hidden = true }));
            cellParagraph.Runs.Add(new Run("D"));
            table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(cellParagraph);
            document.Blocks.Add(table);

            var header = new HeaderFooter();
            var headerParagraph = new Paragraph();
            headerParagraph.Runs.Add(new Run("Header "));
            headerParagraph.Runs.Add(new Run("HEADER_SECRET", RunFormatting.Default with { Hidden = true }));
            headerParagraph.Runs.Add(new Run("Visible"));
            header.Paragraphs.Add(headerParagraph);
            document.FinalSectionHeadersFooters.Header = header;

            var footnote = new Footnote(1);
            var noteParagraph = new Paragraph();
            noteParagraph.Runs.Add(new Run("Footnote "));
            noteParagraph.Runs.Add(new Run("NOTE_SECRET", RunFormatting.Default with { Hidden = true }));
            noteParagraph.Runs.Add(new Run("Visible"));
            footnote.Content.Add(noteParagraph);
            document.Footnotes[1] = footnote;

            var view = new DocumentView();
            view.LoadDocument(document);
            var pdf = view.BuildPdfContent();

            var bodyPlacement = view.GetPlacedForBlock(0);
            string.Concat(bodyPlacement.Select(glyph => glyph.Ch)).Should().Contain("23456789");
            bodyPlacement
                .Where(glyph => glyph.Ch is >= '2' and <= '9')
                .Should().OnlyContain(glyph => glyph.W == 0);

            var tablePlacement = view.GetPlacedForBlock(1);
            string.Concat(tablePlacement.Select(glyph => glyph.Ch)).Should().Contain("JKLMNOPQ");
            tablePlacement
                .Where(glyph => glyph.Ch is >= 'J' and <= 'Q')
                .Should().OnlyContain(glyph => glyph.W == 0);

            var exportedText = string.Concat(pdf.Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(text => text.Text));
            exportedText.Should().Contain("A").And.Contain("B");
            exportedText.Should().Contain("Header").And.Contain("Visible");
            exportedText.Should().Contain("Footnote");
            exportedText.Should().NotContain("23456789");
            exportedText.Should().NotContain("JKLMNOPQ");
            exportedText.Should().NotContain("HEADER_SECRET");
            exportedText.Should().NotContain("NOTE_SECRET");
        }, CancellationToken.None);

    [Fact]
    public Task WebHiddenText_CollapsesOnlyInWebLayoutWhilePdfUsesPrintLayout() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("A"));
            paragraph.Runs.Add(new Run("23456789", RunFormatting.Default with { WebHidden = true }));
            paragraph.Runs.Add(new Run("B"));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            var printPdfText = string.Concat(view.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(text => text.Text));
            printPdfText.Should().Contain("23456789");
            view.GetPlacedForBlock(0)
                .Where(glyph => glyph.Ch is >= '2' and <= '9')
                .Should().OnlyContain(glyph => glyph.W > 0);

            view.ViewMode = DocumentViewMode.WebLayout;
            view.Measure(new Size(900, 1200));
            view.GetPlacedForBlock(0)
                .Where(glyph => glyph.Ch is >= '2' and <= '9')
                .Should().OnlyContain(glyph => glyph.W == 0);

            var webModePdfText = string.Concat(view.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(text => text.Text));
            webModePdfText.Should().Contain("23456789",
                "PDF export uses Word's print-layout semantics even when the live editor is in Web Layout");

            view.ViewMode = DocumentViewMode.Draft;
            view.Measure(new Size(900, 1200));
            view.GetPlacedForBlock(0)
                .Where(glyph => glyph.Ch is >= '2' and <= '9')
                .Should().OnlyContain(glyph => glyph.W > 0);
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false, 23, 740)]
    [InlineData(true, false, 23, 704)]
    [InlineData(false, true, 53, 710)]
    [InlineData(true, true, 53, 674)]
    public Task BuildPdfContent_AppliesTextRelativeHeaderAndFooterExclusions(
        bool doNotSurroundHeader,
        bool doNotSurroundFooter,
        double expectedBottom,
        double expectedHeight) =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.MarginLeftPt = 72;
            document.Page.MarginRightPt = 54;
            document.Page.MarginTopPt = 72;
            document.Page.MarginBottomPt = 60;
            document.Page.HeaderDistancePt = 36;
            document.Page.FooterDistancePt = 30;
            document.PageBordersDoNotSurroundHeader = doNotSurroundHeader;
            document.PageBordersDoNotSurroundFooter = doNotSurroundFooter;
            document.Page.PageBorder = new PageBorder("#A020F0", 2)
            {
                OffsetFrom = PageBorderOffsetFrom.Text,
                SpacePt = 6,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var border = view.BuildPdfContent().Pages.Single().Ops
                .OfType<PdfStrokeRect>()
                .Single();

            border.Should().Be(new PdfStrokeRect(
                65,
                expectedBottom,
                500,
                expectedHeight,
                new PdfColor(0xA0, 0x20, 0xF0),
                2));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IgnoresHeaderAndFooterExclusionsForPageRelativeBorders() =>
        Session.Dispatch(() =>
        {
            PdfStrokeRect Render(bool exclusionsEnabled)
            {
                var document = TextDocument.CreateEmpty();
                document.Page.WidthPt = 612;
                document.Page.HeightPt = 792;
                document.Page.MarginTopPt = 90;
                document.Page.MarginBottomPt = 90;
                document.Page.HeaderDistancePt = 18;
                document.Page.FooterDistancePt = 18;
                document.PageBordersDoNotSurroundHeader = exclusionsEnabled;
                document.PageBordersDoNotSurroundFooter = exclusionsEnabled;
                document.Page.PageBorder = new PageBorder("#A020F0", 2)
                {
                    OffsetFrom = PageBorderOffsetFrom.Page,
                    SpacePt = 6,
                };

                var view = new DocumentView();
                view.LoadDocument(document);
                return view.BuildPdfContent().Pages.Single().Ops.OfType<PdfStrokeRect>().Single();
            }

            Render(exclusionsEnabled: true).Should().Be(Render(exclusionsEnabled: false));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedWavePageBorderSegments() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.PageBorder = new PageBorder("#24536B", 3)
            {
                SpacePt = 12,
                LineStyle = BorderLineStyle.Wave,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var lines = view.BuildPdfContent().Pages.Single().Ops
                .TakeWhile(op => op is PdfLine)
                .Cast<PdfLine>()
                .ToArray();
            var opacity = PageBorderWaveVisualPlanner.StrokeOpacity;
            byte Composite(byte channel) => (byte)Math.Round(255 + (channel - 255) * opacity);
            var color = new PdfColor(Composite(0x24), Composite(0x53), Composite(0x6B));

            lines.Should().NotBeEmpty();
            lines[0].Should().Be(new PdfLine(15, 168, 17.25, 165.75, color, 0.75));
            lines[1].Should().Be(new PdfLine(15, 15, 17.25, 12.75, color, 0.75));
            view.BuildPdfContent().Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedApplesPageBorderMotifs() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.ApplesArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            paths.Should().HaveCount(102 * 3);
            paths[0].FillColor.Should().Be(new PdfColor(0xB5, 0, 0));
            paths[0].Contours.Single().Start.Should().Be(new PdfPathPoint(36, 762.72));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            bitmap.Width.Should().BeOneOf(816, 817);
            bitmap.Height.Should().BeOneOf(1056, 1057);
            bitmap.GetPixel(48, 48).Red.Should().BeGreaterThan((byte)150);
            bitmap.GetPixel(48, 48).Green.Should().BeLessThan((byte)30);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedShadowedSquaresPageBorderMotifs() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.ShadowedSquaresArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            var strokes = pdf.Pages.Single().Ops.OfType<PdfStrokeRect>().ToArray();
            fills.Should().HaveCount(102 * 6);
            strokes.Should().BeEmpty();
            fills[0].Should().Be(new PdfFillRect(24, 747, 21, 21, new PdfColor(0, 0, 0x80)));
            fills[1].Should().Be(new PdfFillRect(28.5, 744, 19.5, 19.5, new PdfColor(255, 255, 255)));
            fills[2].Should().Be(new PdfFillRect(27.75, 763.5, 21, 0.75, new PdfColor(0, 0, 0x80)));

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            bitmap.GetPixel(35, 35).Blue.Should().BeGreaterThan((byte)100);
            bitmap.GetPixel(35, 35).Red.Should().BeLessThan((byte)30);
            bitmap.GetPixel(48, 48).Should().Be(SKColors.White);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedShorebirdTracksPageBorderMotifs() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.ShorebirdTracksArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var lines = pdf.Pages.Single().Ops.OfType<PdfLine>().ToArray();
            lines.Should().HaveCount(72 * 4);
            lines[0].Should().Be(new PdfLine(
                54,
                751.125,
                60.75,
                751.125,
                PdfColor.Black,
                0.375));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var footprintInk = 0;
            for (var y = 44; y < 65; y++)
            for (var x = 70; x < 106; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 245)
                    footprintInk++;
            }
            footprintInk.Should().BeGreaterThan(20);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedDecorativeArchPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.DecorativeArchArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            fills.Should().HaveCount(25);
            paths.Should().HaveCount(16);
            fills[0].Should().Be(new PdfFillRect(
                36,
                761.25,
                540,
                0.75,
                new PdfColor(0x33, 0x33, 0x33)));
            fills[21].Should().Be(new PdfFillRect(27.75, 744, 15.75, 24, PdfColor.Black));
            paths[0].StrokeWidth.Should().Be(7.5);
            paths[0].StrokeColor.Should().Be(PdfColor.Black);
            paths[0].Contours.Single().Start.Should().Be(new PdfPathPoint(28.5, 745.5));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            bitmap.GetPixel(300, 50).Red.Should().BeLessThan((byte)20);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedHandmade2PageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.Handmade2ArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfFillRect>().Should().BeEmpty();
            paths.Should().HaveCount(8);
            paths[0].StrokeColor.Should().Be(PdfColor.Black);
            paths[0].StrokeWidth.Should().Be(2.25);
            paths[0].Contours.Single().Start.Should().Be(new PdfPathPoint(27, 764.25));
            paths[4].StrokeColor.Should().Be(PdfColor.Black);
            paths[4].StrokeWidth.Should().Be(1.5);
            paths[4].Contours.Single().Start.Should().Be(new PdfPathPoint(33, 758.25));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var topInk = 0;
            for (var y = 32; y < 52; y++)
            for (var x = 80; x < 736; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 80)
                    topInk++;
            }
            topInk.Should().BeGreaterThan(1_000);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedBatsPageBorderMotifs() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.BatsArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            paths.Should().HaveCount(102);
            paths[0].FillColor.Should().Be(PdfColor.Black);
            paths[0].Contours.Single().Start.Should().Be(new PdfPathPoint(27, 762.75));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var batInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 128)
                    batInk++;
            }
            batInk.Should().BeGreaterThan(80);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedWeavingRibbonPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.WeavingRibbonArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            fills.Should().HaveCount(8972);
            paths.Should().BeEmpty();
            fills[0].Should().Be(new PdfFillRect(24, 744, 564, 24, PdfColor.Black));
            fills[4].Should().Be(new PdfFillRect(50.25, 767.25, 0.75, 0.75, new PdfColor(0xC0, 0xC0, 0xC0)));
            fills[5].Should().Be(new PdfFillRect(51, 767.25, 4.5, 0.75, new PdfColor(255, 255, 255)));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var railInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 96; x < 160; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 245)
                    railInk++;
            }
            railInk.Should().BeGreaterThan(600);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedPapyrusPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.PapyrusArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            fills.Should().HaveCount(8);
            paths.Should().HaveCount(208);
            fills[0].Should().Be(new PdfFillRect(24, 750, 564, 12.75, PdfColor.Black));
            paths[0].FillColor.Should().Be(new PdfColor(0x7F, 0x7F, 0x7F));
            paths[0].Contours.Single().Start.Should().Be(new PdfPathPoint(51, 756.375));
            paths[1].FillColor.Should().Be(PdfColor.Black);
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var railInk = 0;
            for (var y = 39; y < 56; y++)
            for (var x = 96; x < 160; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 245)
                    railInk++;
            }
            railInk.Should().BeGreaterThan(700);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedVinePageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.VineArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            fills.Should().HaveCount(3573);
            paths.Should().BeEmpty();
            fills[0].Should().Be(new PdfFillRect(24, 744, 564, 24, PdfColor.Black));
            fills[4].Should().Be(new PdfFillRect(67.5, 764.25, 7.5, 0.75, new PdfColor(255, 255, 255)));
            fills[3313].Should().Be(new PdfFillRect(39, 764.25, 0.75, 0.75, new PdfColor(255, 255, 255)));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var railInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 96; x < 160; x++)
            {
                if (bitmap.GetPixel(x, y).Red < 245)
                    railInk++;
            }
            railInk.Should().BeGreaterThan(700);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedMapleMuffinsPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.MapleMuffinsArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            paths.Should().BeEmpty();
            fills.Should().HaveCount(41004);
            fills[0].Should().Be(new PdfFillRect(31.5, 766.5, 1.5, 0.75, new PdfColor(0xEF, 0xEF, 0xEF)));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xFE, 0x7F, 0));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xBE, 0x41, 0));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0x14, 0x0A, 0x04));
            fills.Should().NotContain(fill => fill.Color == new PdfColor(0xFF, 0xFF, 0xFF));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var orangeInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 180 && pixel.Green is > 35 and < 170 && pixel.Blue < 30)
                    orangeInk++;
            }
            orangeInk.Should().BeGreaterThan(300);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedCakeSlicePageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.CakeSliceArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfPath>().Should().BeEmpty();
            fills.Should().HaveCount(18972);
            fills[0].Should().Be(new PdfFillRect(39, 767.25, 3, 0.75, PdfColor.Black));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xFF, 0xEE, 0xCA));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xFF, 0x99, 0xC2));
            fills.Should().NotContain(fill => fill.Color == new PdfColor(0xFF, 0xFF, 0xFF));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var coloredInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 240 && pixel.Green is > 130 and < 245 && pixel.Blue is > 150 and < 230)
                    coloredInk++;
            }
            coloredInk.Should().BeInRange(295, 305);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedBirdsFlightPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.BirdsFlightArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfPath>().Should().BeEmpty();
            fills.Should().HaveCount(10710);
            fills[0].Should().Be(new PdfFillRect(39.75, 766.5, 0.75, 0.75, new PdfColor(0xAE, 0xAF, 0xC6)));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0x04, 0x07, 0x50));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0x62, 0x64, 0x92));
            fills.Should().NotContain(fill => fill.Color == new PdfColor(0xFF, 0xFF, 0xFF));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var navyInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Blue < 120 && pixel.Red < 40 && pixel.Green < 40)
                    navyInk++;
            }
            navyInk.Should().BeGreaterThan(280);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedPaintedEggsPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.PaintedEggsArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfPath>().Should().BeEmpty();
            fills.Should().HaveCount(23562);
            fills[0].Should().Be(new PdfFillRect(33, 767.25, 0.75, 0.75, new PdfColor(0x55, 0x55, 0x55)));
            fills.Should().Contain(fill => fill.Color == PdfColor.Black);
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xAA, 0xAA, 0xAA));
            fills.Should().NotContain(fill => fill.Color == new PdfColor(255, 255, 255));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var blackInk = 0;
            var whiteEggInterior = 0;
            for (var y = 30; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red < 40 && pixel.Green < 40 && pixel.Blue < 40)
                    blackInk++;
                if (pixel.Red > 245 && pixel.Green > 245 && pixel.Blue > 245)
                    whiteEggInterior++;
            }
            blackInk.Should().BeInRange(140, 220);
            whiteEggInterior.Should().BeGreaterThan(400);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedCandyCornPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.CandyCornArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var paths = pdf.Pages.Single().Ops.OfType<PdfPath>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfFillRect>().Should().BeEmpty();
            paths.Should().HaveCount(1272);
            paths[0].FillColor.Should().Be(PdfColor.Black);
            paths[0].Contours.Single().Start.Should().Be(new PdfPathPoint(42, 767.25));
            paths[1].FillColor.Should().Be(new PdfColor(0xF5, 0xC6, 0x0A));
            paths[2].FillColor.Should().Be(new PdfColor(0xFE, 0x45, 0x01));
            paths[3].FillColor.Should().Be(new PdfColor(255, 255, 255));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var orangeInk = 0;
            var yellowInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 48; x < 80; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 220 && pixel.Green < 110 && pixel.Blue < 40)
                    orangeInk++;
                if (pixel.Red > 210 && pixel.Green > 130 && pixel.Blue < 60)
                    yellowInk++;
            }
            orangeInk.Should().BeGreaterThan(100);
            yellowInk.Should().BeGreaterThan(80);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedIceCreamConesPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.IceCreamConesArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfPath>().Should().BeEmpty();
            fills.Should().HaveCount(13056);
            fills[0].Should().Be(new PdfFillRect(34.5, 767.25, 0.75, 0.75, new PdfColor(0xEF, 0xEF, 0xEF)));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xFE, 0xFE, 0x7F));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xFC, 0x7F, 0xFC));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0x57, 0x3F, 0x27));
            fills.Should().NotContain(fill => fill.Color == new PdfColor(0xFF, 0xFF, 0xFF));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var brownInk = 0;
            var pinkInk = 0;
            var yellowInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red is > 60 and < 130 && pixel.Green < 100 && pixel.Blue < 70)
                    brownInk++;
                if (pixel.Red > 220 && pixel.Green is > 70 and < 180 && pixel.Blue > 220)
                    pinkInk++;
                if (pixel.Red > 220 && pixel.Green > 220 && pixel.Blue is > 70 and < 180)
                    yellowInk++;
            }
            brownInk.Should().BeGreaterThan(50);
            pinkInk.Should().BeGreaterThan(40);
            yellowInk.Should().BeGreaterThan(60);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedPeoplePageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.PeopleArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfPath>().Should().BeEmpty();
            fills.Should().HaveCount(18462);
            fills[0].Should().Be(new PdfFillRect(33, 765, 0.75, 0.75, new PdfColor(0xEF, 0xEF, 0xEF)));
            fills.Should().Contain(fill => fill.Color == PdfColor.Black);
            fills.Should().Contain(fill => fill.Color == new PdfColor(0x80, 0x80, 0x80));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xFF, 0xFF, 0xFF));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var outlineInk = 0;
            for (var y = 32; y < 64; y++)
            for (var x = 32; x < 64; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red < 60 && pixel.Green < 60 && pixel.Blue < 60)
                    outlineInk++;
            }
            outlineInk.Should().BeGreaterThan(25);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesSharedFlowersRosesPageBorderPlan() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.PageBorder = new PageBorder("#000000", 3)
            {
                SpacePt = 24,
                ArtId = PageBorderArtVisualPlanner.FlowersRosesArtId,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var fills = pdf.Pages.Single().Ops.OfType<PdfFillRect>().ToArray();
            pdf.Pages.Single().Ops.OfType<PdfPath>().Should().BeEmpty();
            fills.Should().HaveCount(41208);
            fills[0].Should().Be(new PdfFillRect(26.25, 767.25, 0.75, 0.75, new PdfColor(0xB3, 0xB2, 0xB3)));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xE7, 0x69, 0xD1));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0x1A, 0xB3, 0));
            fills.Should().Contain(fill => fill.Color == new PdfColor(0xA8, 0x4D, 0x98));
            pdf.Pages.Single().Ops.Should().NotContain(op => op is PdfStrokeRect);

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var pinkInk = 0;
            var greenInk = 0;
            for (var y = 30; y < 66; y++)
            for (var x = 30; x < 66; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 160 && pixel.Blue > 120 && pixel.Green < 180)
                    pinkInk++;
                if (pixel.Green > 100 && pixel.Red < 80 && pixel.Blue < 80)
                    greenInk++;
            }
            pinkInk.Should().BeGreaterThan(80);
            greenInk.Should().BeGreaterThan(25);
            bitmap.GetPixel(408, 528).Should().Be(SKColors.White);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_DoesNotEmitPageBorderWithoutAuthoredBorder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            var view = new DocumentView();
            view.LoadDocument(document);

            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfStrokeRect>()
                .Should().BeEmpty();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesTextWatermarkBehindPageBorderOnEveryPage() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.PageBorder = new PageBorder("#24536B", 1);
            document.Page.WatermarkOptions = new WatermarkOptions("CONFIDENTIAL")
            {
                FontColorHex = "#7F8A99",
                Layout = WatermarkLayout.Diagonal,
                Opacity = 0.35,
            };
            for (var i = 0; i < 30; i++)
                document.Blocks.Add(new Paragraph($"Watermarked line {i + 1}"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            pdf.Pages.Should().HaveCountGreaterThan(1);
            foreach (var page in pdf.Pages)
            {
                var clip = page.Ops[0].Should().BeOfType<PdfClipGroup>().Subject;
                clip.X.Should().Be(0);
                clip.Y.Should().Be(0);
                clip.Width.Should().Be(260);
                clip.Height.Should().Be(180);
                var rotation = clip.Ops.Single().Should().BeOfType<PdfRotationGroup>().Subject;
                rotation.CenterX.Should().Be(130);
                rotation.CenterY.Should().Be(90);
                rotation.RotationDegrees.Should().Be(-45);
                var opacity = rotation.Ops.Single().Should().BeOfType<PdfOpacityGroup>().Subject;
                opacity.Opacity.Should().Be(0.35);
                var text = opacity.Ops.Single().Should().BeOfType<PdfText>().Subject;
                text.Text.Should().Be("CONFIDENTIAL");
                text.Color.Should().Be(new PdfColor(0x7F, 0x8A, 0x99));
                text.FontSize.Should().BeGreaterThan(0);
                page.Ops[^1].Should().BeOfType<PdfStrokeRect>();
                page.Ops.Skip(1).SkipLast(1).Should().Contain(op => op is PdfText);
            }

            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).First());
            CountNonWhitePixels(bitmap).Should().BeGreaterThan(100);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesFirstAndEvenHeaderWatermarks()
        => Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.WidthPt = 260;
            doc.Page.HeightPt = 180;
            doc.Page.MarginTopPt = 18;
            doc.Page.MarginBottomPt = 18;
            doc.Page.DifferentFirstPage = true;
            doc.Page.DifferentOddEvenPages = true;
            doc.Page.UseHeaderWatermarkVariants = true;
            doc.Page.WatermarkOptions = new WatermarkOptions("DEFAULT");
            doc.FirstHeader = new HeaderFooter { WatermarkOptions = new WatermarkOptions("FIRST") };
            doc.EvenHeader = new HeaderFooter { WatermarkOptions = new WatermarkOptions("EVEN") };
            for (var i = 0; i < 30; i++)
                doc.Blocks.Add(new Paragraph($"Body line {i}"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            var pages = view.BuildPdfContent().Pages;
            pages.Count.Should().BeGreaterThanOrEqualTo(3);
            for (var i = 0; i < pages.Count; i++)
            {
                var marks = FlattenPdfOps(pages[i].Ops).OfType<PdfText>()
                    .Select(text => text.Text).Where(text => text is "FIRST" or "EVEN" or "DEFAULT");
                marks.Should().Equal(i == 0 ? "FIRST" : i % 2 == 1 ? "EVEN" : "DEFAULT");
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesOwningSectionWatermark()
        => Session.Dispatch(() =>
        {
            foreach (var (first, last) in new (string?, string?)[]
                { ("FIRST", "LAST"), ("FIRST", null), (null, "LAST") })
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.Page.WatermarkOptions = last is null ? null : new WatermarkOptions(last);
                var firstPage = new PageSettings
                {
                    WatermarkOptions = first is null ? null : new WatermarkOptions(first)
                };
                document.Blocks.Add(new Paragraph("First body")
                {
                    SectionBreak = new Section(firstPage, SectionBreakKind.NextPage)
                });
                document.Blocks.Add(new Paragraph("Last body"));
                var view = new DocumentView();
                view.LoadDocument(document);
                var pages = view.BuildPdfContent().Pages;
                pages.Should().HaveCount(2);
                string[] Watermarks(int page) => FlattenPdfOps(pages[page].Ops)
                    .OfType<PdfText>().Select(text => text.Text)
                    .Where(text => text is "FIRST" or "LAST").ToArray();
                Watermarks(0).Should().Equal(first is null ? [] : new[] { first });
                Watermarks(1).Should().Equal(last is null ? [] : new[] { last });
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesPictureWatermarkGeometryRotationAndOpacity() =>
        Session.Dispatch(() =>
        {
            var imageBytes = SolidPng(SKColors.Green);
            using var sourceBitmap = SKBitmap.Decode(imageBytes);
            sourceBitmap.Width.Should().Be(16);
            sourceBitmap.Height.Should().Be(8);
            var document = TextDocument.CreateEmpty();
            document.Page.WidthPt = 612;
            document.Page.HeightPt = 792;
            document.Page.WatermarkOptions = new WatermarkOptions(string.Empty)
            {
                ImageBytes = imageBytes,
                Layout = WatermarkLayout.Diagonal,
                Opacity = 0.4,
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var clip = pdf.Pages.Single().Ops[0]
                .Should().BeOfType<PdfClipGroup>().Subject;
            var image = clip.Ops.Single().Should().BeOfType<PdfImage>().Subject;

            new[] { image.X, image.Y, image.Width, image.Height }
                .Should().BeEquivalentTo([107.1, 296.55, 397.8, 198.9], options => options
                    .Using<double>(context => context.Subject.Should().BeApproximately(context.Expectation, 0.01))
                    .WhenTypeIs<double>());
            image.RotationDegrees.Should().Be(-45);
            image.Opacity.Should().Be(0.4);
            image.ContentType.Should().Be("image/png");
            image.ImageBytes.Should().NotBeEmpty();
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            using var rendered = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var greenPixels = 0;
            for (var y = 0; y < rendered.Height; y++)
            for (var x = 0; x < rendered.Width; x++)
            {
                var pixel = rendered.GetPixel(x, y);
                if (pixel.Green > pixel.Red + 20 && pixel.Green > pixel.Blue + 20)
                    greenPixels++;
            }
            greenPixels.Should().BeGreaterThan(100);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_SuppressesImportedNativeVmlTextWatermark() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.WatermarkOptions = new WatermarkOptions("STALE")
            {
                NativeVmlTextPathXml = "<v:textpath string=\"STALE\" />",
            };

            var view = new DocumentView();
            view.LoadDocument(document);

            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfClipGroup>()
                .Should().BeEmpty();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesResolvedLineNumbersBeforeBodyText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.LineNumberMode = LineNumberMode.Continuous;
            document.Page.LineNumberStartAt = 3;
            document.Page.LineNumberCountBy = 2;
            document.Blocks.Add(new Paragraph("First"));
            document.Blocks.Add(new Paragraph("Suppressed")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    SuppressLineNumbers = true,
                    SuppressLineNumbersIsSet = true,
                },
            });
            document.Blocks.Add(new Paragraph("Third"));
            document.Blocks.Add(new Paragraph("Fourth"));
            document.Blocks.Add(new Paragraph("Fifth"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.Single().Ops.ToList();
            var lineNumbers = ops.OfType<PdfText>()
                .Where(text => text.Color == new PdfColor(0x60, 0x60, 0x60))
                .ToArray();

            lineNumbers.Select(text => text.Text).Should().Equal("4", "6");
            lineNumbers.Should().OnlyContain(text => text.FontSize == 8 && text.X < document.Page.MarginLeftPt);
            ops.IndexOf(lineNumbers[0]).Should().BeLessThan(
                ops.FindIndex(op => op is PdfText text && text.Text.Contains("First", StringComparison.Ordinal)));
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var gutterRight = (int)Math.Ceiling(document.Page.MarginLeftPt * 96 / 72);
            var gutterInk = 0;
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < gutterRight; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red < 180 && pixel.Green < 180 && pixel.Blue < 180)
                    gutterInk++;
            }
            gutterInk.Should().BeGreaterThan(3);

            document.Page.LineNumberDistanceTwips = 225;
            view.LoadDocument(document);
            var spacedNumber = view.BuildPdfContent().Pages.Single().Ops.OfType<PdfText>()
                .First(text => text.Color == new PdfColor(0x60, 0x60, 0x60));
            spacedNumber.X.Should().BeApproximately(lineNumbers[0].X - 5.25, 0.01);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RestartsLineNumbersOnEachPdfPage() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 260;
            document.Page.HeightPt = 180;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;
            document.Page.LineNumberMode = LineNumberMode.RestartEachPage;
            document.Page.LineNumberStartAt = 2;
            document.Page.LineNumberCountBy = 1;
            for (var index = 0; index < 30; index++)
                document.Blocks.Add(new Paragraph($"Numbered line {index + 1}"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();

            pdf.Pages.Should().HaveCountGreaterThan(1);
            foreach (var page in pdf.Pages)
            {
                page.Ops.OfType<PdfText>()
                    .Where(text => text.Color == new PdfColor(0x60, 0x60, 0x60))
                    .Select(text => text.Text)
                    .First()
                    .Should().Be("2");
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RestartsLineNumbersAtAContinuousSectionBoundary() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var firstSectionPage = new PageSettings
            {
                LineNumberMode = LineNumberMode.RestartEachSection,
                LineNumberStartAt = 4,
            };
            document.Page.LineNumberMode = LineNumberMode.RestartEachSection;
            document.Page.LineNumberStartAt = 9;
            document.Blocks.Add(new Paragraph("First section")
            {
                SectionBreak = new Section(firstSectionPage, SectionBreakKind.Continuous),
            });
            document.Blocks.Add(new Paragraph("Second section"));

            var view = new DocumentView();
            view.LoadDocument(document);
            var lineNumbers = view.BuildPdfContent().Pages.Single().Ops.OfType<PdfText>()
                .Where(text => text.Color == new PdfColor(0x60, 0x60, 0x60))
                .Select(text => text.Text);

            lineNumbers.Should().Equal("4", "9");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_DoesNotEmitLineNumbersWhenDisabled() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Page.LineNumberMode = LineNumberMode.None;
            var view = new DocumentView();
            view.LoadDocument(document);

            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Should().NotContain(text => text.Color == new PdfColor(0x60, 0x60, 0x60));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesInlineChartWordArtAndSmartArtBeforeBodyText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();

            var chart = Chart.Create(
                ChartKind.Column,
                ["A", "B", "C"],
                [10.0, 25.0, 15.0],
                "Series 1",
                "Inline PDF Chart");
            chart.WidthPt = 220;
            chart.HeightPt = 120;
            var chartParagraph = new Paragraph();
            chartParagraph.Runs.Add(new Run(string.Empty, RunFormatting.Default) { Chart = chart });
            document.Blocks.Add(chartParagraph);

            var wordArt = new WordArt("Inline PDF WordArt", WordArtStyle.FillBlue, 26);
            var wordArtParagraph = new Paragraph();
            wordArtParagraph.Runs.Add(new Run(string.Empty, RunFormatting.Default) { WordArt = wordArt });
            document.Blocks.Add(wordArtParagraph);

            var smartArt = SmartArt.Create(SmartArtKind.Process, ["Plan", "Ship", "Review"]);
            smartArt.WidthPt = 260;
            smartArt.HeightPt = 110;
            var smartArtParagraph = new Paragraph();
            smartArtParagraph.Runs.Add(new Run(string.Empty, RunFormatting.Default) { SmartArt = smartArt });
            document.Blocks.Add(smartArtParagraph);
            document.Blocks.Add(new Paragraph("Tail body text"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.SelectMany(page => page.Ops).ToList();
            var flattened = FlattenPdfOps(ops).ToList();
            var texts = flattened.OfType<PdfText>().ToArray();
            var chartTitle = texts.Single(text => text.Text == "Inline PDF Chart");
            var planText = texts.Single(text => text.Text == "Plan");
            var shipText = texts.Single(text => text.Text == "Ship");
            var reviewText = texts.Single(text => text.Text == "Review");
            var tailText = texts.Single(text => text.Text.Contains("Tail body text", StringComparison.Ordinal));

            string.Concat(texts.Select(text => text.Text)).Should().Contain("Inline PDF WordArt");
            flattened.IndexOf(chartTitle).Should().BeLessThan(flattened.IndexOf(planText));
            flattened.IndexOf(planText).Should().BeLessThan(flattened.IndexOf(shipText));
            flattened.IndexOf(shipText).Should().BeLessThan(flattened.IndexOf(reviewText));
            flattened.IndexOf(reviewText).Should().BeLessThan(flattened.IndexOf(tailText));
            texts.Select(text => text.Text).Should().NotContain("SmartArt (Process)");
            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            using var rendered = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            CountNonWhitePixels(rendered).Should().BeGreaterThan(500);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_SmartArtLabelsScaleWithTheirDiagramViewport() =>
        Session.Dispatch(() =>
        {
            foreach (var (kind, layout) in new[]
            {
                (SmartArtKind.List, "list1"),
                (SmartArtKind.Hierarchy, "orgchart1"),
                (SmartArtKind.List, "cycle1"),
                (SmartArtKind.List, "pyramid1")
            })
            foreach (var width in new[] { 120.0, 240.0 })
            {
                var art = SmartArt.Create(kind, ["Alpha", "Beta", "Gamma", "Delta"]);
                art.LayoutId = layout;
                art.WidthPt = width;
                art.HeightPt = width / 2;
                art.ColorSchemeId = "accent2";
                art.StyleId = "flat1";
                var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
                var geometryWidth = plan.HierarchyGeometry?.NaturalWidth ?? plan.LayoutGeometry!.NaturalWidth;
                var geometryHeight = plan.HierarchyGeometry?.NaturalHeight ?? plan.LayoutGeometry!.NaturalHeight;
                var widthDip = width * 96 / 72;
                var heightDip = widthDip / 2;
                var inset = layout is "orgchart1" or "pyramid1" ? 0 : Math.Min(6, Math.Min(widthDip, heightDip) / 4);
                var scale = Math.Min((widthDip - 2 * inset) / geometryWidth, (heightDip - 2 * inset) / geometryHeight);
                if (layout == "pyramid1" && geometryWidth == 300 && geometryHeight == 150)
                    scale *= 0.75;

                var document = TextDocument.CreateEmpty();
                document.Paragraphs.Single().Runs.Add(new Run(string.Empty, RunFormatting.Default) { SmartArt = art });
                var view = new DocumentView();
                view.LoadDocument(document);
                var label = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops))
                    .OfType<PdfText>().Single(text => text.Text == "Alpha");
                label.FontSize.Should().BeApproximately(Math.Max(1, plan.Nodes[0].FontSizeDip * scale * 72 / 96), 0.001);
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_WrapsSmartArtLabelsWithinTheNode() =>
        Session.Dispatch(() =>
        {
            var art = SmartArt.Create(SmartArtKind.List, ["A long label with several words that should wrap"]);
            art.LayoutId = "list1";
            art.WidthPt = 150;
            art.HeightPt = 100;
            var document = TextDocument.CreateEmpty();
            document.Paragraphs.Single().Runs.Add(new Run(string.Empty, RunFormatting.Default) { SmartArt = art });
            var view = new DocumentView();
            view.LoadDocument(document);

            var labels = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops))
                .OfType<PdfText>().Where(text => !string.IsNullOrWhiteSpace(text.Text)).ToList();
            labels.Count.Should().BeGreaterThan(1);
            labels.Select(text => text.Y).Distinct().Count().Should().BeGreaterThan(1);
            string.Join(" ", labels.Select(text => text.Text)).Should().Be("A long label with several words that should wrap");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_NativeSmartArtLayoutsHaveNoDiagnosticFrameOrCaption() =>
        Session.Dispatch(() =>
        {
            foreach (var (kind, layout) in new[]
            {
                (SmartArtKind.List, "list1"),
                (SmartArtKind.Process, "process1"),
                (SmartArtKind.Hierarchy, "orgchart1"),
                (SmartArtKind.List, "cycle1"),
                (SmartArtKind.List, "matrix1")
            })
            {
                var art = SmartArt.Create(kind, ["Alpha", "Beta", "Gamma"]);
                art.LayoutId = layout;
                var document = TextDocument.CreateEmpty();
                document.Paragraphs.Single().Runs.Add(new Run(string.Empty, RunFormatting.Default) { SmartArt = art });
                var view = new DocumentView();
                view.LoadDocument(document);

                var ops = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToList();
                var texts = ops.OfType<PdfText>().Select(text => text.Text).ToArray();
                texts.Should().Contain("Alpha").And.Contain("Beta").And.Contain("Gamma");
                texts.Should().NotContain(text => text.StartsWith("SmartArt (", StringComparison.Ordinal));
                ops.OfType<PdfFillRect>().Should().NotContain(fill => fill.Color == new PdfColor(0xF9, 0xF9, 0xF9));
                ops.OfType<PdfPath>().Should().NotBeEmpty();
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_SmartArtShadowsRetainBlurAndDiagonalDepth() =>
        Session.Dispatch(() =>
        {
            var art = SmartArt.Create(SmartArtKind.List, ["Alpha", "Beta"]);
            art.LayoutId = "list1";
            art.StyleId = "moderate1";
            var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
            var document = TextDocument.CreateEmpty();
            document.Paragraphs.Single().Runs.Add(new Run(string.Empty, RunFormatting.Default) { SmartArt = art });
            var view = new DocumentView();
            view.LoadDocument(document);

            var shadows = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops))
                .OfType<PdfEffectGroup>().Where(effect => effect.Kind == PdfEffectKind.Shadow).ToList();
            shadows.Should().HaveCount(2);
            var node = plan.Nodes[0];
            var shadow = shadows[0].Parameters;
            shadow.Opacity.Should().BeApproximately(node.ShadowOpacity * node.FillOpacity, 0.0001);
            shadow.Radius.Should().BeApproximately(node.ShadowBlur * 0.75, 0.0001);
            shadow.OffsetX.Should().BeApproximately(node.ShadowDepth / Math.Sqrt(2) * 0.75, 0.0001);
            shadow.OffsetY.Should().BeApproximately(-shadow.OffsetX, 0.0001);
            shadows[0].Ops.Should().ContainSingle().Which.Should().BeOfType<PdfPath>();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_NativeColorfulProcessUsesFullAnchorWithoutDiagnosticChrome() =>
        Session.Dispatch(() =>
        {
            var art = SmartArt.Create(SmartArtKind.Process, ["Plan", "Build", "Review"]);
            art.LayoutId = "process1";
            art.ColorSchemeId = "colorful1";
            art.StyleId = "simple1";
            var document = TextDocument.CreateEmpty();
            document.Paragraphs.Single().Runs.Add(new Run(string.Empty, RunFormatting.Default) { SmartArt = art });
            var view = new DocumentView();
            view.LoadDocument(document);

            var ops = FlattenPdfOps(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToList();
            ops.OfType<PdfText>().Select(text => text.Text).Should().Contain("Plan").And.Contain("Build").And.Contain("Review");
            ops.OfType<PdfText>().Select(text => text.Text).Should().NotContain("SmartArt (Process)");
            ops.OfType<PdfPath>().Should().HaveCount(5, "three nodes and two filled arrowheads are vector paths");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_UsesResolvedLinkedPreviewWithoutEmbeddingItInTheModel() =>
        Session.Dispatch(() =>
        {
            var preview = SolidPng(SKColors.Red);
            var image = new InlineImage([], 72, 36)
            {
                LinkedImageTarget = "linked.png",
                ResolvedLinkedImageBytes = preview
            };
            var document = TextDocument.CreateEmpty();
            document.Paragraphs.Single().Runs.Add(Run.FromImage(image));
            var view = new DocumentView();
            view.LoadDocument(document);

            var imageOp = view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                .OfType<PdfImage>().Single();

            imageOp.ImageBytes.Should().BeSameAs(preview);
            image.Bytes.Should().BeEmpty();
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesLaidOutInlineImageWithSharedCropOpacityRotationAndOrdering() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();

            var table = Table.Create(1, 1);
            table.Formatting = TableFormatting.Default with { Borders = true };
            table.Rows[0].Cells[0] = new TableCell("Surface");
            document.Blocks.Add(table);

            var image = new InlineImage(SolidPng(SKColors.Red), 180, 72)
            {
                CropLeft = 0.10,
                CropTop = 0.15,
                CropRight = 0.20,
                CropBottom = 0.05,
                TransparencyPct = 25,
                RotationAngle = 18,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Before"));
            paragraph.Runs.Add(Run.FromImage(image));
            paragraph.Runs.Add(new Run("After"));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var ops = pdf.Pages.SelectMany(page => page.Ops).ToList();
            var imageOp = ops.OfType<PdfImage>().Single();
            var imageIndex = ops.IndexOf(imageOp);

            imageOp.ContentType.Should().Be("image/png");
            imageOp.ImageBytes.Should().BeSameAs(image.Bytes);
            imageOp.SourceCrop.Should().Be(new PdfImageSourceCrop(0.10, 0.15, 0.20, 0.05));
            imageOp.Opacity.Should().BeApproximately(0.75, 0.001);
            imageOp.RotationDegrees.Should().BeApproximately(18, 0.001);
            imageOp.Width.Should().BeApproximately(view.InlineImageRects.Single().Width / (96.0 / 72.0), 0.001);
            ops.OfType<PdfEffectGroup>().Should().BeEmpty("pictures without reflection must retain the direct image path");
            imageIndex.Should().BeGreaterThan(0, "table surfaces must remain before the inline image");
            ops.Take(imageIndex).Any(op => op is PdfFillRect or PdfStrokeRect or PdfLine)
                .Should().BeTrue("table surfaces must remain before the inline image");
            ops.Skip(imageIndex + 1).Any(op => op is PdfText)
                .Should().BeTrue("the image pass must precede body text");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsPictureReflectionBeforeSourceAndBorderThroughSharedEffectGroup() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var image = new InlineImage(SolidPng(SKColors.Red), 72, 36)
            {
                ImportedEffects = new ShapeEffectLst
                {
                    HasReflection = true,
                    ReflectionStartAlpha = 45000,
                    ReflectionStartPosition = 12000,
                    ReflectionEndAlpha = 5000,
                    ReflectionEndPosition = 90000,
                    ReflectionDist = 19050,
                },
                BorderColorHex = "#C00000",
                BorderWidthPt = 2.25,
                RotationAngle = 17,
                FlipH = true,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(image));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var transform = pdf.Pages.Single().Ops.OfType<PdfRotationGroup>().Single();
            transform.RotationDegrees.Should().BeApproximately(17, 0.001);
            transform.FlipH.Should().BeTrue();
            transform.Ops.Should().HaveCount(3);

            var reflection = transform.Ops[0].Should().BeOfType<PdfEffectGroup>().Which;
            reflection.Kind.Should().Be(PdfEffectKind.Reflection);
            reflection.Parameters.Opacity.Should().BeApproximately(0.45, 0.001);
            reflection.Parameters.ReflectionEndOpacity.Should().BeApproximately(0.05, 0.001);
            reflection.Parameters.ReflectionStartPosition.Should().BeApproximately(0.12, 0.001);
            reflection.Parameters.ReflectionEndPosition.Should().BeApproximately(0.9, 0.001);
            reflection.Parameters.ReflectionGap.Should().BeApproximately(1.5, 0.001);
            reflection.Parameters.ReflectionDirectionDegrees.Should().Be(90);
            reflection.Parameters.ReflectionScaleY.Should().Be(-1);

            var reflectedImage = reflection.Ops.Should().ContainSingle().Which.Should().BeOfType<PdfImage>().Which;
            var sourceImage = transform.Ops[1].Should().BeOfType<PdfImage>().Which;
            reflectedImage.Should().BeSameAs(sourceImage);
            sourceImage.RotationDegrees.Should().Be(0);
            transform.Ops[2].Should().BeOfType<PdfStrokeRect>();

            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            SkiaPdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            SkiaPdfWriter.RenderPagesToPng(pdf).Single().Length.Should().BeGreaterThan(100);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesInlineShapeAndMixedInlineDrawingFamilies() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(new InlineImage(SolidPng(SKColors.Red), 48, 24)));

            var shape = Shape.TextBoxWith("Inline PDF Shape", 150, 60, "#4472C4");
            shape.OutlineColorHex = "#1F4E79";
            shape.OutlineWidthPt = 1.5;
            paragraph.Runs.Add(Run.FromShape(shape));

            var chart = Chart.Create(
                ChartKind.Column,
                ["A", "B"],
                [5.0, 9.0],
                "Series 1",
                "Mixed Inline Chart");
            chart.WidthPt = 180;
            chart.HeightPt = 90;
            paragraph.Runs.Add(new Run(string.Empty) { Chart = chart });
            document.Blocks.Add(paragraph);
            document.Blocks.Add(new Paragraph("Tail after mixed objects"));

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            view.InlineShapeCount.Should().Be(1);
            view.InlineChartCount.Should().Be(1);
            view.InlineShapeRects.Single().Should().Match<(Rect Rect, ShapeKind Kind, string? Text)>(item =>
                item.Kind == ShapeKind.TextBox
                && item.Text == "Inline PDF Shape"
                && item.Rect.Width > 0
                && item.Rect.Height > 0);

            var flattened = FlattenPdfOps(pdf.Pages.SelectMany(page => page.Ops)).ToList();
            var shapeFill = flattened.OfType<PdfFillRect>()
                .Single(fill => fill.Color == new PdfColor(0x44, 0x72, 0xC4)
                    && Math.Abs(fill.Width - 150) < 0.01
                    && Math.Abs(fill.Height - 60) < 0.01);
            var pdfTexts = flattened.OfType<PdfText>().ToList();
            string.Concat(pdfTexts.Select(text => text.Text)).Should().Contain("Inline PDF Shape");
            var shapeText = pdfTexts.First(text => text.Text.Contains("Inline", StringComparison.Ordinal));
            var chartTitle = flattened.OfType<PdfText>().Single(text => text.Text == "Mixed Inline Chart");
            var tail = flattened.OfType<PdfText>()
                .Single(text => text.Text.Contains("Tail after mixed objects", StringComparison.Ordinal));
            flattened.IndexOf(shapeFill).Should().BeLessThan(flattened.IndexOf(shapeText));
            flattened.IndexOf(shapeText).Should().BeLessThan(flattened.IndexOf(chartTitle));
            flattened.IndexOf(chartTitle).Should().BeLessThan(flattened.IndexOf(tail));

            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            using var rendered = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            CountNonWhitePixels(rendered).Should().BeGreaterThan(500);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RendersInlineImageThroughSharedSkiaBackend() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var image = new InlineImage(SolidPng(SKColors.Red), 144, 72);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(image));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pagePng = SkiaPdfWriter.RenderPagesToPng(view.BuildPdfContent()).Single();
            using var bitmap = SKBitmap.Decode(pagePng);
            var redPixels = 0;
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 80)
                    redPixels++;
            }

            redPixels.Should().BeGreaterThan(500, "the shared PDF renderer must paint the laid-out inline image");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesFloatingImagesWithSharedPageGeometryAndLayerOrder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 240;
            document.Page.HeightPt = 180;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;

            var behind = new InlineImage(SolidPng(SKColors.Red), 36, 24)
            {
                Wrapping = ImageWrapping.Behind,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 24,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 36,
                CropLeft = 0.10,
                CropTop = 0.05,
                CropRight = 0.15,
                CropBottom = 0.20,
                TransparencyPct = 25,
                RotationAngle = 12,
                ZOrderIndex = 1,
            };
            var front = new InlineImage(SolidPng(SKColors.Blue), 30, 20)
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 96,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 72,
                ZOrderIndex = 2,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Anchor text"));
            paragraph.Runs.Add(Run.FromImage(behind));
            paragraph.Runs.Add(Run.FromImage(front));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var ops = view.BuildPdfContent().Pages.Single().Ops.ToList();
            var images = ops.OfType<PdfImage>().ToList();
            images.Should().HaveCount(2);
            var textIndex = ops.FindIndex(op => op is PdfText text && text.Text.Contains("Anchor", StringComparison.Ordinal));
            var behindOp = images.Single(op => op.ImageBytes.SequenceEqual(behind.Bytes));
            var frontOp = images.Single(op => op.ImageBytes.SequenceEqual(front.Bytes));

            ops.IndexOf(behindOp).Should().BeLessThan(textIndex, "behind-text images must precede body glyphs");
            ops.IndexOf(frontOp).Should().BeGreaterThan(textIndex, "in-front images must follow body glyphs");
            behindOp.X.Should().BeApproximately(24, 0.001);
            behindOp.Y.Should().BeApproximately(120, 0.001);
            behindOp.Width.Should().BeApproximately(36, 0.001);
            behindOp.Height.Should().BeApproximately(24, 0.001);
            behindOp.SourceCrop.Should().Be(new PdfImageSourceCrop(0.10, 0.05, 0.15, 0.20));
            behindOp.Opacity.Should().BeApproximately(0.75, 0.001);
            behindOp.RotationDegrees.Should().BeApproximately(12, 0.001);
            frontOp.X.Should().BeApproximately(96, 0.001);
            frontOp.Y.Should().BeApproximately(88, 0.001);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesInlineAndFloatingImageFlipsThroughSharedTransforms() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 240;
            document.Page.HeightPt = 180;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;

            var inline = new InlineImage(SplitPng(SKColors.Red, SKColors.Blue), 48, 24)
            {
                FlipH = true,
            };
            var floating = new InlineImage(SplitPng(SKColors.Green, SKColors.Yellow), 36, 24)
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 120,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 72,
                RotationAngle = 17,
                FlipV = true,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(inline));
            paragraph.Runs.Add(Run.FromImage(floating));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1000));

            var pdf = view.BuildPdfContent();
            var transforms = pdf.Pages.Single().Ops.OfType<PdfRotationGroup>().ToList();
            var inlineTransform = transforms.Single(group => group.FlipH);
            var floatingTransform = transforms.Single(group => group.FlipV);

            inlineTransform.RotationDegrees.Should().Be(0);
            var inlineImage = inlineTransform.Ops.Should().ContainSingle().Which.Should().BeOfType<PdfImage>()
                .Which;
            inlineImage.RotationDegrees.Should().Be(0);
            floatingTransform.RotationDegrees.Should().BeApproximately(17, 0.001);
            floatingTransform.Ops.Should().ContainSingle().Which.Should().BeOfType<PdfImage>()
                .Which.RotationDegrees.Should().Be(0);

            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            SkiaPdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));

            using var rendered = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            var scale = 96.0 / 72.0;
            var sampleY = (int)Math.Round((pdf.Pages[0].HeightPoints
                - (inlineImage.Y + inlineImage.Height / 2.0)) * scale);
            var leftPixel = rendered.GetPixel(
                (int)Math.Round((inlineImage.X + inlineImage.Width * 0.25) * scale),
                sampleY);
            var rightPixel = rendered.GetPixel(
                (int)Math.Round((inlineImage.X + inlineImage.Width * 0.75) * scale),
                sampleY);
            leftPixel.Blue.Should().BeGreaterThan(200, "the blue source half must move to the left");
            leftPixel.Red.Should().BeLessThan(80);
            rightPixel.Red.Should().BeGreaterThan(200, "the red source half must move to the right");
            rightPixel.Blue.Should().BeLessThan(80);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesPictureBorderColorWidthDashAndTransform() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var image = new InlineImage(SolidPng(SKColors.White), 72, 36)
            {
                BorderColorHex = "#C00000",
                BorderWidthPt = 2.25,
                BorderDash = "lgDashDot",
                RotationAngle = 23,
                FlipH = true,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(image));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);

            var pdf = view.BuildPdfContent();
            var transform = pdf.Pages.Single().Ops.OfType<PdfRotationGroup>().Single();
            transform.RotationDegrees.Should().BeApproximately(23, 0.001);
            transform.FlipH.Should().BeTrue();
            transform.Ops.OfType<PdfImage>().Should().ContainSingle()
                .Which.RotationDegrees.Should().Be(0);
            var border = transform.Ops.OfType<PdfStrokeRect>().Should().ContainSingle().Which;
            border.Color.Should().Be(new PdfColor(0xC0, 0x00, 0x00));
            border.LineWidth.Should().BeApproximately(2.25, 0.001);
            border.Dash!.Segments.Should().Equal(18, 6.75, 2.25, 6.75);

            PortablePdfWriter.WriteToBytes(pdf).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            using var rendered = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(pdf, dpi: 96).Single());
            rendered.Pixels.Count(pixel => pixel.Red > 140 && pixel.Green < 80 && pixel.Blue < 80)
                .Should().BeGreaterThan(50, "the authored red picture border must reach the rendered page");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_IncludesFloatingShapesAsVectorGeometryTextAndMergedLayering() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 240;
            document.Page.HeightPt = 180;
            document.Page.MarginLeftPt = 18;
            document.Page.MarginRightPt = 18;
            document.Page.MarginTopPt = 18;
            document.Page.MarginBottomPt = 18;

            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Body text between drawing layers"));
            var behind = new Shape(ShapeKind.Ellipse, 48, 36, "#FF0000")
            {
                OutlineColorHex = "#000000",
                OutlineWidthPt = 1.5,
                Placement = new FloatingPlacement
                {
                    Wrapping = ImageWrapping.Behind,
                    HorizontalAnchor = HorizontalAnchor.Page,
                    HorizontalOffsetPt = 24,
                    VerticalAnchor = VerticalAnchor.Page,
                    VerticalOffsetPt = 30,
                    ZOrderIndex = 1,
                },
            };
            var front = Shape.TextBoxWith("Vector shape text", 72, 36, "#00AA00");
            front.OutlineColorHex = "#0000FF";
            front.OutlineWidthPt = 2;
            front.Placement = new FloatingPlacement
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 96,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 42,
                ZOrderIndex = 3,
            };
            paragraph.Runs.Add(Run.FromShape(behind));
            paragraph.Runs.Add(Run.FromShape(front));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var ops = view.BuildPdfContent().Pages.Single().Ops.ToList();
            var bodyIndex = ops.FindIndex(op => op is PdfText text
                && text.Text.Contains("Body text", StringComparison.Ordinal));
            var shapeTextIndex = ops.FindIndex(op => op is PdfText text
                && text.Text.Contains("Vector", StringComparison.Ordinal));

            var ellipse = ops.OfType<PdfFillEllipse>().Single(op => op.Color == new PdfColor(255, 0, 0));
            var ellipseOutline = ops.OfType<PdfStrokeEllipse>().Single(op => op.Color == PdfColor.Black);
            var rectangle = ops.OfType<PdfFillRect>().Single(op => op.Color == new PdfColor(0, 170, 0));
            var rectangleOutline = ops.OfType<PdfStrokeRect>().Single(op => op.Color == new PdfColor(0, 0, 255));

            ellipse.X.Should().BeApproximately(24, 0.001);
            ellipse.Y.Should().BeApproximately(114, 0.001);
            ellipse.Width.Should().BeApproximately(48, 0.001);
            ellipse.Height.Should().BeApproximately(36, 0.001);
            ellipseOutline.LineWidth.Should().BeApproximately(1.5, 0.001);
            rectangle.X.Should().BeApproximately(96, 0.001);
            rectangle.Y.Should().BeApproximately(102, 0.001);
            rectangle.Width.Should().BeApproximately(72, 0.001);
            rectangle.Height.Should().BeApproximately(36, 0.001);
            rectangleOutline.LineWidth.Should().BeApproximately(2, 0.001);
            ops.IndexOf(ellipse).Should().BeLessThan(bodyIndex, "behind shapes must precede body glyphs");
            ops.IndexOf(rectangle).Should().BeGreaterThan(bodyIndex, "in-front shapes must follow body glyphs");
            shapeTextIndex.Should().BeGreaterThan(
                ops.IndexOf(rectangle),
                "shape text should be emitted after the front shape; ops={0}",
                string.Join(",", ops.Select(op => op is PdfText text ? $"text:{text.Text}" : op.GetType().Name)));

            var pdfBytes = SkiaPdfWriter.WriteToBytes(view.BuildPdfContent());
            pdfBytes.Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsShapeAndWordArtEffectsThroughSharedGroups() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 300;
            document.Page.HeightPt = 220;

            var shape = Shape.TextBoxWith("Effects", 96, 48, "#4472C4");
            shape.Effects = new ShapeEffectLst
            {
                HasShadow = true,
                ShadowColorHex = "202020",
                ShadowAlpha = 55000,
                ShadowBlurRad = 76200,
                ShadowDist = 38100,
                ShadowDir = 2700000,
                HasGlow = true,
                GlowColorHex = "FF8000",
                GlowAlpha = 65000,
                GlowRad = 63500,
                HasSoftEdge = true,
                SoftEdgeRad = 38100,
                HasReflection = true,
                ReflectionBlurRad = 25400,
                ReflectionStartAlpha = 45000,
                ReflectionStartPosition = 12000,
                ReflectionEndAlpha = 5000,
                ReflectionEndPosition = 90000,
                ReflectionDist = 19050,
                ReflectionDir = 5400000,
                ReflectionFadeDir = 3000000,
                ReflectionScaleX = 85000,
                ReflectionScaleY = -95000,
                ReflectionSkewX = 600000,
                ReflectionSkewY = -300000,
                HasBevel = true,
                BevelW = 38100,
                BevelH = 50800,
            };
            shape.Placement = new FloatingPlacement
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 24,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 32,
            };

            var groupedWordArt = new WordArt("Glow", WordArtStyle.GlowGold, 28);
            var group = new DrawingGroup { WidthPt = 160, HeightPt = 80 };
            group.Children.Add(groupedWordArt);
            group.ChildOffsets.Add((12, 12));

            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromShape(shape));
            paragraph.Runs.Add(Run.FromDrawingGroup(group));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(900, 1200));

            static IEnumerable<PdfDrawOp> Descendants(IEnumerable<PdfDrawOp> ops)
            {
                foreach (var op in ops)
                {
                    yield return op;
                    switch (op)
                    {
                        case PdfRotationGroup rotation:
                            foreach (var child in Descendants(rotation.Ops))
                                yield return child;
                            break;
                        case PdfClipGroup clip:
                            foreach (var child in Descendants(clip.Ops))
                                yield return child;
                            break;
                        case PdfEffectGroup effect:
                            foreach (var child in Descendants(effect.Ops))
                                yield return child;
                            break;
                    }
                }
            }

            var operations = Descendants(view.BuildPdfContent().Pages.SelectMany(page => page.Ops)).ToArray();
            operations.OfType<PdfEffectGroup>().Select(effect => effect.Kind)
                .Should().Contain([PdfEffectKind.Shadow, PdfEffectKind.Glow, PdfEffectKind.SoftEdge,
                    PdfEffectKind.Reflection, PdfEffectKind.Bevel]);
            operations.OfType<PdfEffectGroup>().Should().Contain(effect => effect.Parameters.Opacity > 0);
            var bevel = operations.OfType<PdfEffectGroup>().Single(effect => effect.Kind == PdfEffectKind.Bevel);
            bevel.Parameters.BevelWidth.Should().BeApproximately(3, 0.001);
            bevel.Parameters.BevelHeight.Should().BeApproximately(4, 0.001);
            PdfRenderGeometry.GetBevelBands(bevel).Should().HaveCount(8);
            var reflection = operations.OfType<PdfEffectGroup>().Single(effect => effect.Kind == PdfEffectKind.Reflection);
            reflection.Parameters.Radius.Should().BeApproximately(2, 0.001);
            reflection.Parameters.ReflectionEndOpacity.Should().BeApproximately(0.05, 0.001);
            reflection.Parameters.ReflectionStartPosition.Should().BeApproximately(0.12, 0.001);
            reflection.Parameters.ReflectionEndPosition.Should().BeApproximately(0.9, 0.001);
            reflection.Parameters.ReflectionFadeDirectionDegrees.Should().BeApproximately(50, 0.001);
            reflection.Parameters.ReflectionScaleX.Should().BeApproximately(0.85, 0.001);
            reflection.Parameters.ReflectionScaleY.Should().BeApproximately(-0.95, 0.001);
            reflection.Parameters.ReflectionSkewXDegrees.Should().BeApproximately(10, 0.001);
            reflection.Parameters.ReflectionSkewYDegrees.Should().BeApproximately(-5, 0.001);
            operations.OfType<PdfText>().Select(text => text.Text).Should().Contain(text => text.Contains("Effects", StringComparison.Ordinal));
            string.Concat(operations.OfType<PdfText>().Select(text => text.Text))
                .Should().Contain("Glow");

            var content = view.BuildPdfContent();
            PortablePdfWriter.WriteToBytes(content).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            SkiaPdfWriter.WriteToBytes(content).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            SkiaPdfWriter.RenderPagesToPng(content).Single().Length.Should().BeGreaterThan(100);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesFloatingShapeFlipsAndDashStyle() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 240;
            document.Page.HeightPt = 180;

            var shape = Shape.TextBoxWith("Flipped dashed shape", 72, 36, "#00AA00");
            shape.OutlineColorHex = "#0000FF";
            shape.OutlineWidthPt = 2;
            shape.OutlineDash = "dashDot";
            shape.RotationAngle = 17;
            shape.FlipH = true;
            shape.FlipV = true;
            shape.Placement = new FloatingPlacement
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 48,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 42,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var group = view.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfRotationGroup>()
                .Single();
            group.FlipH.Should().BeTrue();
            group.FlipV.Should().BeTrue();
            group.RotationDegrees.Should().BeApproximately(17, 0.001);

            var outline = group.Ops.OfType<PdfStrokeRect>().Single();
            outline.Dash.Should().NotBeNull();
            outline.Dash!.Segments.Should().Equal(8, 6, 2, 6);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_TracksMixedSpacingInContextuallyShapedTextBox() =>
        Session.Dispatch(() =>
        {
            double HebrewX(double spacing)
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                var shape = new Shape(ShapeKind.TextBox, 200, 80, "#FFFFFF")
                {
                    Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
                };
                var text = new Paragraph();
                text.Runs.Add(new Run("\u05d0\u05d1 ", RunFormatting.Default with { FontSizePt = 12 }));
                text.Runs.Add(new Run("ab", RunFormatting.Default with { FontSizePt = 12, CharacterSpacingPt = spacing }));
                shape.TextParagraphs.Add(text);
                var anchor = new Paragraph();
                anchor.Runs.Add(Run.FromShape(shape));
                document.Blocks.Add(anchor);
                var view = new DocumentView();
                view.LoadDocument(document);
                view.Measure(new global::Avalonia.Size(800, 1200));
                return view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>()
                    .Single(p => p.Text == "\u05d0\u05d1").X;
            }

            HebrewX(2).Should().BeGreaterThan(HebrewX(0) + 2);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsTextBoxTabLeaderWithoutCollapsingTextGap() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 144, 80, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var text = new Paragraph
            {
                Formatting = new ParagraphFormatting { TabStops = [new TabStop(72, TabStopAlignment.Left, TabLeader.Dashes)] }
            };
            text.Runs.Add(new Run("A\tB", RunFormatting.Default with { ColorHex = "#C00000" }));
            shape.TextParagraphs.Add(text);
            var anchor = new Paragraph();
            anchor.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(anchor);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var ops = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).ToArray();
            var leader = ops.OfType<PdfPath>().Single(p => p.StrokeColor == new PdfColor(0xC0, 0, 0));
            leader.StrokeDash.Should().NotBeNull();
            var letters = ops.OfType<PdfText>().Where(p => p.Text is "A" or "B").OrderBy(p => p.X).ToArray();
            letters.Should().HaveCount(2);
            (letters[1].X - letters[0].X).Should().BeGreaterThan(50);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsNativeShapedTextBoxDisplayCapitals() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 144, 80, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var text = new Paragraph();
            text.Runs.Add(new Run("\u05d0a", RunFormatting.Default with { AllCaps = true }));
            shape.TextParagraphs.Add(text);
            var anchor = new Paragraph();
            anchor.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(anchor);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));
            var letters = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>();
            letters.Should().Contain(p => p.Text.Contains("A"));
            text.PlainText.Should().Be("\u05d0a");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsTrackedTextBoxCapitalsAtSeparatePositions() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 144, 80, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var text = new Paragraph();
            text.Runs.Add(new Run("ab", RunFormatting.Default with
            {
                AllCaps = true, CharacterSpacingPt = 2, FontSizePt = 10
            }));
            shape.TextParagraphs.Add(text);
            var anchor = new Paragraph();
            anchor.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(anchor);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));
            var letters = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>()
                .Where(p => p.Text is "A" or "B").OrderBy(p => p.X).ToArray();
            letters.Should().HaveCount(2);
            letters[1].X.Should().BeGreaterThan(letters[0].X + 7);
            text.PlainText.Should().Be("ab");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsTextBoxCharacterShadingAndJoinedBorder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 144, 80, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var text = new Paragraph();
            text.Runs.Add(new Run("Decorated", RunFormatting.Default with
            {
                CharacterShadingHex = "#FFFF00", CharacterShadingPattern = ShadingPattern.Pct25,
                CharacterBorder = new ParagraphBorder("#C00000", 1) { LineStyle = BorderLineStyle.Dashed }
            }));
            shape.TextParagraphs.Add(text);
            var anchor = new Paragraph();
            anchor.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(anchor);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var ops = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).ToList();
            var shade = ops.OfType<PdfFillRectPattern>().Single(p => p.Pattern.CustomRecipe is not null);
            var borders = ops.OfType<PdfPath>().Where(p => p.StrokeColor == new PdfColor(0xC0, 0, 0)).ToArray();
            borders.Should().HaveCount(4);
            ops.IndexOf(shade).Should().BeLessThan(ops.IndexOf(borders[0]));
            ops.IndexOf(borders[0]).Should().BeLessThan(ops.FindIndex(p => p is PdfText t && t.Text.Contains("Decorated")));
            SkiaPdfWriter.WriteToBytes(view.BuildPdfContent()).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ExportsTextBoxParagraphShadingAndBorderBeforeText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var shape = new Shape(ShapeKind.TextBox, 144, 80, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var text = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with
                {
                    ShadingColorHex = "#FFFF00", ShadingPattern = ShadingPattern.Pct25,
                    Border = new ParagraphBorder("#C00000", 1, BottomOnly: true)
                    { LineStyle = BorderLineStyle.Dashed }
                }
            };
            text.Runs.Add(new Run("Decorated"));
            shape.TextParagraphs.Add(text);
            var anchor = new Paragraph();
            anchor.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(anchor);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var ops = view.BuildPdfContent().Pages.SelectMany(p => p.Ops).ToList();
            var shade = ops.OfType<PdfFillRectPattern>().Single(p => p.Pattern.CustomRecipe is not null);
            shade.Pattern.CustomRecipe!.Primitives.Should().HaveCount(5);
            var border = ops.OfType<PdfPath>().Single(p => p.StrokeDash is not null
                && p.StrokeColor == new PdfColor(0xC0, 0, 0));
            ops.IndexOf(shade).Should().BeLessThan(ops.IndexOf(border));
            ops.IndexOf(border).Should().BeLessThan(ops.FindIndex(p => p is PdfText t && t.Text.Contains("Decorated")));
            SkiaPdfWriter.WriteToBytes(view.BuildPdfContent()).Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_PreservesFloatingShapePatternForegroundBackgroundOutlineAndText() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 240;
            document.Page.HeightPt = 180;

            var shape = Shape.TextBoxWith("Pattern text", 84, 42, "#FFFFFF");
            shape.ExtendedFill = ShapeFill.Patterned("pct50", "#C00000", "#FFFFFF");
            shape.OutlineColorHex = "#000000";
            shape.OutlineWidthPt = 1.5;
            shape.OutlineDash = "dash";
            shape.RotationAngle = 21;
            shape.Placement = new FloatingPlacement
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 48,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 42,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromShape(shape));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1200));

            var group = view.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfRotationGroup>()
                .Single();
            var fill = group.Ops.OfType<PdfFillRectPattern>().Single();
            var outline = group.Ops.OfType<PdfStrokeRect>().Single();

            fill.Pattern.Kind.Should().Be(PdfPatternKind.DownDiagonal);
            fill.Pattern.Foreground.Should().Be(new PdfColor(0xC0, 0x00, 0x00));
            fill.Pattern.Background.Should().Be(new PdfColor(0xFF, 0xFF, 0xFF));
            fill.Pattern.TileWidth.Should().BeApproximately(8 / (96.0 / 72.0), 0.001);
            outline.Dash!.Segments.Should().Equal(6, 4.5);
            string.Concat(group.Ops.OfType<PdfText>().Select(op => op.Text)).Should().Contain("Pattern text");

            var pdfBytes = SkiaPdfWriter.WriteToBytes(view.BuildPdfContent());
            pdfBytes.Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RecursivelyExportsNestedGroupChildrenWithTransformsBoundsAndOrder() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 300;
            document.Page.HeightPt = 220;

            var inner = new DrawingGroup
            {
                WidthPt = 84,
                HeightPt = 52,
                RotationAngle = 19,
                FlipH = true,
            };
            var patternedEllipse = new Shape(ShapeKind.Ellipse, 36, 24, "#FFFFFF")
            {
                OutlineColorHex = "#000000",
                OutlineWidthPt = 1.25,
                OutlineDash = "dash",
            };
            patternedEllipse.ExtendedFill = ShapeFill.Patterned("pct50", "#C00000", "#FFFFFF");
            var innerText = Shape.TextBoxWith("Nested", 42, 24, "#00AA00");
            innerText.OutlineColorHex = "#0000FF";
            innerText.OutlineWidthPt = 1.5;
            inner.Children.Add(patternedEllipse);
            inner.ChildOffsets.Add((4, 6));
            inner.Children.Add(innerText);
            inner.ChildOffsets.Add((40, 24));

            var outer = new DrawingGroup
            {
                WidthPt = 180,
                HeightPt = 100,
                RotationAngle = 27,
                FlipV = true,
                Placement = new FloatingPlacement
                {
                    Wrapping = ImageWrapping.InFront,
                    HorizontalAnchor = HorizontalAnchor.Page,
                    HorizontalOffsetPt = 30,
                    VerticalAnchor = VerticalAnchor.Page,
                    VerticalOffsetPt = 40,
                    ZOrderIndex = 7,
                },
            };
            outer.Children.Add(inner);
            outer.ChildOffsets.Add((20, 15));
            var frontShape = Shape.TextBoxWith("Front child", 54, 28, "#4472C4");
            frontShape.RotationAngle = -11;
            frontShape.FlipH = true;
            frontShape.OutlineColorHex = "#ED7D31";
            frontShape.OutlineWidthPt = 2;
            outer.Children.Add(frontShape);
            outer.ChildOffsets.Add((112, 62));

            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromDrawingGroup(outer));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(900, 1200));

            var pageOps = view.BuildPdfContent().Pages.Single().Ops;
            var outerTransform = pageOps.OfType<PdfRotationGroup>().Single();
            outerTransform.RotationDegrees.Should().BeApproximately(27, 0.001);
            outerTransform.FlipV.Should().BeTrue();
            var outerClip = outerTransform.Ops.OfType<PdfClipGroup>().Single();
            outerClip.Width.Should().BeApproximately(180, 0.001);
            outerClip.Height.Should().BeApproximately(100, 0.001);
            outerClip.Ops.Should().HaveCount(2, "group list order must remain the PDF z-order");

            var innerTransform = outerClip.Ops[0].Should().BeOfType<PdfRotationGroup>().Subject;
            innerTransform.RotationDegrees.Should().BeApproximately(19, 0.001);
            innerTransform.FlipH.Should().BeTrue();
            var innerClip = innerTransform.Ops.OfType<PdfClipGroup>().Single();
            innerClip.Width.Should().BeApproximately(84, 0.001);
            innerClip.Height.Should().BeApproximately(52, 0.001);
            innerClip.Ops.OfType<PdfFillEllipsePattern>().Should().ContainSingle();
            innerClip.Ops.OfType<PdfStrokeEllipse>().Single().Dash!.Segments.Should().Equal(5, 3.75);
            string.Concat(innerClip.Ops.OfType<PdfText>().Select(op => op.Text)).Should().Contain("Nested");

            var frontOps = outerClip.Ops.Skip(1).ToArray();
            frontOps.OfType<PdfRotationGroup>().Should().ContainSingle();
            var frontTransform = frontOps.OfType<PdfRotationGroup>().Single();
            frontTransform.RotationDegrees.Should().BeApproximately(-11, 0.001);
            frontTransform.FlipH.Should().BeTrue();
            string.Concat(frontTransform.Ops.OfType<PdfText>().Select(op => op.Text)).Should().Contain("Front child");

            var pdfBytes = SkiaPdfWriter.WriteToBytes(view.BuildPdfContent());
            pdfBytes.Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RecursivelyExportsGroupedChartSmartArtAndWordArtVectorPlans() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 320;
            document.Page.HeightPt = 240;

            var chart = Chart.Create(
                ChartKind.Line,
                ["Q1", "Q2", "Q3"],
                [2.0, 5.0, 3.0],
                seriesName: "Revenue",
                title: "Grouped chart");
            chart.WidthPt = 118;
            chart.HeightPt = 72;
            chart.ShowLegend = true;
            chart.QuickLayoutId = 5;

            var smartArt = SmartArt.Create(SmartArtKind.Process, ["Plan", "Ship", "Review"]);
            smartArt.WidthPt = 126;
            smartArt.HeightPt = 68;
            smartArt.LayoutId = "process1";
            smartArt.StyleId = "moderate1";

            var wordArt = new WordArt("Grouped WordArt", WordArtStyle.GlowGold, 24)
            {
                Warp = WordArtWarp.Wave1,
                RotationAngle = 9,
            };

            var inner = new DrawingGroup
            {
                WidthPt = 220,
                HeightPt = 150,
                RotationAngle = 16,
                FlipH = true,
            };
            inner.Children.Add(chart);
            inner.ChildOffsets.Add((8, 6));
            inner.Children.Add(smartArt);
            inner.ChildOffsets.Add((112, 8));
            inner.Children.Add(wordArt);
            inner.ChildOffsets.Add((34, 86));

            var outer = new DrawingGroup
            {
                WidthPt = 260,
                HeightPt = 180,
                RotationAngle = -12,
                FlipV = true,
                Placement = new FloatingPlacement
                {
                    Wrapping = ImageWrapping.InFront,
                    HorizontalAnchor = HorizontalAnchor.Page,
                    HorizontalOffsetPt = 26,
                    VerticalAnchor = VerticalAnchor.Page,
                    VerticalOffsetPt = 30,
                    ZOrderIndex = 4,
                },
            };
            outer.Children.Add(inner);
            outer.ChildOffsets.Add((18, 12));

            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromDrawingGroup(outer));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(900, 1200));

            var pageOps = view.BuildPdfContent().Pages.Single().Ops;
            var outerTransform = pageOps.OfType<PdfRotationGroup>().Single();
            outerTransform.RotationDegrees.Should().BeApproximately(-12, 0.001);
            outerTransform.FlipV.Should().BeTrue();
            var outerClip = outerTransform.Ops.OfType<PdfClipGroup>().Single();
            var innerTransform = outerClip.Ops.OfType<PdfRotationGroup>().Single();
            innerTransform.RotationDegrees.Should().BeApproximately(16, 0.001);
            innerTransform.FlipH.Should().BeTrue();
            var innerClip = innerTransform.Ops.OfType<PdfClipGroup>().Single();
            static IEnumerable<PdfDrawOp> Descendants(IEnumerable<PdfDrawOp> ops)
            {
                foreach (var op in ops)
                {
                    yield return op;
                    if (op is PdfRotationGroup rotation)
                    {
                        foreach (var child in Descendants(rotation.Ops))
                            yield return child;
                    }
                    else if (op is PdfClipGroup clip)
                    {
                        foreach (var child in Descendants(clip.Ops))
                            yield return child;
                    }
                }
            }

            var childOps = Descendants(innerClip.Ops).ToArray();
            childOps.OfType<PdfLine>().Should().NotBeEmpty("the chart scene must remain vector geometry");
            childOps.OfType<PdfText>().Select(op => op.Text)
                .Should().Contain("Grouped chart");
            string.Concat(childOps.OfType<PdfText>().Select(op => op.Text))
                .Should().Contain("Grouped WordArt");
            childOps.OfType<PdfText>().Select(op => op.Text)
                .Should().Contain("Plan");
            childOps.OfType<PdfPath>().Should().NotBeEmpty("SmartArt nodes must remain vector paths");
            childOps.OfType<PdfRotationGroup>().Any(group => Math.Abs(group.RotationDegrees - 9) < 0.001)
                .Should().BeTrue();

            var pdfBytes = SkiaPdfWriter.WriteToBytes(view.BuildPdfContent());
            pdfBytes.Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
            var portableBytes = PortablePdfWriter.WriteToBytes(view.BuildPdfContent());
            portableBytes.Should().StartWith(Encoding.ASCII.GetBytes("%PDF-"));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_RendersFloatingImagesAtTheirPageSpacePixels() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Page.WidthPt = 200;
            document.Page.HeightPt = 160;
            document.Page.MarginLeftPt = 12;
            document.Page.MarginRightPt = 12;
            document.Page.MarginTopPt = 12;
            document.Page.MarginBottomPt = 12;

            var image = new InlineImage(SolidPng(SKColors.Yellow), 40, 30)
            {
                Wrapping = ImageWrapping.InFront,
                HorizontalAnchor = HorizontalAnchor.Page,
                HorizontalOffsetPt = 20,
                VerticalAnchor = VerticalAnchor.Page,
                VerticalOffsetPt = 30,
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(image));
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(800, 1000));

            var png = SkiaPdfWriter.RenderPagesToPng(view.BuildPdfContent(), dpi: 96).Single();
            using var bitmap = SKBitmap.Decode(png);
            var scale = 96.0 / 72.0;
            var greenPixels = new List<(int X, int Y)>();
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 180 && pixel.Green > 180 && pixel.Blue < 180)
                    greenPixels.Add((x, y));
            }

            greenPixels.Should().NotBeEmpty("the floating image must be present in the rendered PDF page");
            var centerX = greenPixels.Average(pixel => pixel.X);
            var centerY = greenPixels.Average(pixel => pixel.Y);
            centerX.Should().BeApproximately((20 + 40 / 2.0) * scale, 2.0);
            centerY.Should().BeApproximately((30 + 30 / 2.0) * scale, 2.0);
        }, CancellationToken.None);

    private static byte[] SolidPng(SKColor color)
    {
        using var bitmap = new SKBitmap(16, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] SplitPng(SKColor left, SKColor right)
    {
        using var bitmap = new SKBitmap(16, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(left);
        using var paint = new SKPaint { Color = right };
        canvas.DrawRect(8, 0, 8, 8, paint);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static HeaderFooter ImageHeader(byte[] bytes, TextAlignment alignment)
    {
        var header = new HeaderFooter();
        var paragraph = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with { Alignment = alignment },
        };
        paragraph.Runs.Add(Run.FromImage(new InlineImage(bytes, 30, 12)
        {
            Wrapping = ImageWrapping.Inline,
        }));
        header.Paragraphs.Add(paragraph);
        return header;
    }

    private static int CountNonWhitePixels(SKBitmap bitmap)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red < 250 || pixel.Green < 250 || pixel.Blue < 250)
                count++;
        }

        return count;
    }

    private static IEnumerable<PdfDrawOp> FlattenPdfOps(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            yield return op;
            IReadOnlyList<PdfDrawOp>? children = op switch
            {
                PdfRotationGroup rotation => rotation.Ops,
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                PdfEffectGroup effect => effect.Ops,
                _ => null,
            };
            if (children is null)
                continue;
            foreach (var child in FlattenPdfOps(children))
                yield return child;
        }
    }
}
