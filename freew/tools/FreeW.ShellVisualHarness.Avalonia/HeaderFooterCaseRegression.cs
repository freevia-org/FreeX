using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.IO;
using FreeW.Core.Model;

internal static class HeaderFooterCaseRegression
{
    private const double Scale = 4d / 3;
    private static readonly PdfColor Ink = new(118, 50, 164);
    private static RunFormatting Format => RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11, LanguageTag = "en-GB", ColorHex = "#7632A4" };
    internal static async Task<int> RunAsync(string output)
    {
        Directory.CreateDirectory(output);
        var failures = new List<string>(); var cases = new List<object>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            foreach (var mode in new[] { "literal", "control", "table" })
            foreach (var footer in new[] { false, true })
            foreach (var small in new[] { false, true })
                Case($"{mode}-{footer}-{small}", () =>
                {
                    var source = "aA 0()";
                    var fmt = Format with { AllCaps = !small, SmallCaps = small, Bold = !small };
                    var paragraph = Paragraph(source, fmt, mode == "control");
                    var document = Document(paragraph, mode, footer); var view = View(document);
                    var runs = paragraph.Runs.ToArray(); var pdf = Text(view);
                    Check(string.Concat(pdf.Select(t => t.Text)) == "AA 0()", "actual exported text must be visual case");
                    if (small)
                    {
                        Check(pdf.Any(t => Math.Abs(t.FontSize - 9) < .001), "small letter/space size must be nominal9pt");
                        Check(pdf.Any(t => Math.Abs(t.FontSize - 11) < .001), "authored capitals/digits/punctuation retain11pt");
                        Check(pdf.All(t => Math.Abs(t.Y - pdf[0].Y) < .01), "full and reduced glyphs share one full-source baseline");
                    }
                    var expectedWidth = small ? Width("A", fmt with { FontSizePt = 9 }) + Width("A", fmt) + Width(" ", fmt with { FontSizePt = 9 }) + Width("0()", fmt) : Width("AA 0()", fmt);
                    view.PlaceCaretInHeaderFooter(footer, 0, 0); var start = Caret(view);
                    view.PlaceCaretInHeaderFooter(footer, 0, source.Length); var end = Caret(view);
                    Check(Math.Abs(end.X - start.X - expectedWidth) < .15, "caret width must use the measured visual sizes/text");
                    Hit(view, new Point(end.X - .01, end.Y + end.Height / 2));
                    Check(view.HeaderFooterCaretInfo?.Offset == source.Length, "visual end hit must retain source boundary");
                    view.PlaceCaretInHeaderFooter(footer, 0, 0);
                    view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift });
                    Check(view.SelectedText == "a", "copy/selection must retain semantic source case");
                    Paint(view);
                    Check(paragraph.PlainText == source && paragraph.Runs.SequenceEqual(runs) && runs[0].Formatting == fmt, "paint/export must not mutate source text/size/identity");
                    Check(string.Concat(Text(view).Select(t => t.Text)) == "AA 0()", "repeated export must not reclassify projected SmallCaps");
                    using (var stream = File.Create(Path.Combine(output, $"{mode}-{footer}-{small}.pdf"))) FreeWAvaloniaPdfExport.Save(view, stream);
                    using var saved = new MemoryStream(); DocxWriter.Write(document, saved); saved.Position = 0;
                    var reopened = DocxReader.Read(saved); var story = footer ? reopened.Footer! : reopened.Header!;
                    Check(story.Paragraphs[0].PlainText == source, "DOCX roundtrip must retain authored case");
                    using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96)); bitmap.Render(view);
                    bitmap.Save(Path.Combine(output, $"{mode}-{footer}-{small}.png"));
                    return new { Mode = mode, Footer = footer, SmallCaps = small, ExpectedWidth = expectedWidth, ActualWidth = end.X - start.X, Pdf = pdf };
                });

            foreach (var family in new[] { "Calibri", "Arial" })
            foreach (var size in new[] { 8d, 10.5, 11.5, 12, 13, 24, 36 })
                Case($"nominal-size-{family}-{size}", () =>
                {
                    var format = Format with { SmallCaps = true, FontFamily = family, FontSizePt = size };
                    var view = View(Document(Paragraph("aA ", format)));
                    var pdf = Text(view); var expected = Math.Round(size * .8 * 2, MidpointRounding.AwayFromZero) / 2;
                    Check(pdf.Any(t => t.Text.Contains('A') && Math.Abs(t.FontSize - expected) < .001), "reduced glyph size must use nominal half-point candidate");
                    Check(pdf.Any(t => t.Text.Contains('A') && Math.Abs(t.FontSize - size) < .001), "authored capital retains original nominal size");
                    Check(pdf.All(t => Math.Abs(t.Y - pdf[0].Y) < .01), "nominal size split must share full-source baseline");
                    if (size is 10.5 or 13) { using var saved = File.Create(Path.Combine(output, $"nominal-{family}-{size.ToString(CultureInfo.InvariantCulture)}.pdf")); FreeWAvaloniaPdfExport.Save(view, saved); }
                    return new { Family = family, NominalSize = size, ReducedSize = expected, Pdf = pdf };
                });

            Case("native-context-and-typing", () =>
            {
                var paragraph = Paragraph("mixed", Format with { SmallCaps = true }); var view = View(Document(paragraph));
                var host = new global::Avalonia.Controls.Window { Content = view, Width = 1000, Height = 1400 };
                host.Show(); view.Focus();
                try
                {
                view.PlaceCaretInHeaderFooter(false, 0, 5);
                Check(view.IsFocused, "native context fixture must attach/focus its headless view");
                object?[] args = [null]; var context = typeof(DocumentView).GetMethod("TryGetTextInputMethodContext", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, args);
                var semantic = context?.GetType().GetProperty("Text")?.GetValue(context) as string;
                Check(semantic == "mixed", "native surrounding context must retain authored case");
                view.InsertText("z"); Check(paragraph.PlainText == "mixedz", "typing must insert semantic source text");
                Check(paragraph.Runs.All(r => r.Formatting.FontSizePt == 11), "synthetic point size must never enter inserted model formatting");
                view.Undo(); Check(paragraph.PlainText == "mixed", "undo preserves authored source");
                return new { NativeText = semantic, Source = paragraph.PlainText };
                }
                finally { host.Close(); }
            });

            Case("tabs-source-map-and-projected-width", () =>
            {
                var paragraph = Paragraph("left\tcenter\tright", Format with { AllCaps = true }); var view = View(Document(paragraph));
                var text = string.Concat(Text(view).Select(t => t.Text));
                Check(text == "LEFTCENTERRIGHT", "each tab group must project exactly once");
                view.PlaceCaretInHeaderFooter(false, 0, 5); var caret = Caret(view); Hit(view, new(caret.X + .01, caret.Y + caret.Height / 2));
                Check(view.HeaderFooterCaretInfo?.Offset == 5, "tab groups must preserve absolute source offsets");
                Check(paragraph.PlainText == "left\tcenter\tright", "tab source must stay semantic"); return new { Text = text, Caret = caret };
            });

            foreach (var mode in new[] { "literal", "control", "table" })
            foreach (var source in new[] { "aaa", "   " })
                Case($"strut-{mode}-{source.Length}-{source[0]}", () =>
                {
                    var plain = View(Document(Paragraph(source, Format, mode == "control"), mode));
                    var projected = View(Document(Paragraph(source, Format with { SmallCaps = true }, mode == "control"), mode));
                    plain.PlaceCaretInHeaderFooter(false); projected.PlaceCaretInHeaderFooter(false);
                    var a = Caret(plain); var b = Caret(projected); var first = Text(plain); var second = Text(projected);
                    Check(Math.Abs(a.Y - b.Y) < .01 && Math.Abs(a.Height - b.Height) < .01, "lower/space-only original full strut must stay reserved");
                    Check(second.Length > 0 && second.All(t => Math.Abs(t.FontSize - 9) < .001), "all-lower/space-only visible glyph size must reduce");
                    Check(first.Length > 0 && second.Length > 0 && Math.Abs(first[0].Y - second[0].Y) < .01, "reduced glyph baseline must retain source full font baseline");
                    using (var saved = File.Create(Path.Combine(output, $"strut-{mode}-{(source[0] == ' ' ? "spaces" : "lower")}.pdf"))) FreeWAvaloniaPdfExport.Save(projected, saved);
                    return new { Source = source, Mode = mode, PlainCaret = a, ProjectedCaret = b, Plain = first, Projected = second };
                });

            Case("resolved-turkish-crlf", () =>
            {
                var fmt = Format with { AllCaps = true, LanguageTag = null };
                var paragraph = Paragraph("i\r\nx", fmt); var document = Document(paragraph); document.DefaultRun = Format with { LanguageTag = "tr-TR" };
                var view = View(document); var text = string.Concat(Text(view).Select(t => t.Text));
                Check(text == "İX", "resolved authored Turkish language must control ASCIIi under en-US process");
                view.PlaceCaretInHeaderFooter(false, 0, 3); var caret = Caret(view); Hit(view, new(caret.X + .01, caret.Y + 2));
                Check(view.HeaderFooterCaretInfo?.Offset == 3, "CRLF source boundary must not be normalized twice");
                Check(paragraph.PlainText == "i\r\nx", "Turkish/CRLF source must stay unchanged"); return new { Text = text, Caret = caret };
            });

            foreach (var mode in new[] { "literal", "table" })
            foreach (var footer in new[] { false, true })
                Case($"distinct-control-containment-{mode}-{footer}", () =>
                {
                    var first = new ContentControl(ContentControlKind.PlainText, Tag: "first-control");
                    var second = new ContentControl(ContentControlKind.DatePicker, Tag: "second-picker");
                    var fmt = Format with { AllCaps = true }; var paragraph = Paragraph("aa", fmt);
                    paragraph.Runs[0].Control = first; paragraph.Runs.Add(new Run(" ", fmt)); paragraph.Runs.Add(new Run("bb", fmt) { Control = second });
                    var view = View(Document(paragraph, mode, footer));
                    var rects = new[] { 0, 2, 3, 5 }.Select(offset => { view.PlaceCaretInHeaderFooter(footer, 0, offset); return Caret(view); }).ToArray();
                    object? At(double x) => typeof(DocumentView).GetMethod("ContentControlAtPoint", BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(view, [new Point(x, rects[0].Y + rects[0].Height / 2)]);
                    Check((bool)typeof(DocumentView).GetField("_hasContentControlGlyphs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!, "case-only HF controls must keep hover/picker capability active");
                    Check(ReferenceEquals(At((rects[0].X + rects[1].X) / 2), first), "first projected control containment must return original identity");
                    Check(ReferenceEquals(At((rects[2].X + rects[3].X) / 2), second), "second projected picker containment must return its own original metadata");
                    Check(At((rects[1].X + rects[2].X) / 2) is null, "literal gap must not inherit first control metadata");
                    Check(At(rects[3].X + 20) is null, "empty space beyond projected text must not hit a picker");
                    return new { Mode = mode, Footer = footer, FirstKind = first.Kind, SecondKind = second.Kind, Rects = rects };
                });

            foreach (var alignment in new[] { FreeW.Core.Model.TextAlignment.Right, FreeW.Core.Model.TextAlignment.Center })
            foreach (var footer in new[] { false, true })
                Case($"adjacent-cell-aligned-hit-{alignment}-{footer}", () =>
                {
                    var fmt = Format with { AllCaps = true }; var first = Paragraph("i", fmt); first.Formatting = first.Formatting with { Alignment = alignment };
                    var second = Paragraph("next", fmt); var document = Document(first, "literal", footer); var story = footer ? document.Footer! : document.Header!;
                    var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 180;
                    table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(first);
                    table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(second);
                    story.Table = table; story.Paragraphs.Clear(); story.Paragraphs.Add(first); story.Paragraphs.Add(second);
                    var view = View(document); view.PlaceCaretInHeaderFooter(footer, 0, 0); var caret = Caret(view);
                    Hit(view, new Point(caret.X + Width("I", fmt) / 2, caret.Y + caret.Height / 2));
                    Check(view.HeaderFooterCaretInfo?.ParaIdx == 0, "actual aligned first-cell glyph must not snap into adjacent case cell");
                    return new { Alignment = alignment, Footer = footer, Caret = caret, ActualParagraph = view.HeaderFooterCaretInfo?.ParaIdx };
                });

            foreach (var wrap in new[] { false, true })
                Case($"authored-cell-control-wrap-{wrap}", () =>
                {
                    var format = Format with { SmallCaps = true }; var paragraph = Paragraph("alpha beta gamma delta epsilon", format, true);
                    paragraph.Runs[0].Control = new ContentControl(ContentControlKind.DatePicker, Tag: "wrapped-picker");
                    paragraph.Formatting = paragraph.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = 20 };
                    var document = Document(paragraph, "table"); var table = document.Header!.Table!; table.PreferredWidthPt = 66; table.Rows[0].Cells[0].WrapText = wrap;
                    var view = View(document); var pdf = Text(view); var baselines = pdf.Select(t => t.Y).Distinct().ToArray();
                    Check(wrap ? baselines.Length > 1 : baselines.Length == 1, "admitted SDT must honor authored WrapText rather than legacy literal-only capability");
                    var fill = Flatten(view.BuildPdfContent().Pages.SelectMany(p => p.Ops)).OfType<PdfFillRect>().Single(f => f.Color == new PdfColor(221, 238, 255));
                    Check(Math.Abs(fill.Height - (baselines.Length * 20 + 8)) < .01, "row extent must reserve every full-source exact-height wrapped line plus authored padding");
                    var starts = new[] { 0, 6, 11, 17, 23 }; var carets = new List<Rect>();
                    foreach (var offset in wrap ? starts : new[] { 0 })
                    {
                        view.PlaceCaretInHeaderFooter(false, 0, offset); var available = MaybeCaret(view);
                        Check(available is not null, "wrapped source caret must remain available inside its expanded cell");
                        if (available is not { } caret) continue;
                        carets.Add(caret);
                        Hit(view, new(caret.X + .01, caret.Y + caret.Height / 2));
                        Check(view.HeaderFooterCaretInfo?.Offset == offset, "each wrapped SDT line hit must retain its source caret boundary");
                        var picker = typeof(DocumentView).GetMethod("ContentControlAtPoint", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [new Point(caret.X + 1, caret.Y + caret.Height / 2)]);
                        Check(ReferenceEquals(picker, paragraph.Runs[0].Control), "each wrapped SDT line must retain picker metadata");
                    }
                    if (wrap) Check(carets.Select(c => c.Y).Distinct().Count() > 1, "wrapped control caret must move to its actual later line");
                    var clipRight = carets[0].X - 6 * Scale + fill.Width * Scale;
                    var outside = typeof(DocumentView).GetMethod("ContentControlAtPoint", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [new Point(clipRight + 1, carets[0].Y + 2)]);
                    Check(outside is null, "control containment must respect the actual cell clip");
                    using (var saved = File.Create(Path.Combine(output, $"wrapped-control-{wrap}.pdf"))) FreeWAvaloniaPdfExport.Save(view, saved);
                    return new { Wrap = wrap, Baselines = baselines, RowHeight = fill.Height, Carets = carets, Pdf = pdf };
                });

            Case("wrapped-nonempty-atomic-field-endpoints", () =>
            {
                var format = Format with { AllCaps = true }; var paragraph = Paragraph("prefix ", format);
                var fieldFormat = format with { ColorHex = "#118833" }; var control = new ContentControl(ContentControlKind.DatePicker, Tag: "atomic-picker");
                var field = Run.DateField("cache", fieldFormat); field.Control = control; paragraph.Runs.Add(field); paragraph.Runs.Add(new Run(" tail", format));
                paragraph.Formatting = paragraph.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = 20 };
                var document = Document(paragraph, "table"); document.Header!.Table!.PreferredWidthPt = 66;
                var view = View(document); view.PlaceCaretInHeaderFooter(false, 0, 0); var start = Caret(view);
                view.PlaceCaretInHeaderFooter(false, 0, 12); var availableEnd = MaybeCaret(view);
                Check(availableEnd is not null, "wrapped atomic source end must retain an actual visible caret");
                Check(field.Text == "cache", "wrapped field must not overwrite source cache");
                if (availableEnd is not { } end) return new { Start = start, End = availableEnd };
                Check(end.Y > start.Y, "nonempty resolved atomic field must honor table wrapping");
                Hit(view, new(end.X + .01, end.Y + end.Height / 2)); Check(view.HeaderFooterCaretInfo?.Offset == 12, "wrapped atomic end maps to its original cache end");
                var green = Flatten(view.BuildPdfContent().Pages.SelectMany(p => p.Ops)).OfType<PdfText>().Where(t => t.Color == new PdfColor(17, 136, 51)).ToArray();
                var pageX = start.X - 42 * Scale; var pageY = start.Y - 22 * Scale;
                using var natural = new TextLayout("Ag", new Typeface(DocumentFontFamilyResolver.Resolve(format.FontFamily)), 11 * Scale, Brushes.Black);
                foreach (var text in green)
                {
                    var point = new Point(pageX + text.X * Scale + Width(text.Text, fieldFormat) / 2,
                        pageY + (document.Page.HeightPt - text.Y) * Scale - natural.TextLines[0].Baseline + 10 * Scale);
                    Hit(view, point); Check(view.HeaderFooterCaretInfo?.Offset is 7 or 12, "wrapped atomic field cannot invent internal source cache stops");
                    var picker = typeof(DocumentView).GetMethod("ContentControlAtPoint", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [point]);
                    Check(ReferenceEquals(picker, control), "wrapped atomic field retains its picker metadata");
                }
                Check(field.Text == "cache", "wrapped field must not overwrite source cache"); return new { Start = start, End = end, FieldSpans = green };
            });

            Case("zero-cache-atomic-source-fallback", () =>
            {
                var fmt = Format with { AllCaps = true }; var paragraph = Paragraph("left", fmt); var field = Run.PageNumberField(fmt); field.Text = string.Empty;
                paragraph.Runs.Add(field); paragraph.Runs.Add(new Run("right", fmt)); var view = View(Document(paragraph));
                var text = string.Concat(Text(view).Select(t => t.Text));
                Check(text == "left1right", "zero-cache field must explicitly preserve whole-paragraph legacy case when separate source endpoints are unavailable");
                var reasons = (System.Collections.IDictionary)typeof(DocumentView).GetField("_headerFooterCaseFallbacks", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
                Check(reasons.Contains(paragraph) && (string?)reasons[paragraph] == "zero-length-atomic-source", "zero-cache fallback must state its source-mapping reason");
                Check(field.Text.Length == 0 && paragraph.PlainText == "leftright", "zero-cache field must not invent authored text/stops");
                return new { Text = text, Source = paragraph.PlainText, CacheLength = field.Text.Length };
            });

            Case("atomic-field-literal-map", () =>
            {
                var fmt = Format with { AllCaps = true };
                var paragraph = Paragraph("left:", fmt); var field = Run.DateField("cache", fmt); paragraph.Runs.Add(field); paragraph.Runs.Add(new Run(":tail", fmt));
                var view = View(Document(paragraph));
                var semantic = Items(view).Select(i => (string)Field(i, "Text")!).Aggregate("", (a, b) => a + b);
                var fieldEndSemantic = semantic.Length - 5; var prefix = semantic[..fieldEndSemantic].ToUpperInvariant();
                view.PlaceCaretInHeaderFooter(false, 0, 0); var start = Caret(view);
                view.PlaceCaretInHeaderFooter(false, 0, 10); var end = Caret(view);
                Check(Math.Abs(end.X - start.X - Width(prefix, fmt)) < .15, "model end of atomic cache must map to end of resolved field, not displayedchar approximation");
                var fieldStart = start.X + Width("LEFT:", fmt); var fieldWidth = Width(prefix, fmt) - Width("LEFT:", fmt);
                Hit(view, new(fieldStart + fieldWidth * .5, start.Y + start.Height / 2));
                Check(view.HeaderFooterCaretInfo?.Offset is 5 or 10, "an atomic field must not expose an internal source cache stop");
                Check(field.Text == "cache" && paragraph.PlainText == "left:cache:tail", "field rendering must retain source cache and literal text");
                return new { Semantic = semantic, ExpectedCaretWidth = Width(prefix, fmt), ActualCaretWidth = end.X - start.X };
            });

            Case("wrapped-cell-width-and-full-strut", () =>
            {
                var paragraph = Paragraph("aaa aaa aaa aaa", Format with { SmallCaps = true });
                var document = Document(paragraph, "table"); document.Header!.Table!.PreferredWidthPt = 66;
                var view = View(document); var texts = Text(view);
                Check(texts.All(t => !t.Text.Contains('a')), "wrapped cell PDF must use projected glyphs");
                view.PlaceCaretInHeaderFooter(false, 0, paragraph.PlainText.Length); var caret = Caret(view);
                Hit(view, new(caret.X - .01, caret.Y + caret.Height / 2)); Check(view.HeaderFooterCaretInfo?.Offset == paragraph.PlainText.Length, "wrapped cell end maps to source");
                return new { Pdf = texts, Caret = caret };
            });

            foreach (var kind in new[] { "unicode", "rtl", "both", "small-bold", "small-italic", "small-font", "small-underline", "unknown-language", "opentype", "scripted-mark", "move-revision", "nested-revision" })
                Case("protected-" + kind, () =>
                {
                    var fmt = Format with { AllCaps = true };
                    if (kind.StartsWith("small")) fmt = fmt with { AllCaps = false, SmallCaps = true, Bold = kind == "small-bold", Italic = kind == "small-italic", Underline = kind == "small-underline", FontFamily = kind == "small-font" ? "Times New Roman" : "Calibri" };
                    if (kind == "both") fmt = fmt with { SmallCaps = true };
                    if (kind == "rtl") fmt = fmt with { Rtl = true };
                    if (kind == "unknown-language") fmt = fmt with { LanguageTag = "zz-ZZ" };
                    if (kind == "opentype") fmt = fmt with { StylisticSet = 1 };
                    var source = kind == "unicode" ? "aß" : "abc"; var paragraph = Paragraph(source, fmt);
                    if (kind == "scripted-mark") paragraph.MarkFormatting = Format with { VerticalAlign = VerticalAlign.Superscript };
                    if (kind == "move-revision") paragraph.Runs[0].MoveRevisionId = 7;
                    if (kind == "nested-revision") paragraph.Runs[0].NestedRevision = new(RevisionKind.Inserted, null, null);
                    var text = string.Concat(Text(View(Document(paragraph))).Select(t => t.Text));
                    Check(text == source, "unsupported whole paragraph must preserve source visual text"); return new { Kind = kind, Text = text };
                });
            Case("body-context-remains-semantic", () =>
            {
                var document = Document(Paragraph("title", Format with { AllCaps = true })); document.Blocks.Clear(); document.Blocks.Add(Paragraph("bodycase", Format with { AllCaps = true, ColorHex = "#334455" }));
                var pdf = Flatten(View(document).BuildPdfContent().Pages.SelectMany(p => p.Ops)).OfType<PdfText>().ToArray();
                Check(pdf.Any(t => t.Text == "bodycase"), "HF-only adapter must not enable body casing"); return new { Text = pdf.Select(t => t.Text).ToArray() };
            });
        }, CancellationToken.None);
        var receipt = new { Result = failures.Count == 0 ? "passed" : "failed", Renderer = "production Avalonia.Skia/UseHeadlessDrawing=false", Application = Identity(typeof(DocumentView).Assembly), Harness = Identity(typeof(HeaderFooterCaseRegression).Assembly), Cases = cases, Failures = failures, Qualification = "Actual production PDF operations, paint, measured caret geometry and saved PDFs. Serialized PDF glyph/font proof is inspected separately; no full Word parity claim." };
        File.WriteAllText(Path.Combine(output, "hf-case-regression.json"), JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Real Skia HF case entries: {cases.Count}; failures: {failures.Count}"); return failures.Count == 0 ? 0 : 1;
        void Check(bool pass, string message) { if (!pass) failures.Add(message); }
        void Case(string id, Func<object> run) { var start = failures.Count; try { var value = run(); cases.Add(new { Id = id, Result = failures.Count == start ? "passed" : "failed", Value = value }); } catch (Exception ex) { failures.Add(id + ": " + ex); cases.Add(new { Id = id, Result = "error" }); } }
    }
    private static object Identity(Assembly a) => new { Path = a.Location, Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location))).ToLowerInvariant(), Mvid = a.ManifestModule.ModuleVersionId, Version = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
    private static Paragraph Paragraph(string text, RunFormatting format, bool control = false) => new() { Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 }, Runs = { new Run(text, format) { Control = control ? new ContentControl(ContentControlKind.PlainText, Tag: "case-control") : null } } };
    private static TextDocument Document(Paragraph paragraph, string mode = "literal", bool footer = false)
    {
        var d = TextDocument.CreateEmpty(); d.DefaultRun = Format; d.Page.WidthPt = 360; d.Page.HeightPt = 480;
        d.Page.MarginLeftPt = d.Page.MarginRightPt = d.Page.MarginTopPt = d.Page.MarginBottomPt = 36; d.Page.HeaderDistancePt = d.Page.FooterDistancePt = 18;
        var story = new HeaderFooter(); story.Paragraphs.Add(paragraph);
        if (mode == "table") { var t = Table.Create(1, 1); t.AutoFit = AutoFitMode.Fixed; t.PreferredWidthPt = 180; t.DefaultCellMargins = new(4, 6, 4, 6); t.Rows[0].Cells[0].Paragraphs.Clear(); t.Rows[0].Cells[0].Paragraphs.Add(paragraph); t.Rows[0].Cells[0].ShadingColorHex = "#DDEEFF"; story.Table = t; }
        if (footer) d.Footer = story; else d.Header = story; return d;
    }
    private static DocumentView View(TextDocument d) { var c = typeof(DocumentView).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(CustomDictionaryStore)], null)!; var v = (DocumentView)c.Invoke([new CustomDictionaryStore(null)]); v.LoadDocument(d); v.Measure(new Size(1000, 1400)); v.Arrange(new Rect(0, 0, 1000, 1400)); return v; }
    private static double Width(string text, RunFormatting f) { using var l = new TextLayout(text, new Typeface(DocumentFontFamilyResolver.Resolve(f.FontFamily), f.Italic ? FontStyle.Italic : FontStyle.Normal, f.Bold ? FontWeight.Bold : FontWeight.Normal), (f.FontSizePt ?? 11) * Scale, Brushes.Black); return l.WidthIncludingTrailingWhitespace; }
    private static PdfText[] Text(DocumentView v) => Flatten(v.BuildPdfContent().Pages.SelectMany(p => p.Ops)).OfType<PdfText>().Where(t => t.Color == Ink).ToArray();
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops) { foreach (var op in ops) if (op is PdfClipGroup c) { foreach (var x in Flatten(c.Ops)) yield return x; } else if (op is PdfOpacityGroup o) { foreach (var x in Flatten(o.Ops)) yield return x; } else yield return op; }
    private static object? Field(object o, string n) => o.GetType().GetField(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o);
    private static IEnumerable<object> Items(DocumentView v) => ((System.Collections.IEnumerable)typeof(DocumentView).GetField("_headerFooterItems", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(v)!).Cast<object>();
    private static Rect? MaybeCaret(DocumentView v) { object?[] a = [null]; var ok = (bool)typeof(DocumentView).GetMethod("TryGetHfCaretRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(v, a)!; return ok ? (Rect)a[0]! : null; }
    private static Rect Caret(DocumentView v) => MaybeCaret(v) ?? throw new InvalidOperationException("No actual HF caret");
    private static void Hit(DocumentView v, Point p) => typeof(DocumentView).GetMethod("TryHitTestHeaderFooter", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(v, [p, false]);
    private static void Paint(DocumentView v) { var g = new DrawingGroup(); using var c = g.Open(); v.Render(c); }
}
