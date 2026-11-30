using System.Collections;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

internal static class PdfRunPositionRegression
{
    internal static async Task<int> RunAsync(string output)
    {
        Directory.CreateDirectory(output);
        var results = new List<object>();
        var failures = new List<string>();
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly);
        await session.Dispatch(() =>
        {
            foreach (var tableCase in new[] { false, true })
            {
                var id = tableCase ? "table-cells" : "body-columns";
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.DefaultRun = document.DefaultRun with { FontFamily = "Arial", FontSizePt = 11 };
                if (tableCase)
                {
                    var table = Table.Create(1, 2);
                    table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("Left"));
                    table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("Right"));
                    document.Blocks.Add(table);
                }
                else
                {
                    document.Page.HeightPt = 360;
                    document.Page.MarginTopPt = document.Page.MarginBottomPt = 36;
                    document.Page.ColumnCount = 2;
                    document.Page.ColumnSpacingPt = 36;
                    for (var index = 0; index < 40; index++)
                        document.Blocks.Add(new Paragraph($"Anchor{index:D3}")
                        {
                            Formatting = ParagraphFormatting.Default with
                            {
                                SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                                SpaceAfterPt = 0, SpaceAfterIsSet = true,
                                LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
                            }
                        });
                }

                var view = new DocumentView();
                view.LoadDocument(document);
                var window = new Window { Width = 900, Height = 1000, Content = view };
                try
                {
                    window.Show();
                    view.Measure(new Size(900, 1000));
                    view.Arrange(new Rect(0, 0, 900, 1000));
                    var native = Glyphs(view);
                    var left = native.First(g => tableCase ? g.Ch == 'L' : g.Block == 0);
                    var right = native.First(g => (tableCase ? g.Ch == 'R' : g.Block != 0)
                        && g.X > left.X + 100 && Math.Abs(g.Y - left.Y) < 0.001);
                    var expected = new[]
                    {
                        (Text: tableCase ? "Left" : ((Paragraph)document.Blocks[left.Block]).PlainText, Glyph: left),
                        (Text: tableCase ? "Right" : ((Paragraph)document.Blocks[right.Block]).PlainText, Glyph: right),
                    };
                    var pdf = view.BuildPdfContent();
                    var allText = pdf.Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
                    var expectedText = tableCase ? new[] { "Left", "Right" }
                        : document.Blocks.Cast<Paragraph>().Select(p => p.PlainText).ToArray();
                    if (!allText.Select(t => t.Text).Order(StringComparer.Ordinal).SequenceEqual(expectedText.Order(StringComparer.Ordinal)))
                        failures.Add(id + ": PDF operation text differs from complete source text");
                    var firstPage = pdf.Pages[0].Ops.OfType<PdfText>().ToArray();
                    var positions = new List<object>();
                    foreach (var item in expected)
                    {
                        var matches = firstPage.Where(t => t.Text == item.Text).ToArray();
                        var expectedX = document.Page.MarginLeftPt + (item.Glyph.X - left.X) * 3 / 4;
                        // The table's default border/padding can move its first glyph slightly.
                        // Compare both live/PDF separations independently of that shared origin.
                        var pdfOrigin = firstPage.FirstOrDefault(t => t.Text == expected[0].Text)?.X;
                        var expectedSeparation = (item.Glyph.X - left.X) * 3 / 4;
                        var okay = matches.Length == 1 && pdfOrigin is { } origin
                            && Math.Abs((matches[0].X - origin) - expectedSeparation) < 0.001;
                        if (!okay) failures.Add(id + ": displaced region " + item.Text);
                        if (!tableCase && matches.Length == 1 && Math.Abs(matches[0].X - expectedX) > 0.001)
                            failures.Add(id + ": incorrect authored column origin " + item.Text);
                        positions.Add(new { item.Text, NativeX = item.Glyph.X, NativeY = item.Glyph.Y,
                            ExpectedSeparationPt = expectedSeparation, PdfX = matches.Select(t => t.X).ToArray(), Passed = okay });
                    }

                    using var stream = new MemoryStream();
                    var saved = FreeWAvaloniaPdfExport.Save(view, stream);
                    if (saved.Backend != PdfExportBackend.Skia || saved.ImageDiagnostics.Count != 0)
                        failures.Add(id + ": expected Skia production export without image warnings");
                    File.WriteAllBytes(Path.Combine(output, id + ".pdf"), stream.ToArray());
                    using var bitmap = new RenderTargetBitmap(new PixelSize(900, 1000));
                    bitmap.Render(view);
                    bitmap.Save(Path.Combine(output, id + ".png"));
                    results.Add(new { Id = id, PageCount = saved.PageCount, Backend = saved.Backend.ToString(), Positions = positions,
                        PdfText = pdf.Pages.Select((page, index) => new { Page = index, Text = page.Ops.OfType<PdfText>().ToArray() }).ToArray() });
                }
                finally { window.Close(); }
            }
        }, CancellationToken.None);
        File.WriteAllText(Path.Combine(output, "pdf-run-positions.json"), JsonSerializer.Serialize(
            new { Passed = failures.Count == 0, Failures = failures, Results = results }, new JsonSerializerOptions { WriteIndented = true }));
        return failures.Count == 0 ? 0 : 1;
    }

    internal static List<Glyph> Glyphs(DocumentView view)
    {
        var placed = (IEnumerable)typeof(DocumentView).GetField("_placed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
        return placed.Cast<object>().Where(g => !Value<bool>(g, "Sentinel"))
            .Select(g => new Glyph(Value<int>(g, "Block"), Value<char>(g, "Ch"), Value<double>(g, "X"), Value<double>(g, "Y"))).ToList();
    }

    private static T Value<T>(object glyph, string name) => (T)glyph.GetType().GetProperty(name)!.GetValue(glyph)!;
    internal sealed record Glyph(int Block, char Ch, double X, double Y);
}
