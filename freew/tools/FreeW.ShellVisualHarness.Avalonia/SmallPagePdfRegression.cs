using System.Collections;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

// Physical page-height controls, independent of PDF run grouping and header reservation.
internal static class SmallPagePdfRegression
{
    internal static async Task<int> RunAsync(string output)
    {
        Directory.CreateDirectory(output);
        var failures = new List<string>();
        var results = new List<object>();
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly).Dispatch(() =>
        {
            foreach (var height in new[] { 240d, 299, 300, 301, 792 })
            foreach (var columns in new[] { 1, 2 })
            {
                var id = $"height-{height}-columns-{columns}";
                var document = Document(height, columns);
                var original = document.Blocks.ToArray();
                var view = new DocumentView();
                view.LoadDocument(document);
                var window = new Window { Width = 900, Height = 1100, Content = view };
                try
                {
                    window.Show();
                    view.Measure(new Size(900, 5000));
                    view.Arrange(new Rect(0, 0, 900, 5000));
                    var surface = (DocumentViewSurfacePlan)typeof(DocumentView)
                        .GetField("_surfacePlan", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
                    var placed = ((IEnumerable)typeof(DocumentView)
                        .GetField("_placed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!).Cast<object>();
                    var capacity = (height - 72) * 4 / 3;
                    var linesPerColumn = (int)Math.Floor((height - 72) / 12);
                    var lineBoxes = placed.Where(g => !Value<bool>(g, "Sentinel"))
                        .GroupBy(g => Value<int>(g, "Block")).Select(group =>
                        {
                            var g = group.First();
                            var page = surface.PageIndexFromPageSpaceY(Value<double>(g, "Y"));
                            var bodyTop = Value<double>(g, "Y") - surface.PageTopDip(page) - surface.MarginTopDip;
                            return new { Block = group.Key, Page = page, BodyTopDip = bodyTop,
                                FlowBottomDip = bodyTop + 16, ExpectedPage = group.Key / (linesPerColumn * columns) };
                        }).OrderBy(line => line.Block).ToArray();
                    var badLines = lineBoxes.Where(line => line.Page != line.ExpectedPage
                        || line.BodyTopDip < -0.000001 || line.FlowBottomDip > capacity + 0.000001).ToArray();
                    if (badLines.Length > 0) failures.Add(id + ": body line placement exceeds authored frame or page capacity");
                    var pdf = view.BuildPdfContent();
                    var text = pdf.Pages.SelectMany(p => p.Ops).OfType<PdfText>().ToArray();
                    var expected = original.Cast<Paragraph>().Select(p => p.PlainText).Order(StringComparer.Ordinal);
                    if (!text.Select(t => t.Text).Order(StringComparer.Ordinal).SequenceEqual(expected))
                        failures.Add(id + ": operation model differs from all forty source labels");
                    if (text.Any(t => height - t.Y < 36 || height - t.Y > height - 36))
                        failures.Add(id + ": PDF text baseline exceeds authored body margins");
                    if (!document.Blocks.SequenceEqual(original) || document.Page.HeightPt != height)
                        failures.Add(id + ": layout changed authored source");
                    FreeWAvaloniaPdfExportResult export;
                    using (var stream = File.Create(Path.Combine(output, id + ".pdf")))
                        export = FreeWAvaloniaPdfExport.Save(view, stream);
                    if (export.Backend != PdfExportBackend.Skia)
                        failures.Add(id + ": production export did not use real Skia");
                    var repeat = view.BuildPdfContent();
                    if (!repeat.Pages.SelectMany(p => p.Ops).OfType<PdfText>().SequenceEqual(text))
                        failures.Add(id + ": repeated export changed positions");
                    results.Add(new { Id = id, AuthoredHeightPt = height, Columns = columns, CapacityDip = capacity,
                        ActualCapacityDip = surface.TextAreaHeightDip, SurfaceHeightDip = surface.PageHeightDip,
                        PageCount = pdf.Pages.Count, Backend = export.Backend.ToString(), LineBoxes = lineBoxes,
                        BadLineCount = badLines.Length, PdfText = pdf.Pages.Select((p, index) => new
                        { Page = index + 1, Text = p.Ops.OfType<PdfText>().ToArray() }).ToArray() });
                }
                finally { window.Close(); }
            }
        }, CancellationToken.None);
        File.WriteAllText(Path.Combine(output, "small-page-pdf.json"), JsonSerializer.Serialize(
            new { Passed = failures.Count == 0, Failures = failures, Results = results },
            new JsonSerializerOptions { WriteIndented = true }));
        return failures.Count == 0 ? 0 : 1;
    }

    private static TextDocument Document(double height, int columns)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Arial", FontSizePt = 11 };
        document.Page.HeightPt = height;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 36;
        document.Page.ColumnCount = columns;
        document.Page.ColumnSpacingPt = 36;
        for (var index = 0; index < 40; index++)
            document.Blocks.Add(new Paragraph($"Anchor{index:D3}")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                    SpaceAfterPt = 0, SpaceAfterIsSet = true,
                    LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
                    KeepWithNext = false, KeepLinesTogether = false,
                    WidowControl = false, WidowControlIsSet = true,
                }
            });
        return document;
    }

    private static T Value<T>(object glyph, string name) => (T)glyph.GetType().GetProperty(name)!.GetValue(glyph)!;
}
