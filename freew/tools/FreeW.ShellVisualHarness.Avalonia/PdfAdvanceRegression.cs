using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

// Export the real writer's bytes and independent live glyph positions. The external PDF check
// compares decoded PDF character origins, rather than treating a PdfText string as spacing proof.
internal static class PdfAdvanceRegression
{
    internal static async Task<int> RunAsync(string output)
    {
        Directory.CreateDirectory(output);
        var results = new List<object>();
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellCaptureApp).Assembly);
        await session.Dispatch(() =>
        {
            foreach (var item in new[]
            {
                (Id: "normal", Text: "AB C", Spacing: 0d),
                (Id: "expanded", Text: "AB C", Spacing: 1.5),
                (Id: "condensed", Text: "AB C", Spacing: -1.5),
                (Id: "tab-stop", Text: "A\tB", Spacing: 0d),
            })
            {
                var document = TextDocument.CreateEmpty();
                document.Blocks.Clear();
                document.DefaultRun = document.DefaultRun with
                {
                    FontFamily = "Arial", FontSizePt = 11, CharacterSpacingPt = item.Spacing,
                };
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run(item.Text, document.DefaultRun));
                document.Blocks.Add(paragraph);
                var view = new DocumentView();
                view.LoadDocument(document);
                var window = new Window { Width = 900, Height = 1000, Content = view };
                try
                {
                    window.Show();
                    view.Measure(new Size(900, 1000));
                    view.Arrange(new Rect(0, 0, 900, 1000));
                    var glyphs = PdfRunPositionRegression.Glyphs(view);
                    var first = glyphs.First(g => char.IsLetter(g.Ch));
                    var expected = glyphs.Where(g => char.IsLetter(g.Ch)).Select(g => new
                    {
                        Character = g.Ch.ToString(),
                        X = document.Page.MarginLeftPt + (g.X - first.X) * 3 / 4,
                    }).ToArray();
                    using var stream = new MemoryStream();
                    var saved = FreeWAvaloniaPdfExport.Save(view, stream);
                    if (saved.Backend != PdfExportBackend.Skia || saved.ImageDiagnostics.Count != 0)
                        throw new InvalidOperationException("Expected Skia production export without image warnings.");
                    File.WriteAllBytes(Path.Combine(output, item.Id + ".pdf"), stream.ToArray());
                    results.Add(new { item.Id, item.Text, item.Spacing, Expected = expected,
                        PdfPageCount = saved.PageCount, Backend = saved.Backend.ToString() });
                }
                finally { window.Close(); }
            }
        }, CancellationToken.None);
        File.WriteAllText(Path.Combine(output, "pdf-advances.json"), JsonSerializer.Serialize(
            new { Results = results }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
