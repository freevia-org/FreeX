using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;
using SkiaSharp;

internal static class DocumentFontFallbackRegression
{
    private const double Scale = 4d / 3;
    private static string? FamilyAt(TextLayout layout, int offset)
    {
        foreach (var line in layout.TextLines)
        {
            var position = line.FirstTextSourceIndex;
            foreach (var run in line.TextRuns)
            {
                if (offset >= position && offset < position + run.Length && run is ShapedTextRun shaped)
                    return shaped.ShapedBuffer.GlyphTypeface.FamilyName;
                position += run.Length;
            }
        }
        return null;
    }
    internal static async Task<int> RunAsync(string output, string? candidate)
    {
        Directory.CreateDirectory(output);
        string? defaultFamily = null; var spaced = new List<object>();
        var failures = new List<string>(); var faces = new List<object>(); var controls = new List<object>(); var protectedFallbacks = new List<object>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            defaultFamily = FontManager.Current.DefaultFontFamily.Name;
            var installed = FontManager.Current.SystemFonts.Any(f => f.Name.Equals("Cambria", StringComparison.OrdinalIgnoreCase));
            foreach (var face in Enum.GetValues<PdfFontFace>())
            {
                var bold = face is PdfFontFace.Bold or PdfFontFace.BoldItalic; var italic = face is PdfFontFace.Italic or PdfFontFace.BoldItalic;
                var typeface = new Typeface(DocumentFontFamilyResolver.Resolve("Cambria"), italic ? FontStyle.Italic : FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal);
                var glyph = typeface.GlyphTypeface;
                var raw = new Typeface("Cambria", italic ? FontStyle.Italic : FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal).GlyphTypeface;
                var useNative = raw.FamilyName.Equals("Cambria", StringComparison.OrdinalIgnoreCase);
                var live = new FormattedText("HEADING", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 14 * Scale, Brushes.Black);
                using var shaped = new TextLayout("HEADING", typeface, 14 * Scale, Brushes.Black);
                if (Math.Abs(live.Width - shaped.Width) > .02) failures.Add($"{face}: scalar and shaped framework widths differ");
                var unkerned = new FormattedText("HEADING", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 14 * Scale, Brushes.Black);
                unkerned.SetFontFeatures(new FontFeatureCollection([FontFeature.Parse("kern=0")]));
                var paragraph = new Paragraph(); var format = RunFormatting.Default with { FontFamily = "Cambria", FontSizePt = 14, Bold = bold, Italic = italic };
                paragraph.Runs.Add(new Run("HEADING TEXT", format)); var doc = TextDocument.CreateEmpty(); doc.Blocks.Clear(); doc.Blocks.Add(paragraph);
                var view = new DocumentView(); view.LoadDocument(doc); view.Measure(new Size(1000, 1400)); view.Arrange(new Rect(0, 0, 1000, 1400));
                var pdfPath = Path.Combine(output, $"product-{face}.pdf"); using (var saved = File.Create(pdfPath)) FreeWAvaloniaPdfExport.Save(view, saved);
                using (var image = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96))) { image.Render(view); image.Save(Path.Combine(output, $"product-{face}.png")); }
                using var roundtrip = new MemoryStream(); DocxWriter.Write(doc, roundtrip); roundtrip.Position = 0;
                if (paragraph.Runs.Single().Formatting != format || DocxReader.Read(roundtrip).Paragraphs.First().Runs.First().Formatting.FontFamily != "Cambria") failures.Add($"{face}: authored font changed");
                if (!glyph.FamilyName.Equals(useNative ? "Cambria" : "Caladea", StringComparison.OrdinalIgnoreCase)) failures.Add($"{face}: selected {glyph.FamilyName}, expected {(useNative ? "Cambria" : "Caladea")}");
                if (useNative)
                {
                    if (glyph.Style != raw.Style || glyph.Weight != raw.Weight || glyph.FontSimulations != raw.FontSimulations) failures.Add($"{face}: native face behavior changed from raw installed Cambria");
                }
                else if (glyph.Style != (italic ? FontStyle.Italic : FontStyle.Normal) || glyph.Weight != (bold ? FontWeight.Bold : FontWeight.Normal) || glyph.FontSimulations != FontSimulations.None) failures.Add($"{face}: bundled face is simulated or incorrect");
                object? measurement = null;
                if (candidate is not null)
                {
                    var path = Path.Combine(candidate, $"Caladea-{face}.ttf"); using var sk = SKTypeface.FromFile(path) ?? throw new InvalidDataException(path);
                    using var font = new SKFont(sk, 14); var metrics = font.Metrics;
                    var samples = new[] { 11f, 12f, 14f }.Select(size =>
                    {
                        using var sample = new SKFont(sk, size);
                        return new { Size = size, Heading = sample.MeasureText("HEADING"), Text = sample.MeasureText("TEXT"), Page = sample.MeasureText("Page"), Digit = sample.MeasureText("2") };
                    }).ToArray();
                    var candidatePdf = new PdfContentDocument([new PdfContentPage(400, 160, [new PdfText(36, 100, 14, face, PdfColor.Black, "HEADING TEXT", "Cambria")])]);
                    using (var saved = File.Create(Path.Combine(output, $"candidate-{face}.pdf"))) SkiaPdfWriter.Write(candidatePdf, saved, null, (_, requested) => File.OpenRead(Path.Combine(candidate, $"Caladea-{requested}.ttf")));
                    measurement = new { Sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), sk.FamilyName, sk.FontStyle.Weight, sk.FontStyle.Slant, Width14 = font.MeasureText("HEADING"), metrics.Ascent, metrics.Descent, metrics.Leading, SizeSamples = samples, Qualification = "Live Skia font from pinned bytes; candidate PDF is explicit-source evaluation, not product resolver selection." };
                }
                faces.Add(new { Face = face.ToString(), InstalledCambria = installed, UsesNativeFace = useNative, RawFamily = raw.FamilyName, RawStyle = raw.Style.ToString(), RawWeight = raw.Weight.ToString(), RawSimulations = raw.FontSimulations.ToString(), ActualFamily = glyph.FamilyName, ActualStyle = glyph.Style.ToString(), ActualWeight = glyph.Weight.ToString(), Simulations = glyph.FontSimulations.ToString(), FrameworkWidthPt = live.Width / Scale, FrameworkHeightPt = live.Height / Scale, FrameworkBaselinePt = live.Baseline / Scale, FrameworkUnkernedWidthPt = unkerned.Width / Scale, Candidate = measurement });
            }
            foreach (var family in new[] { "Calibri", "Arial", "Cambria Math", "Cambria, Arial", "Example missing family", "Cambria" })
            foreach (var text in new[] { "AVATAR office 0123", "Latin αЖ 中 🙂 العربية e\u0301" })
            {
                var typeface = new Typeface(DocumentFontFamilyResolver.Resolve(family)); using var layout = new TextLayout(text, typeface, 14 * Scale, Brushes.Black);
                var runs = layout.TextLines.SelectMany(l => l.TextRuns).OfType<ShapedTextRun>().Select(r => new { Text = r.Text.ToString(), Family = r.ShapedBuffer.GlyphTypeface.FamilyName, Glyphs = r.ShapedBuffer.Select(g => new { g.GlyphIndex, g.GlyphCluster }).ToArray() }).ToArray();
                if (runs.Length == 0 || runs.Any(r => r.Glyphs.Any(g => g.GlyphIndex == 0))) failures.Add($"{family}: missing shaped glyph in {text}");
                if (family != "Calibri" && family != "Cambria" && DocumentFontFamilyResolver.Resolve(family) != new FontFamily(family)) failures.Add($"{family}: unrelated family request changed");
                if (family == "Cambria")
                {
                    using var legacy = new TextLayout(text, new Typeface("Cambria"), 14 * Scale, Brushes.Black);
                    foreach (var token in new[] { "α", "Ж", "中", "🙂", "العربية" })
                    {
                        var offset = text.IndexOf(token, StringComparison.Ordinal); if (offset < 0) continue;
                        var before = FamilyAt(legacy, offset); var after = FamilyAt(layout, offset);
                        if (before != after) failures.Add($"Cambria {token}: fallback changed {before} -> {after}");
                        protectedFallbacks.Add(new { Source = token, LegacyRawCambriaFamily = before, ProjectedFamily = after });
                    }
                }
                var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var paragraph = new Paragraph();
                var format = RunFormatting.Default with { FontFamily = family, FontSizePt = 14 };
                paragraph.Runs.Add(new Run(text, format)); document.Blocks.Add(paragraph);
                var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(1000, 1400)); view.Arrange(new Rect(0, 0, 1000, 1400));
                var file = $"control-{controls.Count:D2}.pdf"; using (var saved = File.Create(Path.Combine(output, file))) FreeWAvaloniaPdfExport.Save(view, saved);
                if (paragraph.PlainText != text || paragraph.Runs.Single().Formatting != format) failures.Add($"{family}: source changed during fallback export");
                controls.Add(new { Family = family, Source = text, WidthPt = layout.Width / Scale, HeightPt = layout.Height / Scale, Runs = runs, Pdf = file });
            }
            var rawBold = new Typeface("Cambria", FontStyle.Normal, FontWeight.Bold).GlyphTypeface;
            var nativeBold = rawBold.FamilyName.Equals("Cambria", StringComparison.OrdinalIgnoreCase);
            foreach (var (kind, source) in new[] { ("literal", "HEADING"), ("mixed", "HEADING αЖ 中 🙂") })
            {
            var spacedDocument = TextDocument.CreateEmpty(); spacedDocument.Blocks.Clear();
            var spacedParagraph = new Paragraph(); var spacedFormat = RunFormatting.Default with { FontFamily = "Cambria", FontSizePt = 14, Bold = true, CharacterSpacingPt = .5 };
            spacedParagraph.Runs.Add(new Run(source, spacedFormat)); spacedDocument.Blocks.Add(spacedParagraph);
            var spacedView = new DocumentView(); spacedView.LoadDocument(spacedDocument); spacedView.Measure(new Size(1000, 1400)); spacedView.Arrange(new Rect(0, 0, 1000, 1400));
            using var spacedPdf = new MemoryStream(); FreeWAvaloniaPdfExport.Save(spacedView, spacedPdf);
            File.WriteAllBytes(Path.Combine(output, $"character-spaced-Cambria-{kind}.pdf"), spacedPdf.ToArray());
            using (var image = new RenderTargetBitmap(new PixelSize(1000, 1400), new Vector(96, 96))) { image.Render(spacedView); image.Save(Path.Combine(output, $"character-spaced-Cambria-{kind}.png")); }
            var embedded = Regex.Matches(Encoding.Latin1.GetString(spacedPdf.ToArray()), @"/BaseFont\s*/([^\s/]+)").Select(m => m.Groups[1].Value).Distinct().ToArray();
            var expectedSpacingFamily = nativeBold ? "Cambria" : "Caladea-Bold";
            if (!embedded.Any(name => nativeBold ? name.Split('+')[^1].StartsWith(expectedSpacingFamily, StringComparison.Ordinal) : name.EndsWith(expectedSpacingFamily, StringComparison.Ordinal))) failures.Add($"Cambria character spacing {kind}: actual PDF lost the selected {expectedSpacingFamily} face");
            if (spacedParagraph.PlainText != source || spacedParagraph.Runs.Single().Formatting != spacedFormat) failures.Add("Character spacing export changed source");
            spaced.Add(new { Kind = kind, Source = spacedParagraph.PlainText, SourceFamily = spacedFormat.FontFamily, spacedFormat.CharacterSpacingPt, PdfBaseFonts = embedded, PlannedFamilies = spacedView.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>().Select(t => t.FontFamily).Distinct().ToArray() });
            }
        }, CancellationToken.None);
        object Identity(Type t) => new { Path = t.Assembly.Location, Sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(t.Assembly.Location))), Mvid = t.Assembly.ManifestModule.ModuleVersionId, Version = t.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion };
        File.WriteAllText(Path.Combine(output, "document-font-regression.json"), JsonSerializer.Serialize(new { Result = failures.Count == 0 ? "passed" : "failed", Renderer = "production Avalonia.Skia / UseHeadlessDrawing=false", DefaultFamily = defaultFamily, Application = Identity(typeof(DocumentView)), Harness = Identity(typeof(DocumentFontFallbackRegression)), Services = Identity(typeof(Free.Shared.AppServices.IUserMessageService)), Faces = faces, Controls = controls, ProtectedFallbacks = protectedFallbacks, CharacterSpacing = spaced, Failures = failures }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Document font checks: {faces.Count} faces, {controls.Count} controls, {failures.Count} failures"); foreach (var failure in failures) Console.WriteLine(failure);
        return failures.Count == 0 ? 0 : 1;
    }
}
