using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;

// Runs inside the existing production Skia harness, not the dummy-font xUnit host.
internal static class BodyLineMetricRegression
{
    private const double DipPerPoint = 4d / 3;

    internal static async Task<int> RunAsync(string output, string? baselinePath = null)
    {
        Directory.CreateDirectory(output);
        var failures = new List<string>();
        var framework = new List<object>();
        var cadence = new List<object>();
        var characterizations = new List<object>();
        var reservations = new List<object>();
        var softEmptyLines = new List<object>();
        var exclusions = new List<object>();
        var decoratedLegacy = new List<object>();
        var familyCadence = new List<object>();
        string? shaperBackend = null;
        var baselineBytes = baselinePath is null ? null : File.ReadAllBytes(baselinePath);
        using var baselineDocument = baselineBytes is null ? null : JsonDocument.Parse(baselineBytes);
        var baselineControls = baselineDocument?.RootElement.GetProperty("ProtectedStrutCharacterizations").EnumerateArray()
            .ToDictionary(item => item.GetProperty("Id").GetString()!, item => item.GetProperty("FirstToNextParagraphAdvance").GetDouble());
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly);
        await session.Dispatch(() =>
        {
            shaperBackend = TextShaper.Current.GetType().FullName;
            foreach (var size in new[] { 11d, 12d })
            foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                var formatting = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = size, Bold = bold, Italic = italic };
                var metrics = Measure("Age", formatting);
                framework.Add(new { Id = $"Calibri-{size}-{bold}-{italic}", Metrics = metrics });
                Check(metrics.PlatformTypefaces.Count > 0 && metrics.PlatformTypefaces.All(name => name.Contains("Skia", StringComparison.Ordinal)),
                    "Expected real Skia platform typefaces rather than headless dummy fonts");
                Check(metrics.FormattedHeight > 0 && metrics.FormattedBaseline > 0 && metrics.FormattedBaseline <= metrics.FormattedHeight,
                    "FormattedText returned invalid natural metrics");
                Check(metrics.LineHeight > 0 && metrics.LineBaseline > 0 && metrics.LineBaseline <= metrics.LineHeight,
                    "TextLine returned invalid natural metrics");
                Check(Math.Abs(metrics.FormattedHeight - metrics.LineHeight) < 0.01,
                    "Uniform FormattedText/TextLine heights disagree");
                Check(Math.Abs(metrics.FormattedBaseline - metrics.LineBaseline) < 0.01,
                    "Uniform FormattedText/TextLine baselines disagree");
                foreach (var shaped in new[] { false, true })
                {
                    var text = shaped ? "Age\u0301" : "Age";
                    var reference = Measure(text, formatting);
                    var paragraph = Paragraph(text + "\n" + text + "\n" + text, formatting);
                    var document = Document(formatting, paragraph);
                    var view = View(document);
                    var ys = new[] { 0, text.Length + 1, 2 * (text.Length + 1) }.Select(offset => CaretY(view, 0, offset)).ToArray();
                    var actualShaped = (bool)typeof(DocumentView).GetMethod("BodyUsesShapedLiteralText", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(view, [paragraph])!;
                    var expected = reference.LineHeight * paragraph.Formatting.LineSpacing;
                    var advances = ys.Zip(ys.Skip(1), (a, b) => b - a).ToArray();
                    var id = $"{size}-{bold}-{italic}-{(shaped ? "shaped" : "scalar")}";
                    Check(actualShaped == shaped, id + ": wrong production path admitted");
                    Check(advances.All(value => Math.Abs(value - expected) < 0.01),
                        id + ": actual body advance differs from live framework natural height × authored multiple");
                    Check(paragraph.PlainText == text + "\n" + text + "\n" + text,
                        id + ": layout changed source text");
                    cadence.Add(new { Id = id, Shaped = actualShaped, Reference = reference, ExpectedAdvance = expected,
                        ActualAdvances = advances, ActualCaretY = ys, AuthoredMultiple = paragraph.Formatting.LineSpacing });
                }
            }
            foreach (var (id, family, text) in new[]
            {
                ("installed", "Arial", "Age"),
                ("missing-family", "Synthetic Missing Family", "Age"),
                ("glyph-fallback", "Calibri", "A😀g")
            })
                framework.Add(new { Id = id, Metrics = Measure(text, RunFormatting.Default with { FontFamily = family, FontSizePt = 11 }) });

            foreach (var (id, family, text, shaped) in new[]
            {
                ("Arial-scalar", "Arial", "Age", false),
                ("Arial-shaped", "Arial", "Age\u0301", true),
                ("missing-scalar", "Synthetic Missing Family", "Age", false),
                ("missing-shaped", "Synthetic Missing Family", "Age\u0301", true),
                ("emoji-shaped", "Calibri", "A😀g", true)
            })
            {
                var format = RunFormatting.Default with { FontFamily = family, FontSizePt = 11 };
                var reference = Measure(text, format);
                var strut = Measure("Ag", format);
                var paragraph = Paragraph(text + "\n" + text, format);
                var view = View(Document(format, paragraph));
                var actual = CaretY(view, 0, text.Length + 1) - CaretY(view, 0, 0);
                var actualShaped = (bool)typeof(DocumentView).GetMethod("BodyUsesShapedLiteralText", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(view, [paragraph])!;
                var expected = Math.Max(strut.FormattedHeight, reference.LineHeight) * paragraph.Formatting.LineSpacing;
                Check(actualShaped == shaped, id + ": wrong production path admitted");
                Check(Math.Abs(actual - expected) < 0.01, id + ": body cadence differs from live strut/fallback maximum");
                if (id == "emoji-shaped")
                    Check(reference.ActualFamilies.Count > 1, id + ": expected a real glyph fallback in this Mac control");
                familyCadence.Add(new { Id = id, Shaped = actualShaped, Reference = reference, Strut = strut,
                    ExpectedAdvance = expected, ActualAdvance = actual });
            }

            foreach (var size in new[] { 11d, 12d })
            foreach (var shaped in new[] { false, true })
            foreach (var kind in new[] { "keep-next-first-line", "keep-next-whole", "keep-lines", "widow" })
            {
                var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = size };
                var text = shaped ? "Age\u0301" : "Age";
                var reference = Measure(text, format);
                var expectedAdvance = reference.LineHeight * 1.15;
                var fitLines = kind is "keep-next-whole" or "keep-lines" ? 3 : 2;
                var contentHeight = (600 - 2 * 72) * DipPerPoint;
                // Exact-height filler establishes the same origin before and after the candidate.
                // A quarter point of slack tests the real measured boundary, not a guessed font ratio.
                var leading = contentHeight - fitLines * expectedAdvance - 0.25 * DipPerPoint;
                var filler = Paragraph(string.Join("\n", Enumerable.Repeat("filler", 16)), format);
                filler.Formatting = filler.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = leading / 16 / DipPerPoint };
                var heading = Paragraph(text, format);
                var body = Paragraph(string.Join("\n", Enumerable.Repeat(text, kind == "widow" ? 4 : kind is "keep-next-whole" ? 2 : kind is "keep-lines" ? 3 : 1)), format);
                if (kind.StartsWith("keep-next")) heading.Formatting = heading.Formatting with { KeepWithNext = true };
                if (kind is "keep-next-whole" or "keep-lines") body.Formatting = body.Formatting with { KeepLinesTogether = true };
                if (kind == "widow") body.Formatting = body.Formatting with { WidowControl = true, WidowControlIsSet = true };
                var document = kind.StartsWith("keep-next") ? Document(format, filler, heading, body) : Document(format, filler, body);
                document.Page.HeightPt = 600;
                var view = View(document);
                var firstBlock = 1;
                var firstY = CaretY(view, firstBlock, 0);
                var firstPage = view.CaretPageIndex;
                var bodyBlock = document.Blocks.Count - 1;
                var lastY = CaretY(view, bodyBlock, body.PlainText.LastIndexOf(text, StringComparison.Ordinal));
                var lastPage = view.CaretPageIndex;
                var id = $"{kind}-{size}-{(shaped ? "shaped" : "scalar")}";
                Check(firstPage == 0, id + ": metric reservation moved a naturally fitting first line/group");
                Check(lastPage == (kind == "widow" ? 1 : 0), id + ": keep/widow boundary differs from independent measured fit");
                var origin = CaretY(view, 0, 0);
                Check(Math.Abs(firstY - origin - leading) < 0.01, id + ": first-line reservation and placement disagree");
                reservations.Add(new { Id = id, ExpectedAdvance = expectedAdvance, Leading = leading,
                    FirstPage = firstPage, LastPage = lastPage, FirstY = firstY, LastY = lastY, OriginY = origin });
            }

