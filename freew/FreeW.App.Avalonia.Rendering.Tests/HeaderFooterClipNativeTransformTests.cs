using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterClipNativeTransformTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly Color BodyInk = Color.Parse("#602B80");
    private static readonly Color FirstInk = Color.Parse("#B02020");
    private static readonly Color SecondInk = Color.Parse("#2040B0");
    private static readonly Color AfterInk = Color.Parse("#147A3D");
    private static readonly Color NoteInk = Color.Parse("#B05A18");

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    public Task ClippedTableAndFollowingStoryTextStayInTheirNativeLogicalBounds(bool footer, int scale) => Session.Dispatch(() =>
    {
        var fixture = Create(footer);
        var originalFont = DocumentEmbeddedFontTests.FontBytes(fixture.Document, false).ToArray();
        var expectedFontHash = DocumentEmbeddedFontTests.Hash(originalFont);
        var paragraphs = fixture.Paragraphs.ToArray();
        var runs = paragraphs.SelectMany(paragraph => paragraph.Runs).ToArray();
        var textBefore = runs.Select(run => run.Text).ToArray();
        var formats = runs.Select(run => run.Formatting).ToArray();
        var rootBlocks = fixture.Story.OrderedBlocks!.ToArray();
        var paragraphFormats = paragraphs.Select(paragraph => paragraph.Formatting).ToArray();
        var cells = fixture.Table.Rows[0].Cells.ToArray();
        var borders = cells.Select(cell => cell.Borders).ToArray();
        var tableFormatting = fixture.Table.Formatting;
        var widths = fixture.Table.ColumnWidthsPt.ToArray();
        using var view = BodyTableGlyphPdfSaveTests.Layout(fixture.Document);
        view.PageCount.Should().Be(1, "the fixture must not confuse page changes with a drawing-state regression");
        var geometryProblems = new List<string>();
        var before = Capture(view, fixture.Targets, geometryProblems);
        var controlPng = NativePixels(view, 1);
        var between = Capture(view, fixture.Targets, geometryProblems);
        var scaledPng = NativePixels(view, scale);
        var after = Capture(view, fixture.Targets, geometryProblems);
        using var control = SKBitmap.Decode(controlPng);
        using var scaled = SKBitmap.Decode(scaledPng);
        var controlInk = InspectPixels(control, 1, before, fixture.Targets);
        var scaledInk = InspectPixels(scaled, scale, before, fixture.Targets);
        var name = (footer ? "footer" : "header") + "-" + scale + "x";
        Evidence(name, controlPng, scaledPng, new
        {
            footer, scale, expectedFontHash, before, between, after, geometryProblems, controlInk, scaledInk,
            qualification = "The SAME view/model/layout is rendered at1x and HiDPI. Expected ROIs come only from public native glyph ink/clip geometry, never PDF coordinates or assumed font metrics. Body draws before HF; second cell and trailing story paragraph draw after a table-item clip. Full-frame paired-color differences are attributed to a target against independently owned native glyph references; unchanged note/ruler LCD pixels are not classified as target paint.",
        });

        // The layout/control relationship is proved before inspecting HiDPI placement.
        geometryProblems.Should().BeEmpty("this fixture uses only opaque translation/rectangular clipping");
        AssertSameGeometry(before, between);
        AssertSameGeometry(before, after);
        foreach (var target in fixture.Targets)
        {
            var commands = before.Where(item => item.Ink == target.Key).ToArray();
            commands.Should().NotBeEmpty();
            string.Concat(commands.Select(item => item.Text)).Should().Contain(target.Value);
            commands.Should().OnlyContain(item => item.FontSHA256 == expectedFontHash,
                "all fixture tags must actually use the document-embedded Carlito face");
        }
        foreach (var ink in new[] { FirstInk, SecondInk })
            before.Where(item => item.Ink == ink).Should().OnlyContain(item => item.Clips.Length > 0
                && item.Clips.All(clip => clip.Contains(item.InkBounds)),
                "these are real clipped HF-table glyphs whose intended ink fits the owning cell");
        foreach (var target in fixture.Targets)
        {
            var paired = Create(footer, target.Key);
            var pairedRuns = paired.Paragraphs.SelectMany(paragraph => paragraph.Runs).ToArray();
            var pairedText = pairedRuns.Select(run => run.Text).ToArray();
            var pairedFormatting = pairedRuns.Select(run => run.Formatting).ToArray();
            using var pairedView = BodyTableGlyphPdfSaveTests.Layout(paired.Document);
            var directory = Environment.GetEnvironmentVariable("FREEX_HF_CLIP_NATIVE_EVIDENCE");
            // Healthy 1x attribution is required before interpreting the HiDPI result.
            NativeGlyphPaintAttribution.AssertPlacement(view, pairedView, controlPng, originalFont,
                target.Key, 1, name + "-" + target.Value + "-1x", directory);
            NativeGlyphPaintAttribution.AssertPlacement(view, pairedView, scaledPng, originalFont,
                target.Key, scale, name + "-" + target.Value + "-native", directory);
            paired.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().Equal(pairedRuns);
            pairedRuns.Select(run => run.Text).Should().Equal(pairedText);
            for (var index = 0; index < pairedRuns.Length; index++)
                pairedRuns[index].Formatting.Should().BeSameAs(pairedFormatting[index]);
        }

        fixture.Story.OrderedBlocks.Should().Equal(rootBlocks);
        fixture.Story.OrderedBlocks![0].Should().BeSameAs(fixture.Table);
        fixture.Story.OrderedBlocks[1].Should().BeSameAs(fixture.After);
        fixture.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(fixture.Body);
        fixture.Document.Footnotes[1].Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Note);
        paragraphs.SelectMany(paragraph => paragraph.Runs).Should().Equal(runs);
        runs.Select(run => run.Text).Should().Equal(textBefore);
        for (var index = 0; index < runs.Length; index++) runs[index].Formatting.Should().BeSameAs(formats[index]);
        for (var index = 0; index < paragraphs.Length; index++) paragraphs[index].Formatting.Should().BeSameAs(paragraphFormats[index]);
        fixture.Table.Formatting.Should().BeSameAs(tableFormatting);
        fixture.Table.ColumnWidthsPt.Should().Equal(widths);
        fixture.Table.Rows.Should().ContainSingle();
        fixture.Table.Rows[0].Cells.Should().Equal(cells);
        for (var index = 0; index < cells.Length; index++) cells[index].Borders.Should().BeSameAs(borders[index]);
        DocumentEmbeddedFontTests.FontBytes(fixture.Document, false).Should().Equal(originalFont);
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, HeaderFooter Story, Table Table,
        Paragraph Body, Paragraph After, Paragraph Note, Paragraph[] Paragraphs, Dictionary<Color, string> Targets);

    private static Fixture Create(bool footer, Color? recolor = null)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 96;
        document.Page.HeaderDistancePt = document.Page.FooterDistancePt = 24;
        var body = Text("BODY_NATIVE", BodyInk, recolor);
        body.Runs.Add(Run.FootnoteReference(1, Formatting(BodyInk, recolor)));
        document.Blocks.Add(body);
        var note = new Footnote(1, "NOTE_NATIVE");
        var noteParagraph = note.Content.Single();
        noteParagraph.Runs.Clear(); noteParagraph.Runs.Add(new Run("NOTE_NATIVE", Formatting(NoteInk, recolor)));
        noteParagraph.Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 };
        document.Footnotes.Add(1, note);
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 260;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([130, 130]);
        table.DefaultCellMargins = new(4, 4, 4, 4);
        table.Rows[0].HeightPt = 30; table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        var first = table.Rows[0].Cells[0].Paragraphs.Single();
        var second = table.Rows[0].Cells[1].Paragraphs.Single();
        first.Runs.Clear(); first.Runs.Add(new Run("FIRST_CELL", Formatting(FirstInk, recolor)));
        second.Runs.Clear(); second.Runs.Add(new Run("SECOND_CELL", Formatting(SecondInk, recolor)));
        foreach (var paragraph in new[] { first, second })
            paragraph.Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 };
        var following = Text("AFTER_HF", AfterInk, recolor);
        var story = HeaderFooter.FromOrderedBlocks([table, following]);
        if (footer) document.Footer = story; else document.Header = story;
        return new(document, story, table, body, following, noteParagraph,
            [body, first, second, following, noteParagraph], new()
            { [BodyInk] = "BODY_NATIVE", [FirstInk] = "FIRST_CELL", [SecondInk] = "SECOND_CELL",
                [AfterInk] = "AFTER_HF" });
    }

    private static Paragraph Text(string text, Color ink, Color? recolor = null)
    {
        var paragraph = new Paragraph
        { Formatting = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 0 } };
        paragraph.Runs.Add(new Run(text, Formatting(ink, recolor))); return paragraph;
    }
    private static RunFormatting Formatting(Color ink, Color? recolor = null) => DocumentEmbeddedFontTests.Formatting() with
    { ColorHex = Hex(recolor == ink ? NativeGlyphPaintAttribution.Alternate(ink) : ink) };
    private static string Hex(Color ink) => $"#{ink.R:X2}{ink.G:X2}{ink.B:X2}";

    private sealed record FrozenRun(string Text, Color Ink, string FontSHA256, Rect InkBounds, GlyphInfo[] Glyphs);
    private sealed record GlyphCommand(string Text, Color Ink, string FontSHA256, Rect InkBounds, GlyphInfo[] Glyphs, Rect[] Clips);

    private static GlyphCommand[] Capture(DocumentView view, Dictionary<Color, string> targets, List<string> problems)
    {
        var copied = new Dictionary<GlyphRunDrawing, FrozenRun>(ReferenceEqualityComparer.Instance);
        var fontHashes = new Dictionary<GlyphTypeface, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        // Observe transient public runs while valid; retain only strings, scalar geometry and glyph copies.
        // A physical GlyphTypeface is streamed/hashed at most ONCE per Capture, never once per glyph.
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush || !targets.ContainsKey(brush.Color)) return;
            if (!fontHashes.TryGetValue(glyph.GlyphTypeface, out var fontHash))
                fontHashes.Add(glyph.GlyphTypeface, fontHash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface));
            copied[node] = new(glyph.Characters.Span.ToString(), brush.Color, fontHash, glyph.InkBounds, glyph.GlyphInfos.ToArray());
        }))
        {
            using var context = drawing.Open(); view.Render(context);
        }
        var output = new List<GlyphCommand>(); Visit(drawing, Matrix.Identity, []); return output.ToArray();
        void Visit(DrawingGroup group, Matrix parent, Rect[] ancestorClips)
        {
            if (group.Opacity != 1 || group.OpacityMask is not null) problems.Add("Unexpected drawing opacity/mask.");
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            if (transform.M11 != 1 || transform.M22 != 1 || transform.M12 != 0 || transform.M21 != 0)
                problems.Add("Unexpected nontranslation logical geometry.");
            var clips = group.ClipGeometry is { } clip
                ? ancestorClips.Append(clip.Bounds.TransformToAABB(transform)).ToArray() : ancestorClips;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested) Visit(nested, transform, clips);
                else if (child is GlyphRunDrawing glyph && copied.TryGetValue(glyph, out var item))
                    output.Add(new(item.Text, item.Ink, item.FontSHA256,
                        item.InkBounds.TransformToAABB(transform), item.Glyphs, clips));
        }
    }

    private static void AssertSameGeometry(GlyphCommand[] expected, GlyphCommand[] actual)
    {
        actual.Should().HaveCount(expected.Length);
        foreach (var (first, next) in expected.Zip(actual))
        {
            next.Text.Should().Be(first.Text); next.Ink.Should().Be(first.Ink);
            next.FontSHA256.Should().Be(first.FontSHA256); next.InkBounds.Should().Be(first.InkBounds);
            next.Glyphs.Should().Equal(first.Glyphs); next.Clips.Should().Equal(first.Clips);
        }
    }

    private sealed record PixelObservation(string Text, Color Ink, int Pixels, int OutsideIntendedInk, Rect? PixelBounds);

    private static PixelObservation[] InspectPixels(SKBitmap image, int scale, GlyphCommand[] geometry, Dictionary<Color, string> targets)
    {
        var counts = targets.Keys.ToDictionary(ink => ink, _ => 0);
        var outside = targets.Keys.ToDictionary(ink => ink, _ => 0);
        var bounds = targets.Keys.ToDictionary(ink => ink, _ => (Rect?)null);
        var rois = targets.Keys.ToDictionary(ink => ink,
            ink => geometry.Where(command => command.Ink == ink).Select(command => command.InkBounds.Inflate(1.5 / scale)).ToArray());
        var pixels = image.Pixels;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var pixel = pixels[y * image.Width + x];
                if (Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue)) - Math.Min(pixel.Red, Math.Min(pixel.Green, pixel.Blue)) < 20) continue;
                Color? selected = null; var bestError = double.PositiveInfinity;
                foreach (var ink in targets.Keys)
                {
                    var dr = 255d - ink.R; var dg = 255d - ink.G; var db = 255d - ink.B;
                    var pr = 255d - pixel.Red; var pg = 255d - pixel.Green; var pb = 255d - pixel.Blue;
                    var alpha = (pr * dr + pg * dg + pb * db) / (dr * dr + dg * dg + db * db);
                    if (alpha < 0.35 || alpha > 1.05) continue;
                    var error = Math.Max(Math.Abs(pr - alpha * dr), Math.Max(Math.Abs(pg - alpha * dg), Math.Abs(pb - alpha * db)));
                    if (error <= 10 && error < bestError) { selected = ink; bestError = error; }
                }
                if (selected is not { } color) continue;
                counts[color]++;
                var point = new Point((x + 0.5) / scale, (y + 0.5) / scale);
                if (!rois[color].Any(roi => roi.Contains(point))) outside[color]++;
                var pixelRect = new Rect(x, y, 1, 1);
                bounds[color] = bounds[color] is { } previous ? previous.Union(pixelRect) : pixelRect;
            }
        return targets.Select(target => new PixelObservation(target.Value, target.Key, counts[target.Key], outside[target.Key], bounds[target.Key])).ToArray();
    }

    private static byte[] NativePixels(DocumentView view, int scale)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816 * scale, 1200 * scale), new Vector(96 * scale, 96 * scale));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var bytes = new MemoryStream(); bitmap.Save(bytes); return bytes.ToArray();
    }

    private static void Evidence(string name, byte[] control, byte[] scaled, object observation)
    {
        if (Environment.GetEnvironmentVariable("FREEX_HF_CLIP_NATIVE_EVIDENCE") is not { Length: > 0 } directory) return;
        File.WriteAllBytes(Path.Combine(directory, name + "-1x.png"), control);
        File.WriteAllBytes(Path.Combine(directory, name + "-native.png"), scaled);
        File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(observation,
            new JsonSerializerOptions { WriteIndented = true }));
    }
}
