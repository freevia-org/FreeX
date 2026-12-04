using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;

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
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(P("CELL_BEFORE")); cell.Paragraphs.Add(P("CELL_AFTER"));
            var nested = Table.Create(1, 1); var nestedCell = nested.Rows[0].Cells[0];
            nestedCell.Paragraphs.Clear(); nestedCell.Paragraphs.Add(P("DEEP_NOTE"));
            cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
            Block[] roots = tableOnly ? [table] : [P("ROOT_BEFORE"), table, P("ROOT_AFTER")];
            if (endnote) document.Endnotes[47] = Endnote.FromOrderedBlocks(47, roots);
            else document.Footnotes[47] = Footnote.FromOrderedBlocks(47, roots);
            var owner = NoteStoryOwner.Capture(document, 47, !endnote);
            var paragraphs = TextDocumentStoryTraversal.EnumerateBlockParagraphs(roots,
                TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs).ToArray();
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
        }, CancellationToken.None);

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