            // Characterize protected semantics before selecting a strut policy. These are observed
            // current values, not acceptance assertions that would bless the existing default floor.
            foreach (var id in new[] { "native-unset", "empty", "mark-18", "superscript", "subscript", "mixed-24", "exact-8", "minimum-8", "minimum-24", "omitted-imported", "spaces", "tab", "mixed-small", "mark-18-text", "inline-object" })
            {
                var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
                var first = Paragraph("Age", format);
                var second = Paragraph("Age", format);
                if (id == "native-unset") first.Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 };
                if (id is "empty" or "mark-18") first.Runs.Clear();
                if (id is "mark-18" or "mark-18-text") first.MarkFormatting = format with { FontSizePt = 18 };
                if (id == "spaces") first.Runs[0].Text = "   ";
                if (id == "tab") first.Runs[0].Text = "\t";
                if (id == "mixed-small") first.Runs.Add(new Run("small", format with { FontSizePt = 10 }));
                if (id == "inline-object") { first.Runs.Clear(); first.Runs.Add(Run.FromShape(Shape.TextBoxWith("box", 24, 24))); }
                if (id == "superscript") first.Runs[0].Formatting = format with { VerticalAlign = VerticalAlign.Superscript };
                if (id == "subscript") first.Runs[0].Formatting = format with { VerticalAlign = VerticalAlign.Subscript };
                if (id == "mixed-24") first.Runs.Add(new Run("tall", format with { FontSizePt = 24 }));
                if (id == "exact-8") first.Formatting = first.Formatting with { LineRule = LineSpacingRule.Exact, LineHeightPt = 8 };
                if (id == "minimum-8") first.Formatting = first.Formatting with { LineRule = LineSpacingRule.AtLeast, LineHeightPt = 8 };
                if (id == "minimum-24") first.Formatting = first.Formatting with { LineRule = LineSpacingRule.AtLeast, LineHeightPt = 24 };
                var document = Document(format, first, second);
                if (id == "omitted-imported")
                {
                    document.UseWordApplicationDefaultLineSpacing = true;
                    document.UseWordApplicationDefaultRunFormatting = true;
                    first.Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 };
                }
                var view = View(document);
                var y0 = CaretY(view, 0, 0); var y1 = CaretY(view, 1, 0);
                characterizations.Add(new { Id = id, FirstToNextParagraphAdvance = y1 - y0,
                    NaturalDefault = Measure("Age", format), FirstFormatting = first.Formatting, MarkFormatting = first.MarkFormatting });
            }
            foreach (var shaped in new[] { false, true })
            {
                var format = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 11 };
                var text = shaped ? "Age\u0301" : "Age";
                var paragraph = Paragraph(text + "\n\n" + text + "\n", format);
                var view = View(Document(format, paragraph));
                var offsets = new[] { 0, text.Length + 1, text.Length + 2, 2 * text.Length + 3 };
                var ys = offsets.Select(offset => CaretY(view, 0, offset)).ToArray();
                var advances = ys.Zip(ys.Skip(1), (a, b) => b - a).ToArray();
                var expected = Measure(text, format).LineHeight * 1.15;
                Check(advances.All(value => Math.Abs(value - expected) < 0.01),
                    $"soft-empty-{shaped}: interior/trailing empty lines did not inherit the admitted live strut");
                Check(paragraph.PlainText == text + "\n\n" + text + "\n", "Soft empty-line fixture source changed");
                softEmptyLines.Add(new { Shaped = shaped, ExpectedAdvance = expected, ActualAdvances = advances, SourceOffsets = offsets });

                var legacy = baselineControls is not null ? baselineControls["empty"]
                    : JsonSerializer.SerializeToElement(characterizations).EnumerateArray()
                        .Single(item => item.GetProperty("Id").GetString() == "empty").GetProperty("FirstToNextParagraphAdvance").GetDouble();
                foreach (var kind in new[] { "underline", "strike", "double-strike", "hyperlink" })
                {
                    var decorated = format with { Underline = kind == "underline", Strikethrough = kind == "strike",
                        DoubleStrikethrough = kind == "double-strike" };
                    var source = Paragraph(text + "\n" + text, decorated);
                    if (kind == "hyperlink") source.Runs[0].HyperlinkUrl = "https://example.invalid/target";
                    var decoratedView = View(Document(format, source));
                    var actual = CaretY(decoratedView, 0, text.Length + 1) - CaretY(decoratedView, 0, 0);
                    Check(Math.Abs(actual - legacy) < 0.01, $"decoration-{kind}-{shaped}: PDF-sensitive decoration changed legacy cadence");
                    decoratedLegacy.Add(new { Kind = kind, TextRequiresShaping = shaped, ActualAdvance = actual,
                        ExpectedAdvance = legacy, LegacyReference = baselineControls is null
                            ? "same-process protected empty control" : "retained pre-fix protected control" });
                }
                foreach (var kind in new[] { "drawing", "table", "frame", "header-only" })
                {
                    var source = Paragraph(text + "\n" + text, format);
                    var document = Document(format, source);
                    AddExclusionSource(document, kind);
                    var floatedView = View(document);
                    var actual = CaretY(floatedView, 0, text.Length + 1) - CaretY(floatedView, 0, 0);
                    var target = kind == "header-only" ? expected : legacy;
                    Check(Math.Abs(actual - target) < 0.01,
                        $"exclusion-{kind}-{shaped}: later source fallback or HF isolation differs from its measured control");
                    exclusions.Add(new { Kind = kind, Shaped = shaped, ActualAdvance = actual, ExpectedAdvance = target,
                        LegacyReference = baselineControls is null ? "same-process protected empty control" : "retained pre-fix protected control",
                        SourceAddedAfterOrdinaryParagraph = true });
                }
            }
        }, CancellationToken.None);
        object? protectedBaseline = null;
        if (baselinePath is not null)
        {
            var previous = baselineControls!;
            var current = JsonSerializer.SerializeToElement(characterizations).EnumerateArray()
                .ToDictionary(item => item.GetProperty("Id").GetString()!, item => item.GetProperty("FirstToNextParagraphAdvance").GetDouble());
            Check(previous.Keys.Order().SequenceEqual(current.Keys.Order()), "Protected baseline case membership changed");
            foreach (var (id, value) in current)
                Check(previous.TryGetValue(id, out var expected) && Math.Abs(value - expected) < 0.01,
                    id + ": protected compatibility strut changed from the pre-fix live observation");
            protectedBaseline = new { Path = baselinePath, Sha256 = Convert.ToHexString(SHA256.HashData(baselineBytes!)).ToLowerInvariant(), Controls = current.Count };
        }
        var application = typeof(DocumentView).Assembly;
        var harness = typeof(BodyLineMetricRegression).Assembly;
        var receipt = new
        {
            Result = failures.Count == 0 ? "passed" : "failed", Renderer = "Avalonia.Skia; UseHeadlessDrawing=false",
            Application = Identity(application), Harness = Identity(harness), LoadedManagedIdentities = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location) && (assembly.GetName().Name?.StartsWith("FreeW", StringComparison.Ordinal) == true
                    || assembly.GetName().Name is "Free.Shared.Pdf.Skia" or "Avalonia.Base" or "Avalonia.Skia" or "SkiaSharp"))
                .Select(Identity).ToArray(), ShaperFacade = shaperBackend, Framework = framework, Cadence = cadence, Reservations = reservations, SoftEmptyLines = softEmptyLines, SourceExclusions = exclusions, DecoratedLegacy = decoratedLegacy, FamilyCadence = familyCadence,
            ProtectedStrutCharacterizations = characterizations, ProtectedBaseline = protectedBaseline, Failures = failures,
            Qualification = "Live FormattedText/TextLayout natural metrics and production caret cadence. No PDF baseline/omitted-default/table/HF policy assertion or raster fidelity claim."
        };
        File.WriteAllText(Path.Combine(output, "body-line-metric-regression.json"), JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Real Skia body metric cases: {framework.Count} framework, {cadence.Count} cadence, {reservations.Count} reservation, {softEmptyLines.Count} soft-empty, {exclusions.Count} source-exclusion, {decoratedLegacy.Count} decoration, {familyCadence.Count} family-cadence, {characterizations.Count} protected observations; failures: {failures.Count}");
        return failures.Count == 0 ? 0 : 1;

        void Check(bool value, string message) { if (!value) failures.Add(message); }
    }

    private static void AddExclusionSource(TextDocument document, string kind)
    {
        if (kind == "drawing")
        {
            var shape = new Shape(ShapeKind.Rectangle, 24, 24, "#334455")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            document.Blocks.Add(new Paragraph { Runs = { Run.FromShape(shape) } });
        }
        else if (kind == "frame")
            document.Blocks.Add(new Paragraph("framed") { Frame = new ParagraphFrame { Signature = "h=240;w=480;wrap=around" } });
        else
        {
            var table = Table.Create(1, 1); table.TextWrapping = true;
            table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("table"));
            if (kind == "header-only")
            {
                var header = new HeaderFooter { Table = table };
                header.Paragraphs.Add(table.Rows[0].Cells[0].Paragraphs[0]);
                document.FinalSectionHeadersFooters.Header = header;
            }
            else document.Blocks.Add(table);
        }
    }

    private static object Identity(Assembly assembly) => new
    {
        Path = assembly.Location, Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))).ToLowerInvariant(),
        Mvid = assembly.ManifestModule.ModuleVersionId,
        InformationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    };

    private sealed record NaturalMetrics(double FormattedHeight, double FormattedBaseline, double LineHeight,
        double LineBaseline, IReadOnlyList<string> ActualFamilies, IReadOnlyList<string> PlatformTypefaces);

    private static NaturalMetrics Measure(string text, RunFormatting formatting)
    {
        var typeface = new Typeface(DocumentFontFamilyResolver.Resolve(formatting.FontFamily),
            formatting.Italic ? FontStyle.Italic : FontStyle.Normal, formatting.Bold ? FontWeight.Bold : FontWeight.Normal);
        var em = (formatting.FontSizePt ?? 11) * DipPerPoint;
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, em, Brushes.Black);
        using var layout = new TextLayout(text, typeface, em, Brushes.Black);
        var line = layout.TextLines.Single();
        var families = line.TextRuns.OfType<ShapedTextRun>().Select(run => run.GlyphRun.GlyphTypeface.FamilyName).Distinct().ToArray();
        var platforms = line.TextRuns.OfType<ShapedTextRun>().Select(run => run.GlyphRun.GlyphTypeface.PlatformTypeface.GetType().FullName ?? "unknown").Distinct().ToArray();
        return new(formatted.Height, formatted.Baseline, line.Height, line.Baseline, families, platforms);
    }

    private static Paragraph Paragraph(string text, RunFormatting formatting) => new()
    {
        Formatting = ParagraphFormatting.Default with
        {
            LineRule = LineSpacingRule.Multiple, LineSpacing = 1.15, LineSpacingIsSet = true,
            SpaceBeforePt = 0, SpaceAfterPt = 0, WidowControl = false, WidowControlIsSet = true
        },
        Runs = { new Run(text, formatting) }
    };

    private static TextDocument Document(RunFormatting formatting, params Paragraph[] paragraphs)
    {
        var document = new TextDocument { DefaultRun = formatting };
        document.Page.WidthPt = 612; document.Page.HeightPt = 792;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 72;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Blocks.AddRange(paragraphs);
        return document;
    }

    private static DocumentView View(TextDocument document)
    {
        var constructor = typeof(DocumentView).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(CustomDictionaryStore)], null)!;
        var view = (DocumentView)constructor.Invoke([new CustomDictionaryStore(null)]);
        view.LoadDocument(document); view.Measure(new Size(1000, 4000)); view.Arrange(new Rect(0, 0, 1000, 4000));
        return view;
    }

    private static double CaretY(DocumentView view, int block, int offset)
    {
        typeof(DocumentView).GetMethod("MoveCaretToBlock", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, [block, offset]);
        return view.CaretTop;
    }
}
