using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Colors;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedNotePublicPdfSaveTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task PublicSaveKeepsOrderedRootAndNestedTableNoteTextExactlyOnce(bool endnote, bool tableOnly) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document();
            document.Blocks.Clear(); document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
            var body = P("BODY_ANCHOR");
            body.Runs.Add(endnote ? Run.EndnoteReference(47) : Run.FootnoteReference(47));
            document.Blocks.Add(body);

            var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
            var outerBorders = Borders("#235F91"); cell.Borders = outerBorders;
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(P("CELL_BEFORE")); cell.Paragraphs.Add(P("CELL_AFTER"));
            var nested = Table.Create(1, 1); var nestedCell = nested.Rows[0].Cells[0];
            var innerBorders = Borders("#602B80"); nestedCell.Borders = innerBorders;
            nestedCell.Paragraphs.Clear(); nestedCell.Paragraphs.Add(P("DEEP_NOTE"));
            cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
            Block[] roots = tableOnly ? [table] : [P("ROOT_BEFORE"), table, P("ROOT_AFTER")];
            if (endnote) document.Endnotes[47] = Endnote.FromOrderedBlocks(47, roots);
            else document.Footnotes[47] = Footnote.FromOrderedBlocks(47, roots);
            var owner = NoteStoryOwner.Capture(document, 47, !endnote);
            var paragraphs = TextDocumentStoryTraversal.EnumerateBlockParagraphs(roots,
                TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs
                | TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray();
            var source = paragraphs.Select(paragraph => new
            {
                Paragraph = paragraph, paragraph.Formatting, paragraph.MarkFormatting,
                Runs = paragraph.Runs.Select(run => new { Run = run, run.Text, run.Formatting }).ToArray(),
            }).ToArray();
            var expected = tableOnly
                ? new[] { "CELL_BEFORE", "DEEP_NOTE", "CELL_AFTER" }
                : new[] { "ROOT_BEFORE", "CELL_BEFORE", "DEEP_NOTE", "CELL_AFTER", "ROOT_AFTER" };

            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            using var fonts = view.AcquireEmbeddedFontExport();
            using var shapedFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var content = view.BuildPdfContentForSave(shapedFonts);
            var plannedText = string.Concat(content.Pages.SelectMany(page => Flatten(page.Ops))
                .OfType<PdfText>().Select(text => text.Text));
            using var output = new MemoryStream();
            var report = FreeWAvaloniaPdfExport.Save(view, output);
            using var pdf = PdfDocument.Open(output.ToArray());
            var savedText = string.Concat(Enumerable.Range(1, pdf.NumberOfPages)
                .SelectMany(page => pdf.GetPage(page).Letters).Select(letter => letter.Value));

            // An export is a read of the canonical graph, including a table-only note whose
            // compatibility Content list contains no root paragraph at all.
            owner.Roots.Should().Equal(roots); document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);
            cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(nested);
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            cell.Borders.Should().BeSameAs(outerBorders); nestedCell.Borders.Should().BeSameAs(innerBorders);
            nestedCell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraphs.Single(p => p.PlainText == "DEEP_NOTE"));
            foreach (var item in source)
            {
                item.Paragraph.Formatting.Should().BeSameAs(item.Formatting);
                item.Paragraph.MarkFormatting.Should().BeSameAs(item.MarkFormatting);
                item.Paragraph.Runs.Should().Equal(item.Runs.Select(run => run.Run));
                foreach (var run in item.Runs)
                {
                    run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting);
                }
            }
            report.Backend.Should().Be(PdfExportBackend.Skia);
            AssertOrderedOnce(plannedText, expected); AssertOrderedOnce(savedText, expected);
            // Text-only flattening is not table rendering: both authored table owners must also
            // leave their distinct border pigments as real non-text ink in the saved PDF.
            var paths = Enumerable.Range(1, pdf.NumberOfPages)
                .SelectMany(page => pdf.GetPage(page).ExperimentalAccess.Paths).ToArray();
            foreach (var color in new[] { new PdfColor(0x23, 0x5F, 0x91), new PdfColor(0x60, 0x2B, 0x80) })
                paths.Should().Contain(path => path.Any() &&
                    (path.IsStroked && Matches(path.StrokeColor, color) || path.IsFilled && Matches(path.FillColor, color)));
        }, CancellationToken.None);

    private static CellBorders Borders(string color)
    {
        var edge = new CellBorderEdge(ColorHex: color, WidthPt: 1);
        return new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge };
    }

    private static bool Matches(IColor? actual, PdfColor expected)
    {
        if (actual is null) return false;
        var (red, green, blue) = actual.ToRGBValues();
        return Math.Round(red * 255) == expected.R && Math.Round(green * 255) == expected.G
            && Math.Round(blue * 255) == expected.B;
    }

    private static Paragraph P(string text)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting()));
        return paragraph;
    }

    private static void AssertOrderedOnce(string text, string[] expected)
    {
        var previous = -1;
        foreach (var token in expected)
        {
            text.Split(token, StringSplitOptions.None).Should().HaveCount(2,
                "every authored note paragraph must reach the normal PDF Save path exactly once");
            var position = text.IndexOf(token, StringComparison.Ordinal);
            position.Should().BeGreaterThan(previous, "the canonical paragraph/table/paragraph order must survive Save");
            previous = position;
        }
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            var children = operation switch
            {
                PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops, _ => null,
            };
            if (children is null) yield return operation;
            else foreach (var child in Flatten(children)) yield return child;
        }
    }
}
