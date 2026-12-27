using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using FreeW.App.Host.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Xunit;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using ModelTable = FreeW.Core.Model.Table;
using ModelTableCell = FreeW.Core.Model.TableCell;
using ModelTableRow = FreeW.Core.Model.TableRow;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfTable = System.Windows.Documents.Table;
using WpfRun = System.Windows.Documents.Run;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Host.Tests;

/// <summary>
/// A table nested inside a cell (w:tc/w:tbl) used to be carried on the cell Tag only and never drawn,
/// so layout-table documents lost whole headings. It now renders at its authored position between the
/// cell's paragraphs, in a read-only host, and survives a commit unchanged. Runs on STA.
/// </summary>
public sealed class NestedTableRenderingTests
{
    private static TextDocument DocxRoundTripWithNestedInlineImage(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        MoveSerializedImageIntoNestedCell(stream);
        stream.Position = 0;
        return DocxReader.Read(stream);
    }

    private static void MoveSerializedImageIntoNestedCell(MemoryStream package)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true);
        var entry = archive.GetEntry("word/document.xml")!;
        XDocument document;
        using (var source = entry.Open())
            document = XDocument.Load(source);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = document.Root!.Element(w + "body")!;
        var nestedTable = body.Descendants(w + "tbl").Skip(1).First();
        var targetParagraph = nestedTable.Descendants(w + "p")
            .First(paragraph => string.Concat(paragraph.Descendants(w + "t").Select(text => text.Value)).Contains("before ", StringComparison.Ordinal));
        var sourceParagraph = body.Elements(w + "p").First(paragraph => paragraph.Descendants(w + "drawing").Any());
        var imageRun = sourceParagraph.Elements(w + "r").First(run => run.Descendants(w + "drawing").Any());
        var beforeRun = targetParagraph.Elements(w + "r").First(run =>
            string.Concat(run.Descendants(w + "t").Select(text => text.Value)).Contains("before ", StringComparison.Ordinal));
        beforeRun.AddAfterSelf(new XElement(imageRun));
        sourceParagraph.Remove();

        using var xml = new MemoryStream();
        document.Save(xml);
        entry.Delete();
        var replacement = archive.CreateEntry("word/document.xml", CompressionLevel.Optimal);
        xml.Position = 0;
        using var destination = replacement.Open();
        xml.CopyTo(destination);
    }

    private static TextDocument BuildNestedInlineImageDocument()
    {
        var paragraph = new ModelParagraph();
        paragraph.Runs.Add(new ModelRun("before "));
        paragraph.Runs.Add(new ModelRun(" after"));
        var nestedCell = new ModelTableCell();
        nestedCell.Paragraphs.Add(paragraph);
        var nested = new ModelTable();
        var nestedRow = new ModelTableRow();
        nestedRow.Cells.Add(nestedCell);
        nested.Rows.Add(nestedRow);

        var outerCell = new ModelTableCell();
        outerCell.NestedTables.Add(nested);
        outerCell.NestedTableParagraphOffsets.Add(0);
        var outer = new ModelTable();
        var outerRow = new ModelTableRow();
        outerRow.Cells.Add(outerCell);
        outer.Rows.Add(outerRow);
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(outer);
        var imageSourceParagraph = new ModelParagraph();
        imageSourceParagraph.Runs.Add(ModelRun.FromImage(new InlineImage(OnePixelPng(), 18, 18) { AltText = "test image" }));
        document.Blocks.Add(imageSourceParagraph);
        return document;
    }

    private static byte[] OnePixelPng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static TextDocument BuildDocument()
    {
        var nested = new ModelTable();
        var nestedRow = new ModelTableRow();
        var nestedCell = new ModelTableCell();
        nestedCell.Paragraphs.Add(new ModelParagraph("inner heading"));
        nestedRow.Cells.Add(nestedCell);
        nested.Rows.Add(nestedRow);

        var outer = new ModelTable { DefaultCellMargins = new TableCellMargins(0, 0, 0, 0) };
        var row = new ModelTableRow();
        var cell = new ModelTableCell();
        cell.Paragraphs.Add(new ModelParagraph("before"));
        cell.Paragraphs.Add(new ModelParagraph("after"));
        cell.NestedTables.Add(nested);
        cell.NestedTableParagraphOffsets.Add(1);
        row.Cells.Add(cell);
        outer.Rows.Add(row);

        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(outer);
        doc.Blocks.Add(new ModelParagraph("tail"));
        return doc;
    }

    [StaFact]
    public void NestedTable_RendersBetweenTheCellParagraphsAndSurvivesCommit()
    {
        var view = new DocumentView();
        view.LoadModel(BuildDocument());

        var wpfCell = view.Document.Blocks.OfType<WpfTable>().First().RowGroups[0].Rows[0].Cells[0];
        var blocks = wpfCell.Blocks.ToList();
        Assert.Equal(3, blocks.Count);
        Assert.IsType<WpfParagraph>(blocks[0]);
        var host = Assert.IsType<BlockUIContainer>(blocks[1]);
        Assert.IsType<WpfParagraph>(blocks[2]);
        var editor = Assert.IsType<RichTextBox>(host.Child);
        Assert.True(editor.IsReadOnly);
        var nestedWpf = Assert.IsType<WpfTable>(editor.Document.Blocks.Single());
        var nestedText = new TextRange(nestedWpf.ContentStart, nestedWpf.ContentEnd).Text;
        Assert.Contains("inner heading", nestedText);
        // An authored zero cell margin is not widened to the default 4-DIP inset.
        Assert.Equal(0, wpfCell.Padding.Left);

        view.CommitToModel();
        var committed = view.Model.Blocks.OfType<ModelTable>().First().Rows[0].Cells[0];
        Assert.Equal(new[] { "before", "after" }, committed.Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text))).ToArray());
        Assert.Single(committed.NestedTables);
        Assert.Equal(new[] { 1 }, committed.NestedTableParagraphOffsets.ToArray());
        Assert.Equal("inner heading", string.Concat(committed.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].Runs.Select(r => r.Text)));
    }

    [StaFact]
    public void DocxRoundTrip_NestedCellInlineImage_RendersBetweenAdjacentText()
    {
        var reopened = DocxRoundTripWithNestedInlineImage(BuildNestedInlineImageDocument());
        var modelParagraph = reopened.Blocks.OfType<ModelTable>().Single().Rows[0].Cells[0]
            .NestedTables.Single().Rows[0].Cells[0].Paragraphs.Single();
        Assert.Equal(new[] { "before ", "[image]", " after" },
            modelParagraph.Runs.Select(run => run.Image is null ? run.Text : "[image]").ToArray());

        var view = new DocumentView();
        view.LoadModel(reopened);
        var window = new Window
        {
            Width = 900,
            Height = 700,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = view
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            view.UpdateLayout();

            var outerCell = view.Document.Blocks.OfType<WpfTable>().Single().RowGroups[0].Rows[0].Cells[0];
            var nestedEditor = Assert.IsType<RichTextBox>(outerCell.Blocks.OfType<BlockUIContainer>()
                .Single(block => block.Child is RichTextBox).Child);
            var nestedCell = Assert.IsType<WpfTable>(nestedEditor.Document.Blocks.Single()).RowGroups[0].Rows[0].Cells[0];
            var paragraph = Assert.IsType<WpfParagraph>(nestedCell.Blocks.Single());
            var inlineItems = paragraph.Inlines.ToArray();
            Assert.Equal(3, inlineItems.Length);
            var beforeRun = Assert.IsType<WpfRun>(inlineItems[0]);
            var imageInline = Assert.IsType<InlineUIContainer>(inlineItems[1]);
            var image = Assert.IsType<Image>(imageInline.Child);
            Assert.NotNull(image.Source);
            var afterRun = Assert.IsType<WpfRun>(inlineItems[2]);
            Assert.Contains("before", new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text);
            Assert.Contains("after", new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text);
            Assert.True(image.ActualWidth > 0);
            Assert.True(image.ActualHeight > 0);

            var imageBounds = image.TransformToAncestor(nestedEditor)
                .TransformBounds(new Rect(0, 0, image.ActualWidth, image.ActualHeight));
            var beforeBounds = beforeRun.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            var afterBounds = afterRun.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            imageBounds.Left.Should().BeGreaterThanOrEqualTo(beforeBounds.Right - 1);
            imageBounds.Right.Should().BeLessThanOrEqualTo(afterBounds.Left + 2);
        }
        finally
        {
            window.Close();
        }
    }

    [StaFact]
    public void PathologicallyDeepNesting_LoadsWithoutExhaustingTheStack()
    {
        ModelTable Level(int depth)
        {
            var table = new ModelTable();
            var row = new ModelTableRow();
            var cell = new ModelTableCell();
            cell.Paragraphs.Add(new ModelParagraph("Nested level " + depth));
            if (depth < 40)
            {
                cell.NestedTables.Add(Level(depth + 1));
                cell.NestedTableParagraphOffsets.Add(1);
                cell.Paragraphs.Add(new ModelParagraph());
            }
            row.Cells.Add(cell);
            table.Rows.Add(row);
            return table;
        }

        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(Level(0));
        var view = new DocumentView();
        view.LoadModel(doc);
        view.Measure(new System.Windows.Size(800, 1000));

        view.CommitToModel();
        var depth = 0;
        for (var cell = view.Model.Blocks.OfType<ModelTable>().First().Rows[0].Cells[0];
             cell.NestedTables.Count > 0;
             cell = cell.NestedTables[0].Rows[0].Cells[0])
        {
            depth++;
        }
        Assert.Equal(40, depth);
    }
}
