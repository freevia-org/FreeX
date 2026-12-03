using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Proofing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using FreeW.Core.IO;

// Real Skia placements and serialized product PDFs; no dummy-font or guessed glyph-height oracle.
internal static class HeaderBodyAreaRegression
{
    private const double Scale = 4d / 3;
    private static readonly RunFormatting Format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };

    internal static async Task<int> RunAsync(string output, string? canonicalReferenceDocx = null,
        BodyApplicationLineSpacingProfile? bodyProfile = null)
    {
        Directory.CreateDirectory(output);
        var failures = new List<string>(); var cases = new List<object>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            var baseline = FirstBodyBaseline(View(Document(-1)));
            foreach (var blankCount in new[] { -1, 0, 1, 2 })
            {
                var id = blankCount < 0 ? "no-header" : $"inline-table-{blankCount}-authored-blanks";
                try
                {
                    var document = Document(blankCount); var story = document.Header;
                    var originalRoots = story?.OrderedBlocks!.ToArray();
                    var view = View(document);
                    var headerItems = Items(view);
                    var pageTop = SurfacePageTop(view);
                    var measuredEnd = HeaderPaintEnd(view, 0, blankCount > 0 ? 10 : 0);
                    var expectedInset = blankCount < 0 ? 0 : Math.Max(0, measuredEnd - 72 * Scale);
                    var actualBaseline = FirstBodyBaseline(view);
                    var actualInset = (actualBaseline - baseline) * Scale;
                    var start = failures.Count;
                    Check(Math.Abs(actualInset - expectedInset) < .05,
                        $"{id}: actual first-body inset {actualInset:F6}DIP must follow measured complete header extent {expectedInset:F6}DIP");
                    Check(document.Page.MarginTopPt == 72 && document.Page.HeaderDistancePt == 35.4,
                        id + ": layout must not rewrite authored margins/distance");
                    if (story is not null)
                    {
                        Check(story.OrderedBlocks!.SequenceEqual(originalRoots!), id + ": original ordered roots must survive layout");
                        Check(story.OrderedBlocks!.OfType<Paragraph>().All(p => p.Runs.Count == 0), id + ": no synthetic blank text");
                    }
                    using (var stream = File.Create(Path.Combine(output, id + ".pdf")))
                        FreeWAvaloniaPdfExport.Save(view, stream);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96));
                    bitmap.Render(view); bitmap.Save(Path.Combine(output, id + ".png"));
                    Check(Math.Abs(FirstBodyBaseline(view) - actualBaseline) < .001, id + ": repeated export/paint must be stable");
                    cases.Add(new { Id = id, Result = failures.Count == start ? "passed" : "failed", BaselinePt = actualBaseline,
                        MeasuredHeaderEndDip = measuredEnd, ExpectedInsetDip = expectedInset, ActualInsetDip = actualInset,
                        BlankHeightsDip = headerItems.Where(i => (string)Field(i, "Text")! == string.Empty).Select(i => (double)Field(i, "Height")!).ToArray() });
                }
                catch (Exception ex) { failures.Add(id + ": " + ex); cases.Add(new { Id = id, Result = "error" }); }
            }

            foreach (var size in new[] { 11d, 22d })
                Scenario($"explicit-line-spacing-mark-{size}", () =>
                {
                    var document = Document(1);
                    var blank = document.Header!.OrderedBlocks!.OfType<Paragraph>().Single();
                    blank.MarkFormatting = Format with { FontSizePt = size };
                    blank.Formatting = blank.Formatting with { LineSpacingIsSet = true, SpaceBeforePt = 6, SpaceAfterPt = 14 };
                    document.Page.HeaderDistancePt = 42;
                    var view = View(document);
                    var expected = Math.Max(0, HeaderPaintEnd(view, 0, 14) - 72 * Scale);
                    Check(Math.Abs((FirstBodyBaseline(view) - baseline) * Scale - expected) < .05, "explicit authored strut/spacing must drive reservation");
                    Check(blank.Runs.Count == 0 && blank.MarkFormatting.FontSizePt == size, "mark-only source must remain untouched");
                    Save(view, $"explicit-line-spacing-mark-{size}", output);
                });

            Scenario("zero-root-active-chrome", () =>
            {
                var document = Document(-1); document.Header = HeaderFooter.FromOrderedBlocks([]);
                document.Page.HeaderDistancePt = 120;
                var view = View(document); view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
                Check(Items(view).Length > 0, "active empty story must still have editable chrome");
                Check(Math.Abs(FirstBodyBaseline(view) - baseline) < .001, "virtual empty-story chrome must not reserve body height");
                Check(document.Header.OrderedBlocks!.Count == 0, "activating chrome must not author a root paragraph");
                Check(Status(view) == "Unchanged", "zero-root source has no occupied header extent");
                Save(view, "zero-root-active-chrome", output);
            });

            Scenario("authored-empty-mark-strut", () =>
            {
                var document = Document(-1); document.Page.HeaderDistancePt = 70;
                var blank = new Paragraph { MarkFormatting = Format with { FontSizePt = 30 },
                    Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 5, SpaceAfterPt = 9, LineSpacing = 1.2, LineSpacingIsSet = true } };
                document.Header = HeaderFooter.FromOrderedBlocks([blank]);
                var view = View(document); var expected = HeaderPaintEnd(view, 0, 9) - 72 * Scale;
                Check(expected > 0 && Math.Abs((FirstBodyBaseline(view) - baseline) * Scale - expected) < .05,
                    "an authored empty paragraph must reserve its source mark strut and spacing");
                Check(blank.Runs.Count == 0 && ReferenceEquals(document.Header.OrderedBlocks![0], blank), "no synthetic text or root replacement");
                Save(view, "authored-empty-mark-strut", output);
            });

            Scenario("ordinary-multiline-header-reserves-flow", () =>
            {
                var document = Document(-1); document.Page.HeaderDistancePt = 60;
                var paragraph = Text("Header first line\nHeader second line\nHeader third line");
                paragraph.Formatting = paragraph.Formatting with { SpaceBeforePt = 7, SpaceBeforeIsSet = true,
                    SpaceAfterPt = 9, SpaceAfterIsSet = true };
                document.Header = HeaderFooter.FromOrderedBlocks([paragraph]);
                var original = paragraph.PlainText; var view = View(document);
                var expected = HeaderPaintEnd(view, 0, 9) - 72 * Scale;
                Check(Items(view).Any(item => (double)Field(item, "Height")! > 3 * 11 * Scale), "ordinary header must occupy actual multiple text lines");
                Check(expected > 0 && Math.Abs((FirstBodyBaseline(view) - baseline) * Scale - expected) < .05,
                    "multiline header flow including authored before/after must reserve body capacity");
                Check(paragraph.PlainText == original && ReferenceEquals(document.Header.OrderedBlocks![0], paragraph), "multiline source must remain untouched");
                Save(view, "ordinary-multiline-header-reserves-flow", output);
            });

            Scenario("nine-to-ten-field-wrap-feedback", () =>
            {
                double NativeWidth(string text) => new global::Avalonia.Media.FormattedText(text,
                    System.Globalization.CultureInfo.InvariantCulture, global::Avalonia.Media.FlowDirection.LeftToRight,
                    new global::Avalonia.Media.Typeface(DocumentFontFamilyResolver.Resolve("Calibri")), 11 * Scale, global::Avalonia.Media.Brushes.Black).WidthIncludingTrailingWhitespace;
                var widthDip = (NativeWidth("Pages 9") + NativeWidth("Pages 10")) / 2;
                TextDocument FieldDocument(bool header, int? literal = null)
                {
                    var document = LongDocument(-1, 181);
                    for (var index = 0; index < document.Blocks.Count; index++) ((Paragraph)document.Blocks[index]).Runs[0].Text = $"B{index:000}";
                    if (!header) return document;
                    document.Page.HeaderDistancePt = 70;
                    var table = Table.Create(1, 1); table.DefaultCellMargins = new(0, 0, 0, 0);
                    table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = widthDip / Scale;
                    table.ColumnWidthsPt.Add(widthDip / Scale);
                    table.Formatting = table.Formatting with { Borders = false };
                    var paragraph = Text("Pages "); paragraph.Runs.Add(literal is { } value
                        ? new Run(value.ToString(System.Globalization.CultureInfo.InvariantCulture), Format)
                        : Run.NumPagesField(formatting: Format));
                    table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
                    document.Header = HeaderFooter.FromOrderedBlocks([table]); return document;
                }
                var plain = View(FieldDocument(false)); var nine = View(FieldDocument(true, 9)); var ten = View(FieldDocument(true, 10));
                var view = View(FieldDocument(true));
                var nineEnd = HeaderPaintEnd(nine, 0, 0); var tenEnd = HeaderPaintEnd(ten, 0, 0);
                Check(tenEnd > nineEnd + 11 * Scale,  $"resolved-font native-width threshold must wrap the two-digit field: width={widthDip}, ends nine={nineEnd}, ten={tenEnd}");
                Check(plain.PageCount == 9 && view.PageCount == 10, $"field feedback must repaginate nine to ten, got {plain.PageCount} to {view.PageCount}");
                Check(Math.Abs(HeaderPaintEnd(view, 0, 0) - tenEnd) < .01 && Passes(view) is >= 3 and <= 8 && Status(view) == "Reserved",
                    "body capacity must stabilize after the nine-to-ten field changes measured header height");
                File.WriteAllText(Path.Combine(output, "field-wrap-feedback.json"), JsonSerializer.Serialize(new
                {
                    NativeNineWidthDip = NativeWidth("Pages 9"), NativeTenWidthDip = NativeWidth("Pages 10"),
                    AuthoredHeaderCellWidthDip = widthDip,
                    ActualTableWidthDip = ((Rect)Field(Collection(view, "_headerFooterTableSurfaces")[0], "Bounds")!).Width,
                    NineHeaderEndDip = nineEnd, TenHeaderEndDip = tenEnd,
                    ActualHeaderEndDip = HeaderPaintEnd(view, 0, 0), NoHeaderPages = plain.PageCount, ActualPages = view.PageCount,
                    Passes = Passes(view), Status = Status(view),
                }, new JsonSerializerOptions { WriteIndented = true }));
                var text = string.Concat(Flatten(view.BuildPdfContent().Pages[0].Ops).OfType<PdfText>().Select(item => item.Text));
                Check(text.Contains("Pages 10", StringComparison.Ordinal), "serialized first header must use the converged field context");
                var count = view.PageCount; var inset = Areas(view)[0].TopInsetDip; Relayout(view);
                Check(view.PageCount == count && Math.Abs(Areas(view)[0].TopInsetDip - inset) < .01, "field-wrap fixed point must survive repeated layout");
                Save(view, "nine-to-ten-field-wrap-feedback", output);
            });

            Scenario("first-even-default-header-context", () =>
            {
                var document = Document(1); document.Page.DifferentFirstPage = true; document.Page.DifferentOddEvenPages = true;
                document.FinalSectionHeadersFooters.FirstHeader = Document(0).Header;
                document.FinalSectionHeadersFooters.EvenHeader = Document(2).Header;
                document.Blocks.Clear();
                for (var page = 0; page < 3; page++) { var paragraph = Text($"Body anchor page {page + 1}"); paragraph.Formatting = paragraph.Formatting with { PageBreakBefore = page > 0 }; document.Blocks.Add(paragraph); }
                var view = View(document); Check(view.PageCount == 3, "forced-page control should have three pages");
                for (var page = 0; page < 3; page++)
                {
                    var expected = Math.Max(0, HeaderPaintEnd(view, page, page == 0 ? 0 : 10) - 72 * Scale);
                    Check(Math.Abs((FirstBodyBaseline(view, page) - baseline) * Scale - expected) < .05, $"page {page + 1} must use its resolved slot extent: actual baseline {FirstBodyBaseline(view,page)}, expected inset {expected}, plan inset {Surface(view).BodyTopInsetDip(page)}");
                }
                Save(view, "first-even-default-header-context", output);
            });

            Scenario("section-header-context", () =>
            {
                var document = Document(1); document.Blocks.Clear();
                var first = Text("Body anchor section one");
                first.SectionBreak = new Section(document.Page.Clone(), SectionBreakKind.NextPage)
                    { HeadersFooters = new SectionHeadersFooters { Header = Document(0).Header } };
                document.Blocks.Add(first); document.Blocks.Add(Text("Body anchor section two"));
                var view = View(document); Check(view.PageCount == 2, "section break should produce two pages");
                for (var page = 0; page < 2; page++)
                {
                    var expected = Math.Max(0, HeaderPaintEnd(view, page, page == 0 ? 0 : 10) - 72 * Scale);
                    Check(Math.Abs((FirstBodyBaseline(view, page) - baseline) * Scale - expected) < .05, $"section page {page + 1} extent must use actual ownership: actual baseline {FirstBodyBaseline(view,page)}, expected inset {expected}, plan inset {Surface(view).BodyTopInsetDip(page)}");
                }
                Save(view, "section-header-context", output);
            });

            Scenario("capacity-nine-to-ten-page-fields", () =>
            {
                var noHeader = LongDocument(-1, 172); var document = LongDocument(1, 172);
                var header = document.Header!; var cell = header.OrderedBlocks!.OfType<Table>().Single().Rows[0].Cells[0];
                cell.Paragraphs[0].Runs.Clear(); cell.Paragraphs[0].Runs.Add(new Run("Page ", Format));
                cell.Paragraphs[0].Runs.Add(Run.PageNumberField(Format)); cell.Paragraphs[0].Runs.Add(new Run(" of ", Format)); cell.Paragraphs[0].Runs.Add(Run.NumPagesField(formatting: Format));
                var plain = View(noHeader); var view = View(document);
                Check(plain.PageCount == 9 && view.PageCount == 10, $"reservation must repaginate actual content, got {plain.PageCount} to {view.PageCount}");
                var pdf = view.BuildPdfContent(); var firstText = string.Concat(Flatten(pdf.Pages[0].Ops).OfType<PdfText>().Select(text => text.Text));
                var lastText = string.Concat(Flatten(pdf.Pages[^1].Ops).OfType<PdfText>().Select(text => text.Text));
                Check(firstText.Contains("Page 1 of 10", StringComparison.Ordinal) && lastText.Contains("Page 10 of 10", StringComparison.Ordinal), "PAGE/NUMPAGES must use stabilized actual context");
                var count = view.PageCount; var before = FirstBodyBaseline(view); Relayout(view);
                Check(view.PageCount == count && Math.Abs(FirstBodyBaseline(view) - before) < .001, "repeated layout must retain its fixed point");
                Check(Passes(view) <= 8 && Status(view) == "Reserved", "bounded stabilization must report actual convergence");
                Save(view, "capacity-nine-to-ten-page-fields", output);
            });

            Scenario("collapsed-boundaries-preserve-capacity-and-caret", () =>
            {
                var document = LongDocument(2, 100); var view = View(document);
                SetCaret(view, 50, 3); var sourceCaret = Field(view, "_caret"); var page = view.CaretPageIndex; var pageCount = view.PageCount;
                var expanded = Areas(view).Select(area => area.TopInsetDip).ToArray();
                document.DoNotDisplayPageBoundaries = true; Relayout(view);
                Check(view.PageCount == pageCount && view.CaretPageIndex == page, "collapse is view-only: logical page count/caret page must not change");
                Check(Equals(Field(view, "_caret"), sourceCaret), "collapse must not move the source caret");
                Check(Areas(view).Count == expanded.Length
                    && Areas(view).Select(area => area.TopInsetDip).Zip(expanded, (actual, expected) => Math.Abs(actual - expected) < .001).All(equal => equal),
                    "capacity must use authored header origin in both surfaces");
                document.DoNotDisplayPageBoundaries = false; Relayout(view);
                Check(view.PageCount == pageCount && Equals(Field(view, "_caret"), sourceCaret), "expanded round-trip must be stable");
                Save(view, "collapsed-boundaries-preserve-capacity-and-caret", output);
            });

            Scenario("two-column-header-capacity-caret-hit", () =>
            {
                var document = LongDocument(2, 100); document.Page.ColumnCount = 2; document.Page.ColumnSpacingPt = 24;
                var view = View(document); var surface = Surface(view);
                Check((int)Field(view, "_colCount")! == 2 && view.PageCount > 1, "actual body must flow through two columns and multiple pages");
                var rightStart = (double)Field(view, "_contentLeft")! + (double)Field(view, "_colWidth")! + (double)Field(view, "_colGap")!;
                var glyphs = Collection(view, "_placed").Where(value => !(bool)Field(value, "Sentinel")! && (double)Field(value, "W")! > 0).ToArray();
                Check(glyphs.Any(value => (double)Field(value, "X")! >= rightStart - .01), "second column must contain actual text");
                foreach (var glyph in glyphs)
                {
                    var y = (double)Field(glyph, "Y")!; var page = surface.PageIndexFromPageSpaceY(y);
                    Check(y >= surface.PageTopDip(page) + surface.MarginTopDip + surface.BodyTopInsetDip(page) - .01
                        && y + (double)Field(glyph, "LineHeight")! <= surface.PageTopDip(page) + surface.PageHeightDip - surface.MarginBottomDip + .01,
                        "both columns must stay inside the same page-specific reserved capacity");
                }
                var target = glyphs.First(value => (double)Field(value, "X")! >= rightStart - .01);
                var block = (int)Field(target, "Block")!; var offset = (int)Field(target, "Offset")!;
                SetCaret(view, block, offset);
                Check(Math.Abs(view.CaretTop - (double)Field(target, "Y")!) < .01
                    && Math.Abs(view.CaretLeft - (double)Field(target, "X")!) < .01, "caret must share the second-column glyph geometry");
                var arguments = new object?[] { new Point((double)Field(target, "X")! + (double)Field(target, "W")! * .2,
                    (double)Field(target, "Y")! + (double)Field(target, "LineHeight")! * .4), null };
                var hit = (bool)typeof(DocumentView).GetMethod("TryHitTest", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, arguments)!;
                Check(hit && (int)Field(arguments[1]!, "Block")! == block && (int)Field(arguments[1]!, "Offset")! == offset,
                    "actual pointer hit must resolve to the same source caret in the reserved second column");
                Save(view, "two-column-header-capacity-caret-hit", output);
            });

            Scenario("body-table-respects-capacity", () =>
            {
                var document = Document(2); var table = Table.Create(70, 1);
                for (var row = 0; row < table.Rows.Count; row++) { table.Rows[row].HeightPt = 20; table.Rows[row].HeightRule = TableRowHeightRule.Exact; table.Rows[row].Cells[0].Paragraphs.Clear(); table.Rows[row].Cells[0].Paragraphs.Add(Text($"Table row {row}")); }
                document.Blocks.Add(table); var view = View(document); var surface = Surface(view);
                foreach (var item in Collection(view, "_cellHits"))
                {
                    var rect = (Rect)Field(item, "Rect")!; var page = surface.PageIndexFromPageSpaceY(rect.Y);
                    Check(rect.Y >= surface.PageTopDip(page) + surface.MarginTopDip + surface.BodyTopInsetDip(page) - .01,
                        "body table must start inside the same reserved body area");
                    Check(rect.Bottom <= surface.PageTopDip(page) + surface.PageHeightDip - surface.MarginBottomDip + .05,
                        "body table row must fit before the authored bottom margin");
                }
                Save(view, "body-table-respects-capacity", output);
            });

            foreach (var anchor in new[] { VerticalAnchor.Page, VerticalAnchor.Paragraph })
                Scenario($"floating-{anchor}-anchor", () =>
                {
                    DocumentView FloatView(int blanks)
                    {
                        var document = Document(blanks); var paragraph = (Paragraph)document.Blocks[0];
                        paragraph.Runs.Add(new Run(string.Empty, Format) { Shape = new Shape(ShapeKind.Rectangle, 60, 20, "#336699")
                        { Placement = new FloatingPlacement { Wrapping = ImageWrapping.Behind, VerticalAnchor = anchor,
                            HorizontalAnchor = HorizontalAnchor.Margin, VerticalOffsetPt = 140 } } });
                        return View(document);
                    }
                    var original = FloatView(-1); var view = FloatView(2);
                    var before = (Rect)Field(Collection(original, "_floatingShapes").Single(), "Rect")!;
                    var after = (Rect)Field(Collection(view, "_floatingShapes").Single(), "Rect")!;
                    var expected = anchor == VerticalAnchor.Page ? 0 : Surface(view).BodyTopInsetDip(0);
                    Check(Math.Abs(after.Y - before.Y - expected) < .05, "float frame must distinguish page from paragraph/body origin");
                    Save(view, $"floating-{anchor}-anchor", output);
                });

            Scenario("ordinary-footnote-band-composes-once", () =>
            {
                var document = LongDocument(2, 90); ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(1, Format));
                document.Footnotes.Add(1, new Footnote(1, "Short footnote text."));
                var view = View(document); var surface = Surface(view);
                var bands = (IReadOnlyDictionary<int, double>)Field(view, "_footnoteBandHeightByPage")!;
                Check(bands.TryGetValue(0, out var band) && band > 0, "reference page must carry a real note reservation");
                Check(Math.Abs(surface.AvailableBodyHeightDip(0, band) - (surface.TextAreaHeightDip - surface.BodyTopInsetDip(0) - band)) < .001,
                    "header and note capacity must compose exactly once");
                foreach (var item in Collection(view, "_placed").Where(item => surface.PageIndexFromPageSpaceY((double)Field(item, "Y")!) == 0))
                    Check((double)Field(item, "Y")! + (double)Field(item, "LineHeight")! <= surface.PageTopDip(0) + surface.PageHeightDip - surface.MarginBottomDip - band + .05,
                        "body text must stay above the actual note band");
                Save(view, "ordinary-footnote-band-composes-once", output);
            });

            foreach (var blanks in new[] { 0, 2 })
                Scenario($"note-continuation-header-{blanks}", () =>
                {
                    var document = Document(blanks); ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(1, Format));
                    document.Footnotes.Add(1, new Footnote(1, string.Concat(Enumerable.Repeat("continued note words ", 600))));
                    var view = View(document);
                    Check(view.PageCount > 1, "actual note must have continuation-only physical pages");
                    Check(Status(view) == (blanks == 0 ? "Unchanged" : "Reserved"), "continuation pages must compose with supported header reservations");
                    if (blanks > 0)
                    {
                        Check(Areas(view).All(area => area.TopInsetDip > 0), "note continuation must not discard body-page header clearance");
                        var surface = Surface(view);
                        foreach (var note in Collection(view, "_noteItems"))
                        {
                            var y = (double)Field(note, "Y")!;
                            var page = surface.PageIndexFromPageSpaceY(y);
                            Check(y >= surface.PageTopDip(page) + HeaderPaintEnd(view, page, 10) - .05,
                                "every physical note fragment must start after its own complete header flow");
                        }
                    }
                    Save(view, $"note-continuation-header-{blanks}", output);
                });

            foreach (var floating in new[] { false, true })
                Scenario(floating ? "floating-header-unsupported" : "oversized-header-unsupported", () =>
                {
                    var document = Document(1);
                    if (floating) document.Header!.OrderedBlocks!.OfType<Table>().Single().FloatingPosition = TableFloatingPosition.WordCompatibleDefault;
                    else document.Page.HeaderDistancePt = 760;
                    var view = View(document);
                    Check(Status(view) == (floating ? "FloatingHeaderUnsupported" : "InsufficientBodyArea"), "unsupported header needs an explicit internal status");
                    Check(Areas(view).All(area => area.TopInsetDip == 0) && Math.Abs(FirstBodyBaseline(view) - baseline) < .001,
                        "unsupported header must retain bounded original body geometry");
                });

            foreach (var mode in new[] { DocumentViewMode.Draft, DocumentViewMode.WebLayout })
                Scenario($"continuous-{mode}", () =>
                {
                    var plain = View(Document(-1)); var view = View(Document(2)); plain.ViewMode = mode; view.ViewMode = mode; Relayout(plain); Relayout(view);
                    Check(view.PageCount == 1 && plain.PageCount == 1 && Areas(view).Count == 0, "continuous views must retain one unreserved surface");
                    Check(Math.Abs(plain.CaretTop - view.CaretTop) < .001, "header occupancy must not move continuous-view body coordinates");
                });

            if (canonicalReferenceDocx is not null)
                Scenario("canonical-source-reference", () =>
                {
                    var sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(canonicalReferenceDocx))).ToLowerInvariant();
                    using var source = File.OpenRead(canonicalReferenceDocx);
                    var document = DocxReader.Read(source,
                        new DocxReadOptions(PreserveOrderedHeaderFooterStories: true));
                    var stories = document.Sections.SelectMany(section => new[] { section.HeadersFooters.Header,
                        section.HeadersFooters.Footer, section.HeadersFooters.FirstHeader, section.HeadersFooters.FirstFooter,
                        section.HeadersFooters.EvenHeader, section.HeadersFooters.EvenFooter }).OfType<HeaderFooter>()
                        .Distinct<HeaderFooter>(ReferenceEqualityComparer.Instance).ToArray();
                    Check(stories.All(story => story.HasOrderedBlocks), "explicit canonical capture must retain actual root stories");
                    var roots = stories.Select(story => story.OrderedBlocks!.ToArray()).ToArray();
                    var view = View(document, bodyProfile); Save(view, "canonical-source-reference", output);
                    var pdf = view.BuildPdfContent();
                    for (var index = 0; index < stories.Length; index++)
                        Check(stories[index].OrderedBlocks!.SequenceEqual(roots[index]), "reference source root identity must survive layout");
                    var receipt = new
                    {
                        SourceSha256 = sourceHash, BodyLineSpacingProfile = typeof(DocumentView).GetProperty("BodyLineSpacingProfile", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!.ToString(), BodyProfileRequest = bodyProfile?.ToString() ?? "automatic", ReadMode = "explicit harness-only canonical option; public production reader unchanged",
                        PageCount = view.PageCount, Status = Status(view), Passes = Passes(view), BodyAreas = Areas(view),
                        RootKinds = roots.Select(blocks => blocks.Select(block => block.GetType().Name).ToArray()).ToArray(),
                        BodyParagraphDiagnostics = BodyParagraphDiagnostics(view),
                        SourceUnchanged = sourceHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(canonicalReferenceDocx))).ToLowerInvariant(),
                        Pages = pdf.Pages.Select((page, index) => new { Page = index + 1,
                            Text = Flatten(page.Ops).OfType<PdfText>().Select(text => new { text.Text, text.X, text.Y }).ToArray() }).ToArray(),
                        Qualification = "Actual sanitized source through strict reader and production Skia/PDF. Compare every saved page independently; manual-break cadence and floating footer remain separate. No default reader activation or whole-Word-parity claim.",
                    };
                    Check(receipt.SourceUnchanged, "read/render must not save or rewrite the reference DOCX");
                    File.WriteAllText(Path.Combine(output, "canonical-source-reference.json"), JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
                });

            void Scenario(string id, Action action)
            {
                var start = failures.Count;
                try { action(); }
                catch (Exception exception) { failures.Add(id + ": " + exception); }
                cases.Add(new { Id = id, Result = failures.Count == start ? "passed" : "failed" });
            }
        }, CancellationToken.None);
        var result = new { Result = failures.Count == 0 ? "passed" : "failed", Renderer = "actual Avalonia.Skia; UseHeadlessDrawing=false",
            Application = Identity(typeof(DocumentView).Assembly), Harness = Identity(typeof(HeaderBodyAreaRegression).Assembly), Cases = cases, Failures = failures,
            Qualification = "Canonical model-only header extent controls. Actual serialized PDF positions must be audited separately. Default DOCX importer may discard trailing header paragraphs; this harness does not enable ordered import or claim full Word equivalence." };
        File.WriteAllText(Path.Combine(output, "header-body-area-regression.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Real Skia header/body area cases: {cases.Count}; failures: {failures.Count}");
        return failures.Count == 0 ? 0 : 1;
        void Check(bool condition, string message) { if (!condition) failures.Add(message); }
    }

    private static TextDocument Document(int blanks)
    {
        var document = TextDocument.CreateEmpty(); document.DefaultRun = Format;
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Page.HeaderDistancePt = 35.4;
        document.Blocks.Clear(); document.Blocks.Add(Text("Body anchor"));
        if (blanks >= 0)
        {
            var table = Table.Create(1, 1); table.Rows[0].HeightPt = 34; table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            table.DefaultCellMargins = new(3.6, 5.75, 3.6, 5.75);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Text("Header anchor"));
            table.Rows[0].Cells[0].ShadingColorHex = "#943634";
            var roots = new List<Block> { table };
            for (var i = 0; i < blanks; i++) roots.Add(new Paragraph { MarkFormatting = Format,
                Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 10, LineSpacing = 1.15 } });
            document.Header = HeaderFooter.FromOrderedBlocks(roots);
        }
        return document;
    }

    private static Paragraph Text(string text) => new() { Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 }, Runs = { new Run(text, Format) } };
    private static DocumentView View(TextDocument document,
        BodyApplicationLineSpacingProfile? profile = null)
    {
        var constructor = typeof(DocumentView).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(CustomDictionaryStore)], null)!;
        var view = (DocumentView)constructor.Invoke([new CustomDictionaryStore(null)]);
        if (profile is not null)
            typeof(DocumentView).GetProperty("BodyLineSpacingProfile", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(view, profile.Value);
        view.LoadDocument(document); view.Measure(new Size(1000, 1400)); view.Arrange(new Rect(0, 0, 1000, 1400)); return view;
    }
    private static double FirstBodyBaseline(DocumentView view, int page = 0) => view.Document.Page.HeightPt - Flatten(view.BuildPdfContent().Pages[page].Ops).OfType<PdfText>().First(t => t.Text.StartsWith("Body anchor", StringComparison.Ordinal)).Y;
    private static double SurfacePageTop(DocumentView view)
    {
        var surface = typeof(DocumentView).GetField("_surfacePlan", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
        return (double)surface.GetType().GetMethod("PageTopDip")!.Invoke(surface, [0])!;
    }
    private static object[] Items(DocumentView view) => ((System.Collections.IEnumerable)typeof(DocumentView).GetField("_headerFooterItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!).Cast<object>().ToArray();
    private static object? Field(object value, string name) =>
        value.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(value)
        ?? (name == "Rect" ? value.GetType().GetField("Item1")?.GetValue(value) : null)
        ?? value.GetType().GetProperty(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(value);
    private static object[] Collection(DocumentView view, string name) => ((System.Collections.IEnumerable)Field(view, name)!).Cast<object>().ToArray();
    private static DocumentViewSurfacePlan Surface(DocumentView view) => (DocumentViewSurfacePlan)Field(view, "_surfacePlan")!;
    private static IReadOnlyList<DocumentHeaderBodyAreaPlan> Areas(DocumentView view) => Surface(view).HeaderBodyAreas;
    private static string Status(DocumentView view) => Field(view, "_headerBodyReservationStatus")!.ToString()!;
    private static int Passes(DocumentView view) => (int)Field(view, "_headerBodyReservationPassCount")!;
    private static void Relayout(DocumentView view) => typeof(DocumentView).GetMethod("Relayout", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, [1000d]);
    private static void SetCaret(DocumentView view, int block, int offset)
    {
        var field = typeof(DocumentView).GetField("_caret", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(view, Activator.CreateInstance(field.FieldType, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, [block, offset], null));
    }
    private static TextDocument LongDocument(int blanks, int count)
    {
        var document = Document(blanks); document.Page.HeightPt = 400; document.Blocks.Clear();
        for (var index = 0; index < count; index++)
        {
            var paragraph = Text($"Body anchor {index:000}");
            paragraph.Formatting = paragraph.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = 12, LineSpacingIsSet = true };
            document.Blocks.Add(paragraph);
        }
        return document;
    }
    private static double HeaderPaintEnd(DocumentView view, int page, double trailingAfterPt)
    {
        var surface = Surface(view);
        var ends = Items(view).Where(item => Field(item, "Slot")!.ToString()!.EndsWith("Header", StringComparison.Ordinal)
            && surface.PageIndexFromPageSpaceY((double)Field(item, "Y")!) == page)
            .Select(item => (double)Field(item, "Y")! + Math.Max((double)Field(item, "Height")!, (double)Field(item, "LineHeight")!)).ToList();
        foreach (var item in Collection(view, "_headerFooterTableSurfaces"))
            if ((int)Field(item, "PageIndex")! == page) ends.Add(((Rect)Field(item, "Bounds")!).Bottom);
        return ends.Count == 0 ? 0 : ends.Max() - surface.PageTopDip(page) + trailingAfterPt * Scale;
    }
    private static void Save(DocumentView view, string id, string output)
    {
        using (var stream = File.Create(Path.Combine(output, id + ".pdf"))) FreeWAvaloniaPdfExport.Save(view, stream);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96));
        bitmap.Render(view); bitmap.Save(Path.Combine(output, id + ".png"));
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
            if (operation is PdfClipGroup clip) { foreach (var child in Flatten(clip.Ops)) yield return child; }
            else if (operation is PdfOpacityGroup opacity) { foreach (var child in Flatten(opacity.Ops)) yield return child; }
            else yield return operation;
    }
    // Diagnostics expose the source/effective formatting and actual line placements without changing
    // paragraph spacing. A page-break-only paragraph is especially useful when auditing page cadence.
    private static object[] BodyParagraphDiagnostics(DocumentView view)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(DocumentView);
        var resolveParagraph = type.GetMethod("ResolveBodyParagraphLayoutFormatting", flags)!;
        var resolveRun = type.GetMethod("ResolveRunFmt", flags, null, [typeof(Run), typeof(Paragraph)], null)!;
        var metricsFor = type.GetMethod("BodyLineMetrics", flags)!;
        var spacingScaleFor = type.GetMethod("BodyNaturalLineHeightScale", flags)!;
        var build = type.GetMethod("BuildForLayout", flags)!;
        var placed = Collection(view, "_placed"); var surface = Surface(view);
        return view.Document.Blocks.Select((block, index) => (block, index)).Where(item => item.block is Paragraph)
            .Select(item =>
            {
                var paragraph = (Paragraph)item.block;
                var effective = (ParagraphFormatting)resolveParagraph.Invoke(view, [item.index, paragraph])!;
                var metricContext = metricsFor.Invoke(view, [paragraph, effective])!;
                var minimum = (double)Field(metricContext, "MinimumNaturalHeight")!;
                var scale = (double)spacingScaleFor.Invoke(view, [paragraph, effective])!;
                var spacingPlan = Field(metricContext, "SpacingPlan") is BodyParagraphLineSpacingPlan plan
                    ? plan : (BodyParagraphLineSpacingPlan?)null;
                var runs = paragraph.Runs.Select(run =>
                {
                    var resolved = (RunFormatting)resolveRun.Invoke(view, [run, paragraph])!;
                    var native = (global::Avalonia.Media.FormattedText)build.Invoke(view, ["Ag", resolved])!;
                    return new { run.Text, run.IsPageBreak, run.IsColumnBreak, Raw = run.Formatting, Resolved = resolved,
                        NativeAgHeightDip = native.Height, NativeAgBaselineDip = native.Baseline };
                }).ToArray();
                var emptyLine = metricContext.GetType().GetMethod("Measure", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(metricContext, [minimum, effective, scale])!;
                return (object)new { Block = item.index, paragraph.PlainText, paragraph.StyleId,
                    RawFormatting = paragraph.Formatting, paragraph.MarkFormatting, EffectiveLayoutFormatting = effective,
                    MinimumNaturalHeightDip = minimum, NaturalLineHeightScale = scale,
                    LineSpacingIntent = spacingPlan?.Intent.ToString(), LineSpacingProvenance = spacingPlan?.Provenance.ToString(),
                    ApplicationLineSpacingProfile = spacingPlan?.ApplicationProfile.ToString(),
                    ResolvedLineSpacingMultiple = spacingPlan?.Multiple,
                    EmptyTailLineAdvanceDip = (double)Field(emptyLine, "AdvanceHeight")!, Runs = runs,
                    Lines = placed.Where(value => (int)Field(value, "Block")! == item.index)
                        .GroupBy(value => new { Y = (double)Field(value, "Y")!, Height = (double)Field(value, "LineHeight")! })
                        .Select(line => new { Page = surface.PageIndexFromPageSpaceY(line.Key.Y) + 1,
                            TopFromPageDip = line.Key.Y - surface.PageTopDip(surface.PageIndexFromPageSpaceY(line.Key.Y)),
                            LineHeightDip = line.Key.Height,
                            Text = new string(line.Where(value => !(bool)Field(value, "Sentinel")!).Select(value => (char)Field(value, "Ch")!).ToArray()),
                            SentinelCount = line.Count(value => (bool)Field(value, "Sentinel")!) }).ToArray() };
            }).ToArray();
    }
    private static object Identity(Assembly assembly) => new { Path = assembly.Location,
        Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))).ToLowerInvariant(),
        Mvid = assembly.ManifestModule.ModuleVersionId, Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
}
