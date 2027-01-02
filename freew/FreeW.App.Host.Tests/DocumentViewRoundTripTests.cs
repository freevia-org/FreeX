using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.DocumentView.MathLayout;
using Xunit;

namespace FreeW.App.Host.Tests;

/// <summary>
/// Model↔view round-trip coverage for <see cref="DocumentView"/>: load a model into the WPF surface
/// (<see cref="DocumentView.LoadModel"/> → Render), then <see cref="DocumentView.CommitToModel"/> and
/// assert the recovered <see cref="TextDocument"/> preserves content + formatting. These run on an STA
/// thread (<c>[StaFact]</c>, via Xunit.StaFact) because the RichTextBox/FlowDocument need STA + a
/// Dispatcher.
/// </summary>
public sealed class DocumentViewRoundTripTests
{
    [StaFact]
    public void ParagraphSpacingEdits_ReplaceAutomaticSpacingAndMarkBothAxesExplicit()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Text")
        {
            Formatting = ParagraphFormatting.Default with
            {
                BeforeAutoSpacing = true, AfterAutoSpacing = true,
                SpaceBeforeIsSet = true, SpaceAfterIsSet = true
            }
        });
        var view = new DocumentView();
        view.LoadModel(document);
        view.Selection.Select(view.Document.ContentStart, view.Document.ContentEnd);
        view.FormatSelectedParagraphSpaceBefore(0);
        view.FormatSelectedParagraphSpaceAfter(0);
        var formatting = ((Paragraph)view.Model.Blocks[0]).Formatting;
        Assert.True(formatting.SpaceBeforeIsSet);
        Assert.True(formatting.SpaceAfterIsSet);
        Assert.False(formatting.BeforeAutoSpacing);
        Assert.False(formatting.AfterAutoSpacing);
        Assert.Equal(0, formatting.SpaceBeforePt);
        Assert.Equal(0, formatting.SpaceAfterPt);
    }

    // Load the model into a fresh DocumentView, commit straight back, and return the recovered model.
    private static TextDocument RoundTrip(TextDocument document)
    {
        var view = new DocumentView();
        view.LoadModel(document);
        view.CommitToModel();
        return view.Model;
    }

    private static Run FirstRun(TextDocument document, int blockIndex = 0) =>
        ((Paragraph)document.Blocks[blockIndex]).Runs[0];

    [StaFact]
    public void BookmarkBoundaries_MoveWithInlineEditsBeforeCommit()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var first = new Paragraph();
        first.Runs.Add(new Run("A"));
        first.Runs.Add(new Run("B"));
        first.BookmarkNames.Add("Across");
        first.BookmarkBoundaries.Add(new BookmarkBoundary("7", BookmarkBoundaryKind.Start, 1, "Across"));
        var second = new Paragraph();
        second.Runs.Add(new Run("C"));
        second.Runs.Add(new Run("D"));
        second.BookmarkBoundaries.Add(new BookmarkBoundary("7", BookmarkBoundaryKind.End, 1));
        document.Blocks.Add(first);
        document.Blocks.Add(second);

        var view = new DocumentView();
        view.LoadModel(document);
        var renderedFirst = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().First();
        renderedFirst.Inlines.InsertBefore(renderedFirst.Inlines.FirstInline, new System.Windows.Documents.Run("X"));
        view.CommitToModel();
        var recovered = view.Model;
        var paragraphs = recovered.Paragraphs.ToList();

        paragraphs[0].BookmarkBoundaries.Should().Equal(
            new BookmarkBoundary("7", BookmarkBoundaryKind.Start, 2, "Across"));
        paragraphs[1].BookmarkBoundaries.Should().Equal(
            new BookmarkBoundary("7", BookmarkBoundaryKind.End, 1));
    }

    [StaFact]
    public void Table_MultiRowRepeatHeader_SurvivesViewRoundTrip()
    {
        // The WPF FlowDocument editing surface has no native concept of a per-row repeat-header flag,
        // so TableRow.IsRepeatingHeader is stashed on WpfTableRowTag (BuildTable) and must be recovered
        // by CommitToModel. Without that, any edit-triggered view->model round-trip (typing anywhere in
        // the document forces one) would silently collapse a multi-row repeating header down to just
        // row 0 — the exact same data loss as the docx read/write bug, but on every edit instead of only
        // on open+save.
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Table.Create(3, 1);
        table.Rows[0].Cells[0] = new FreeW.Core.Model.TableCell("Title");
        table.Rows[0].IsRepeatingHeader = true;
        table.Rows[1].Cells[0] = new FreeW.Core.Model.TableCell("Columns");
        table.Rows[1].IsRepeatingHeader = true;
        table.Rows[2].Cells[0] = new FreeW.Core.Model.TableCell("Body");
        document.Blocks.Add(table);

        var recovered = RoundTrip(document).Blocks.OfType<Table>().Single();

        recovered.Rows[0].IsRepeatingHeader.Should().BeTrue();
        recovered.Rows[1].IsRepeatingHeader.Should().BeTrue();
        recovered.Rows[2].IsRepeatingHeader.Should().BeFalse();
    }

    [StaFact]
    public void ContextualSpacing_SuppressesSharedMarginForAdjacentSameStyleParagraphs()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["Body"] = new DocumentStyle
        {
            Id = "Body",
            Name = "Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = true
            }
        };
        document.Blocks.Add(new Paragraph("first") { StyleId = "Body" });
        document.Blocks.Add(new Paragraph("second") { StyleId = "Body" });

        var view = new DocumentView();
        view.LoadModel(document);
        var paragraphs = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Margin.Bottom.Should().Be(0);
        paragraphs[1].Margin.Top.Should().Be(0);
    }

    [StaFact]
    public void ContextualSpacing_ExplicitOffKeepsAdjacentSameStyleMargins()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["Body"] = new DocumentStyle
        {
            Id = "Body",
            Name = "Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = false
            }
        };
        document.Blocks.Add(new Paragraph("first") { StyleId = "Body" });
        document.Blocks.Add(new Paragraph("second") { StyleId = "Body" });

        var view = new DocumentView();
        view.LoadModel(document);
        var paragraphs = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToList();

        paragraphs[0].Margin.Bottom.Should().BeApproximately(10 * 96.0 / 72.0, 0.001);
        paragraphs[1].Margin.Top.Should().BeApproximately(6 * 96.0 / 72.0, 0.001);
    }

    [StaFact]
    public void ContextualSpacing_SuppressesSharedMarginForAdjacentSameStyleListItems()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["ListBody"] = new DocumentStyle
        {
            Id = "ListBody",
            Name = "List Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = true
            }
        };
        document.Blocks.Add(new Paragraph("first")
        {
            StyleId = "ListBody",
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Bullet }
        });
        document.Blocks.Add(new Paragraph("second")
        {
            StyleId = "ListBody",
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Bullet }
        });

        var view = new DocumentView();
        view.LoadModel(document);
        var list = view.Document.Blocks.OfType<System.Windows.Documents.List>().Single();
        var paragraphs = list.ListItems
            .SelectMany(item => item.Blocks.OfType<System.Windows.Documents.Paragraph>())
            .ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Margin.Bottom.Should().Be(0);
        paragraphs[1].Margin.Top.Should().Be(0);
    }

    [StaFact]
    public void ContextualSpacing_SuppressesSharedMarginForAdjacentSameStyleTableCellParagraphs()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["CellBody"] = new DocumentStyle
        {
            Id = "CellBody",
            Name = "Cell Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = true
            }
        };
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("first") { StyleId = "CellBody" });
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("second") { StyleId = "CellBody" });
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        var cell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var paragraphs = RenderedCellParagraphs(cell).ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Margin.Bottom.Should().Be(0);
        paragraphs[1].Margin.Top.Should().Be(0);
    }

    [StaFact]
    public void ContextualSpacing_TableCellExplicitOffKeepsAdjacentSameStyleMargins()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["CellBody"] = new DocumentStyle
        {
            Id = "CellBody",
            Name = "Cell Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = false
            }
        };
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("first") { StyleId = "CellBody" });
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("second") { StyleId = "CellBody" });
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        var cell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var paragraphs = RenderedCellParagraphs(cell).ToList();

        paragraphs[0].Margin.Bottom.Should().BeApproximately(10 * 96.0 / 72.0, 0.001);
        paragraphs[1].Margin.Top.Should().BeApproximately(6 * 96.0 / 72.0, 0.001);
    }

    [StaFact]
    public void ContextualSpacing_SuppressesSharedMarginInsideTableCellHeightHost()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["CellBody"] = new DocumentStyle
        {
            Id = "CellBody",
            Name = "Cell Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = true
            }
        };
        var table = Table.Create(1, 1);
        table.Rows[0].HeightPt = 60;
        table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("first") { StyleId = "CellBody" });
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("second") { StyleId = "CellBody" });
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        var cell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var paragraphs = RenderedCellParagraphs(cell).ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Margin.Bottom.Should().Be(0);
        paragraphs[1].Margin.Top.Should().Be(0);
    }

    [StaFact]
    public void ContextualSpacing_SuppressesSharedMarginInsideOrdinaryRotatedTableCell()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["CellBody"] = new DocumentStyle
        {
            Id = "CellBody",
            Name = "Cell Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = true
            }
        };
        var table = Table.Create(1, 1);
        var sourceCell = table.Rows[0].Cells[0];
        sourceCell.TextDirection = CellTextDirection.Rotate90;
        sourceCell.Paragraphs.Clear();
        sourceCell.Paragraphs.Add(new Paragraph("first") { StyleId = "CellBody" });
        sourceCell.Paragraphs.Add(new Paragraph("second") { StyleId = "CellBody" });
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        var cell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var contentHost = cell.Blocks.OfType<BlockUIContainer>().Single().Child;
        contentHost.Should().NotBeNull();
        var rotatedStack = contentHost.Should().BeOfType<System.Windows.Controls.StackPanel>().Subject;
        var paragraphs = rotatedStack.Children
            .OfType<System.Windows.Controls.RichTextBox>()
            .SelectMany(textBox => textBox.Document.Blocks.OfType<System.Windows.Documents.Paragraph>())
            .ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Inlines.OfType<System.Windows.Documents.Run>()
            .Select(run => run.Text).Should().ContainSingle().Which.Should().Be("first");
        paragraphs[1].Inlines.OfType<System.Windows.Documents.Run>()
            .Select(run => run.Text).Should().ContainSingle().Which.Should().Be("second");
        paragraphs[0].Margin.Bottom.Should().Be(0);
        paragraphs[1].Margin.Top.Should().Be(0);
    }

    [StaFact]
    public void ContextualSpacing_SuppressesSharedMarginInsideConstrainedRotatedTableCell()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["CellBody"] = new DocumentStyle
        {
            Id = "CellBody",
            Name = "Cell Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = true
            }
        };
        var table = Table.Create(1, 1);
        table.Rows[0].HeightPt = 60;
        var sourceCell = table.Rows[0].Cells[0];
        sourceCell.TextDirection = CellTextDirection.Rotate90;
        sourceCell.Paragraphs.Clear();
        sourceCell.Paragraphs.Add(new Paragraph("first") { StyleId = "CellBody" });
        sourceCell.Paragraphs.Add(new Paragraph("second") { StyleId = "CellBody" });
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        var cell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var contentHost = cell.Blocks.OfType<BlockUIContainer>().Single().Child;
        contentHost.Should().NotBeNull();
        var paragraphs = LogicalDescendants<TextBlock>(contentHost!).ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Margin.Bottom.Should().Be(0);
        paragraphs[1].Margin.Top.Should().Be(0);
    }

    [StaFact]
    public void ContextualSpacing_ExplicitOffKeepsMarginsInsideConstrainedRotatedTableCell()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["CellBody"] = new DocumentStyle
        {
            Id = "CellBody",
            Name = "Cell Body",
            Paragraph = ParagraphFormatting.Default with
            {
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                SpaceBeforeIsSet = true,
                SpaceAfterIsSet = true,
                ContextualSpacing = false
            }
        };
        var table = Table.Create(1, 1);
        table.Rows[0].HeightPt = 60;
        var sourceCell = table.Rows[0].Cells[0];
        sourceCell.TextDirection = CellTextDirection.Rotate90;
        sourceCell.Paragraphs.Clear();
        sourceCell.Paragraphs.Add(new Paragraph("first") { StyleId = "CellBody" });
        sourceCell.Paragraphs.Add(new Paragraph("second") { StyleId = "CellBody" });
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        var cell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var contentHost = cell.Blocks.OfType<BlockUIContainer>().Single().Child;
        contentHost.Should().NotBeNull();
        var paragraphs = LogicalDescendants<TextBlock>(contentHost!).ToList();

        paragraphs.Should().HaveCount(2);
        paragraphs[0].Margin.Bottom.Should().BeApproximately(10 * 96.0 / 72.0, 0.001);
        paragraphs[1].Margin.Top.Should().BeApproximately(6 * 96.0 / 72.0, 0.001);
    }

    [StaFact]
    public void Table_ExplicitBorderPayload_SurvivesViewRoundTrip()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Table.Create(1, 1);
        table.Borders = new TableBorders
        {
            Top = new TableBorderEdge(BorderLineStyle.Double, "1F4E79", 1.5),
            InsideVertical = new TableBorderEdge(BorderLineStyle.Dotted, "auto", 0.5)
        };
        document.Blocks.Add(table);

        var recovered = RoundTrip(document).Blocks.OfType<Table>().Single();

        recovered.Borders.Should().Be(table.Borders);
    }

    [StaFact]
    public void Table_FloatingPositionAndOverlap_SurviveViewRoundTrip()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var floating = Table.Create(1, 1);
        floating.FloatingPosition = new TableFloatingPosition(
            HorizontalAnchor: TableHorizontalAnchor.Page,
            VerticalAnchor: TableVerticalAnchor.Margin,
            HorizontalOffsetPt: -12.5,
            VerticalOffsetPt: 18.25,
            HorizontalAlignment: TableHorizontalPositionAlignment.Outside,
            VerticalAlignment: TableVerticalPositionAlignment.Bottom,
            LeftFromTextPt: 3,
            RightFromTextPt: 4,
            TopFromTextPt: 5,
            BottomFromTextPt: 6);
        floating.FloatingTableAllowsOverlap = false;
        document.Blocks.Add(floating);
        document.Blocks.Add(Table.Create(1, 1));

        var recovered = RoundTrip(document).Blocks.OfType<Table>().ToList();

        recovered[0].FloatingPosition.Should().Be(floating.FloatingPosition);
        recovered[0].FloatingTableAllowsOverlap.Should().BeFalse();
        recovered[1].FloatingPosition.Should().BeNull();
        recovered[1].FloatingTableAllowsOverlap.Should().BeNull();
    }

    private static List<T> LogicalDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var result = new List<T>();
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject dependencyObject)
                continue;
            if (dependencyObject is T typed)
                result.Add(typed);
            result.AddRange(LogicalDescendants<T>(dependencyObject));
        }
        return result;
    }

    [StaFact]
    public void PlainText_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Hello world"));

        var result = RoundTrip(doc);

        result.PlainText.Should().Be("Hello world");
    }

    [StaFact]
    public void MultipleParagraphs_RoundTrip()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("First"));
        doc.Blocks.Add(new Paragraph("Second"));
        doc.Blocks.Add(new Paragraph("Third"));

        var result = RoundTrip(doc);

        result.Blocks.OfType<Paragraph>().Select(p => p.PlainText)
            .Should().Equal("First", "Second", "Third");
    }

    [StaFact]
    public void RunFormatting_BoldItalicUnderlineColor_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("styled", new RunFormatting
        {
            Bold = true,
            Italic = true,
            Underline = true,
            ColorHex = "#FF0000"
        }));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Text.Should().Be("styled");
        run.Formatting.Bold.Should().BeTrue();
        run.Formatting.Italic.Should().BeTrue();
        run.Formatting.Underline.Should().BeTrue();
        run.Formatting.ColorHex.Should().Be("#FF0000");
    }

    [StaFact]
    public void ExternalHyperlink_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("click me") { HyperlinkUrl = "https://example.com/" });
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Text.Should().Be("click me");
        run.HyperlinkUrl.Should().Be("https://example.com/");
    }

    [StaFact]
    public void NativeHyperlinkFields_RenderAsLinksAndRetainFieldOwnership()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Manual")
        {
            ComplexField = new ComplexField(" HYPERLINK \"https://example.com/manual\" \\o \"Open manual\" "),
            HyperlinkUrl = "https://example.com/manual",
            HyperlinkTooltip = "Open manual"
        });
        paragraph.Runs.Add(new Run("Details")
        {
            ComplexField = new ComplexField(" HYPERLINK \\l \"Details\" \\o \"Jump to details\" "),
            HyperlinkAnchor = "Details",
            HyperlinkTooltip = "Jump to details"
        });
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadModel(document);
        var rendered = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var links = rendered.Inlines.OfType<System.Windows.Documents.Hyperlink>().ToArray();
        links.Should().HaveCount(2);
        links[0].NavigateUri.Should().Be(new System.Uri("https://example.com/manual"));
        links[0].ToolTip.Should().Be("Open manual");
        links[1].NavigateUri.Should().BeNull();
        links[1].ToolTip.Should().Be("Jump to details");

        view.CommitToModel();
        var recovered = ((Paragraph)view.Model.Blocks.Single()).Runs;
        recovered.All(run => run.ComplexField?.Keyword == "HYPERLINK").Should().BeTrue();
        recovered[0].HyperlinkUrl.Should().Be("https://example.com/manual");
        recovered[0].HyperlinkTooltip.Should().Be("Open manual");
        recovered[1].HyperlinkAnchor.Should().Be("Details");
        recovered[1].HyperlinkTooltip.Should().Be("Jump to details");
    }

    [StaFact]
    public void RichInlineHyperlinks_RoundTripThroughView()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Linked(Run.FromImage(new InlineImage(OnePixelPng(), 24, 24) { AltText = "linked image" })));
        para.Runs.Add(Linked(Run.FromShape(new Shape(ShapeKind.Rectangle, 40, 20))));
        para.Runs.Add(Linked(Run.FromChart(Chart.Create(ChartKind.Column, ["Q1"], [1.0]))));
        para.Runs.Add(Linked(Run.FromWordArt(WordArt.Create("Banner", WordArtStyle.GradientFill))));
        para.Runs.Add(Linked(Run.FromEquation(Equation.FromText("x + y"))));
        para.Runs.Add(Linked(Run.FromSmartArt(SmartArt.Create(SmartArtKind.Process, ["One", "Two"]))));
        para.Runs.Add(Linked(Run.FromEmbeddedObject(EmbeddedObject.Create([1, 2, 3], "Package"))));
        doc.Blocks.Add(para);

        var result = RoundTrip(doc);

        var runs = ((Paragraph)result.Blocks[0]).Runs;
        runs.Should().HaveCount(7);
        runs.Should().OnlyContain(r => r.HyperlinkUrl == "https://example.com/rich" && r.HyperlinkTooltip == "Open rich object");
        runs.Count(r => r.Image is not null).Should().Be(1);
        runs.Count(r => r.Shape is not null).Should().Be(1);
        runs.Count(r => r.Chart is not null).Should().Be(1);
        runs.Count(r => r.WordArt is not null).Should().Be(1);
        runs.Count(r => r.Equation is not null).Should().Be(1);
        runs.Count(r => r.SmartArt is not null).Should().Be(1);
        runs.Count(r => r.EmbeddedObject is not null).Should().Be(1);

        static Run Linked(Run run)
        {
            run.HyperlinkUrl = "https://example.com/rich";
            run.HyperlinkTooltip = "Open rich object";
            return run;
        }
    }

    [StaFact]
    public void BulletList_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        foreach (var text in new[] { "Alpha", "Beta", "Gamma" })
        {
            var para = new Paragraph(text)
            {
                Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Bullet }
            };
            doc.Blocks.Add(para);
        }

        var result = RoundTrip(doc);
        var listParas = result.Blocks.OfType<Paragraph>().ToList();

        listParas.Select(p => p.PlainText).Should().Equal("Alpha", "Beta", "Gamma");
        listParas.Should().OnlyContain(p => p.Formatting.ListKind == ListKind.Bullet);
    }

    [StaFact]
    public void SingleHeadingMultiLevelItem_RendersWithoutAListContainerAndRoundTrips()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Outline heading")
        {
            StyleId = "Heading1",
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.MultiLevel }
        });
        document.Blocks.Add(new Paragraph("Following body paragraph."));

        var view = new DocumentView();
        view.LoadModel(document);

        view.Document.Blocks.OfType<System.Windows.Documents.List>().Should().BeEmpty();
        RoundTrip(document).Blocks.OfType<Paragraph>().First().Formatting.ListKind.Should().Be(ListKind.MultiLevel);
    }

    [StaFact]
    public void OmittedWidowControl_DoesNotForceKeepTogetherSameAsExplicitOff()
    {
        // Word's widowControl only guards a single stranded first/last LINE; it never forces a whole
        // paragraph to stay together as one page-break-proof unit. An omitted (default) w:widowControl
        // token must therefore render the same as an explicit off token — neither should map to
        // KeepTogether, or long default-formatted paragraphs get pushed wholesale to the next page.
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Default widow behavior."));
        document.Blocks.Add(new Paragraph("Explicit widow off.")
        {
            Formatting = ParagraphFormatting.Default with { WidowControl = false, WidowControlIsSet = true }
        });

        var view = new DocumentView();
        view.LoadModel(document);

        var paragraphs = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToList();
        paragraphs[0].KeepTogether.Should().BeFalse();
        paragraphs[1].KeepTogether.Should().BeFalse();
        // Word's default-on widow/orphan rule maps to PTS's native two-line guards; explicit off clears them.
        paragraphs[0].MinOrphanLines.Should().Be(2);
        paragraphs[0].MinWidowLines.Should().Be(2);
        paragraphs[1].MinOrphanLines.Should().Be(0);
        paragraphs[1].MinWidowLines.Should().Be(0);

        var roundTripped = RoundTrip(document).Blocks.OfType<Paragraph>().ToList();
        roundTripped[0].Formatting.KeepLinesTogether.Should().BeFalse();
        roundTripped[0].Formatting.WidowControlIsSet.Should().BeFalse();
    }

    [StaFact]
    public void ExplicitWidowControlOn_MapsToTwoLineWidowOrphanGuardNotKeepTogether()
    {
        // An explicit widowControl=on token means the same as Word's omitted default: a two-line
        // widow/orphan guard (PTS MinWidowLines/MinOrphanLines), not keep-the-whole-paragraph-together.
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Explicit widow on.")
        {
            Formatting = ParagraphFormatting.Default with { WidowControl = true, WidowControlIsSet = true }
        });

        var view = new DocumentView();
        view.LoadModel(document);

        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().First();
        paragraph.KeepTogether.Should().BeFalse();
        paragraph.MinOrphanLines.Should().Be(2);
        paragraph.MinWidowLines.Should().Be(2);
    }

    [StaFact]
    public void PrintParagraphSplit_PreservesWidowPolicyOnBothFragments()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("First part and second part.")
        {
            Formatting = ParagraphFormatting.Default with { WidowControl = true, WidowControlIsSet = true }
        });
        var view = new DocumentView();
        view.LoadModel(document);
        var flow = PrintLayout.BuildPaginatedDocument(view);
        var paragraph = flow.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var split = paragraph.ContentStart.GetPositionAtOffset(5)!;
        var continuation = PaginationEngine.SplitParagraphAt(paragraph, split);

        continuation.Should().NotBeNull();
        paragraph.MinOrphanLines.Should().Be(2);
        paragraph.MinWidowLines.Should().Be(2);
        continuation!.MinOrphanLines.Should().Be(2);
        continuation.MinWidowLines.Should().Be(2);
        continuation.TextIndent.Should().Be(0);
    }

    [StaFact]
    public void DefaultWidowControl_PaginatorNeverStrandsASingleLineAtAPageBoundary()
    {
        // Regression for the WPF print/render paginator leaving one line of a paragraph alone at the top
        // or bottom of a page (f2-hf-basic p3, field-page-number-variants p3). Sweep the filler ahead of a
        // multi-line paragraph until widow-control-off strands a single line, then require the default
        // (omitted widowControl) paragraph to keep at least two lines on each side of the boundary.
        static int[] LinesPerPage(int fillerCount, ParagraphFormatting formatting)
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            for (var index = 0; index < fillerCount; index++)
                document.Blocks.Add(new Paragraph($"Filler paragraph {index + 1}."));
            document.Blocks.Add(new Paragraph(string.Join(" ", Enumerable.Repeat(
                "Widow and orphan control keeps two lines together on both sides of a page break.", 3)))
            {
                Formatting = formatting
            });

            var view = new DocumentView();
            view.LoadModel(document);
            var flow = view.Document;
            flow.PageWidth = 300;
            flow.PageHeight = 200;
            flow.PagePadding = new System.Windows.Thickness(10);
            flow.ColumnWidth = double.PositiveInfinity;
            var paginator = ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
            paginator.ComputePageCount();

            var lines = new List<int>();
            for (var pageIndex = 0; pageIndex < paginator.PageCount; pageIndex++)
            {
                // Count the target paragraph's rendered lines on this page: the distinct line positions
                // of glyph runs that are not filler text.
                var lineYs = new HashSet<long>();
                CollectTargetLineYs(paginator.GetPage(pageIndex).Visual, 0, lineYs);
                if (lineYs.Count > 0)
                    lines.Add(lineYs.Count);
            }
            return [.. lines];
        }

        static void CollectTargetLineYs(System.Windows.Media.Visual visual, double offsetY, HashSet<long> lineYs)
        {
            var y = offsetY + System.Windows.Media.VisualTreeHelper.GetOffset(visual).Y +
                ((System.Windows.Media.VisualTreeHelper.GetTransform(visual)?.Value.OffsetY) ?? 0);
            if (System.Windows.Media.VisualTreeHelper.GetDrawing(visual) is { } drawing)
                CollectFromDrawing(drawing, y, lineYs);
            for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(visual); index++)
            {
                if (System.Windows.Media.VisualTreeHelper.GetChild(visual, index) is System.Windows.Media.Visual child)
                    CollectTargetLineYs(child, y, lineYs);
            }
        }

        static void CollectFromDrawing(System.Windows.Media.Drawing drawing, double offsetY, HashSet<long> lineYs)
        {
            switch (drawing)
            {
                case System.Windows.Media.DrawingGroup group:
                    var groupY = offsetY + (group.Transform?.Value.OffsetY ?? 0);
                    foreach (var child in group.Children)
                        CollectFromDrawing(child, groupY, lineYs);
                    break;
                case System.Windows.Media.GlyphRunDrawing { GlyphRun: { } run }:
                    var text = run.Characters is { } characters ? new string([.. characters]) : string.Empty;
                    if (!text.Contains("Filler", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(text))
                        lineYs.Add((long)Math.Round(offsetY + run.BaselineOrigin.Y));
                    break;
            }
        }

        var widowOff = ParagraphFormatting.Default with { WidowControl = false, WidowControlIsSet = true };
        int[] defaultLines = [];
        var stranded = false;
        for (var fillerCount = 1; fillerCount < 20 && !stranded; fillerCount++)
        {
            var offLines = LinesPerPage(fillerCount, widowOff);
            if (offLines.Length == 2 && (offLines[0] == 1 || offLines[1] == 1))
            {
                stranded = true;
                defaultLines = LinesPerPage(fillerCount, ParagraphFormatting.Default);
            }
        }

        stranded.Should().BeTrue("the sweep must reach a boundary that strands one line without widow control");
        defaultLines.Should().OnlyContain(count => count >= 2,
            "Word's default widow/orphan control never leaves a single paragraph line alone on a page");
    }

    [StaFact]
    public void KeepLinesTogether_StillForcesKeepTogetherRegardlessOfWidowControl()
    {
        // Sibling/no-regression: an explicit w:keepLines (KeepLinesTogether) setting is a distinct,
        // unrelated flag from widowControl and must keep forcing KeepTogether even though the widow
        // fix removed the default-widowControl branch of the same OR expression.
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Keep lines together, widow off.")
        {
            Formatting = ParagraphFormatting.Default with
            {
                KeepLinesTogether = true,
                WidowControl = false,
                WidowControlIsSet = true
            }
        });

        var view = new DocumentView();
        view.LoadModel(document);

        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().First();
        paragraph.KeepTogether.Should().BeTrue();
    }

    [StaFact]
    public void Table_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(2, 3);
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("R0C0");
        table.Rows[1].Cells[2].Paragraphs[0] = new Paragraph("R1C2");
        doc.Blocks.Add(table);

        var result = RoundTrip(doc);
        var resultTable = result.Blocks.OfType<Table>().Single();

        resultTable.Rows.Should().HaveCount(2);
        resultTable.Rows[0].Cells.Should().HaveCount(3);
        resultTable.Rows[0].Cells[0].PlainText.Should().Be("R0C0");
        resultTable.Rows[1].Cells[2].PlainText.Should().Be("R1C2");
    }

    [StaFact]
    public void InlineImage_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        var image = new InlineImage(OnePixelPng(), 96, 48) { AltText = "diagram" };
        para.Runs.Add(Run.FromImage(image));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Image.Should().NotBeNull();
        run.Image!.WidthPt.Should().Be(96);
        run.Image.HeightPt.Should().Be(48);
        run.Image.AltText.Should().Be("diagram");
    }

    // Regression: an image in a format WPF's WIC pipeline cannot decode (e.g. a WMF metafile, or just
    // corrupt bytes) must NOT fail the whole document render. The undecodable image renders as a sized
    // placeholder, the rest of the document still renders, and the image run still round-trips.
    [StaFact]
    public void UndecodableImage_DoesNotFailRender_AndRoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("Before "));
        para.Runs.Add(Run.FromImage(new InlineImage(new byte[] { 1, 2, 3, 4 }, 50, 30, ImageFormat.Wmf)));
        para.Runs.Add(new Run(" After"));
        doc.Blocks.Add(para);
        doc.Blocks.Add(new Paragraph("Following paragraph"));

        var view = new DocumentView();

        // (a) Loading the model (which builds the FlowDocument, including the undecodable image) must not throw.
        var load = () => view.LoadModel(doc);
        load.Should().NotThrow();

        // (b) The rest of the document's text still renders into the surface.
        view.Document.Should().NotBeNull();
        var rendered = new System.Windows.Documents.TextRange(
            view.Document.ContentStart, view.Document.ContentEnd).Text;
        rendered.Should().Contain("Before");
        rendered.Should().Contain("After");
        rendered.Should().Contain("Following paragraph");

        // (c) The image run survives CommitToModel (the model Run.Image is preserved, never dropped).
        view.CommitToModel();
        var imageRun = view.Model.Blocks.OfType<Paragraph>()
            .SelectMany(p => p.Runs)
            .SingleOrDefault(r => r.Image is not null);
        imageRun.Should().NotBeNull();
        imageRun!.Image!.Format.Should().Be(ImageFormat.Wmf);
        imageRun.Image.WidthPt.Should().Be(50);
        imageRun.Image.HeightPt.Should().Be(30);
    }

    // Best-effort metafile rendering: a genuine (GDI+-produced) EMF decodes and round-trips without
    // falling back to the placeholder path or throwing.
    [StaFact]
    public void ValidEmfMetafile_RendersAndRoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Run.FromImage(new InlineImage(CreateEmf(), 60, 40, ImageFormat.Emf)));
        doc.Blocks.Add(para);

        var view = new DocumentView();
        var load = () => view.LoadModel(doc);
        load.Should().NotThrow();

        view.CommitToModel();
        var run = FirstRun(view.Model);
        run.Image.Should().NotBeNull();
        run.Image!.Format.Should().Be(ImageFormat.Emf);
    }

    // Build a minimal valid EMF (enhanced metafile) via GDI+ that draws a single line, returning its bytes.
    // The metafile is recorded straight into a MemoryStream (the robust idiom) so disposing it flushes the
    // EMF bytes — no HENHMETAFILE handle juggling, which avoids GDI+ "generic error" flakiness.
    private static byte[] CreateEmf()
    {
        var stream = new MemoryStream();
        using (var reference = new System.Drawing.Bitmap(1, 1))
        using (var refGraphics = System.Drawing.Graphics.FromImage(reference))
        {
            var hdc = refGraphics.GetHdc();
            try
            {
                using var metafile = new System.Drawing.Imaging.Metafile(
                    stream,
                    hdc,
                    new System.Drawing.RectangleF(0, 0, 10, 10),
                    System.Drawing.Imaging.MetafileFrameUnit.Pixel,
                    System.Drawing.Imaging.EmfType.EmfOnly);
                using var g = System.Drawing.Graphics.FromImage(metafile);
                g.DrawLine(System.Drawing.Pens.Black, 0, 0, 10, 10);
            }
            finally
            {
                refGraphics.ReleaseHdc(hdc);
            }
        }
        return stream.ToArray();
    }

    [StaFact]
    public void ParagraphStyleId_RoundTrips()
    {
        // Style id has no FlowDocument slot; it is carried on the paragraph Tag so it survives commit
        // (the fix that also makes outline collapse work after a commit).
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("A heading") { StyleId = "Heading1" });

        var result = RoundTrip(doc);

        ((Paragraph)result.Blocks[0]).StyleId.Should().Be("Heading1");
    }

    [StaFact]
    public void Equation_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Run.FromEquation(Equation.FromText("a + b = c")));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Equation.Should().NotBeNull();
        run.Equation!.LinearText.Should().Be("a + b = c");
    }

    [StaFact]
    public void StructuredEquation_RoundTripsThroughView()
    {
        // A radical + n-ary + 2x2 matrix must survive the view's render → CommitToModel path (the
        // structure is carried on the inline container's Tag, mirroring shapes).
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Run.FromEquation(new Equation([
            MathRun.Radical("x", "3"),
            MathRun.NAry("∑", "i=1", "n", "i"),
            MathRun.MatrixOf(MathMatrix.Identity2x2())
        ])));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Equation.Should().NotBeNull();
        var runs = run.Equation!.Runs;
        runs.Should().HaveCount(3);
        runs[0].Kind.Should().Be(MathRunKind.Radical);
        runs[0].Degree.Should().Be("3");
        runs[1].Kind.Should().Be(MathRunKind.NAry);
        runs[2].Kind.Should().Be(MathRunKind.Matrix);
        runs[2].Matrix!.RowCount.Should().Be(2);
    }

    [StaFact]
    public void EquationMathLayout_SuperscriptRaisesSmallerScriptAndRoundTrips()
    {
        var equation = new Equation([MathRun.PlainText("E = m"), MathRun.Superscript("c", "2")]);
        var (view, visual) = LoadSingleEquation(equation);

        var texts = TextItems(visual);
        texts.Select(item => item.Text).Should().Equal("\U0001D438", "=", "\U0001D45A", "\U0001D450", "2");
        texts.Should().NotContain(item => item.Text.Contains('^') || item.Text.Contains('_'),
            "script markers are laid out as raised boxes, not literal characters");
        var baseC = texts.Single(item => item.Text == "\U0001D450");
        var exponent = texts.Single(item => item.Text == "2");
        exponent.FontSize.Should().BeLessThan(baseC.FontSize);
        exponent.BaselineY.Should().BeLessThan(baseC.BaselineY, "the exponent is raised above the base");
        exponent.X.Should().BeGreaterThan(baseC.X);
        TextBlock.GetBaselineOffset(visual).Should().BeApproximately(visual.Layout.BoxAscent, 0.001,
            "the equation reports its math baseline so it sits on the text baseline");

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Equation.Should().NotBeNull();
        recovered.Equation!.Runs.Select(run => run.Kind).Should().Equal(MathRunKind.Text, MathRunKind.Superscript);
    }

    [StaFact]
    public void EquationMathLayout_FractionAndRadicalBuildUpAndRoundTrip()
    {
        var equation = new Equation([
            MathRun.Fraction("a + b", "c"),
            MathRun.Radical("x + 1", "3")
        ]);
        var (view, visual) = LoadSingleEquation(equation);

        var texts = TextItems(visual);
        var rules = visual.Layout.Items.OfType<MathRuleDrawItem>().ToList();
        rules.Should().HaveCount(2, "a fraction bar and a radical overbar");
        var bar = rules.OrderBy(rule => rule.X).First();
        texts.Single(item => item.Text == "\U0001D44E").BaselineY.Should().BeLessThan(bar.Y, "the numerator sits above the bar");
        texts.Single(item => item.Text == "\U0001D450").BaselineY.Should().BeGreaterThan(bar.Y, "the denominator sits below the bar");
        texts.Should().NotContain(item => item.Text.Contains('/'), "a bar fraction is stacked, not linear");

        var degree = texts.Single(item => item.Text == "3");
        var radicand = texts.Single(item => item.Text == "\U0001D465");
        degree.FontSize.Should().BeLessThan(radicand.FontSize);
        degree.BaselineY.Should().BeLessThan(radicand.BaselineY);
        var overbar = rules.OrderBy(rule => rule.X).Last();
        overbar.Y.Should().BeLessThan(-visual.Layout.Ascent / 2, "the radical overbar runs over the radicand");
        overbar.X.Should().BeLessThanOrEqualTo(radicand.X);

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Equation.Should().NotBeNull();
        var runs = recovered.Equation!.Runs;
        runs.Select(run => run.Kind).Should().Equal(MathRunKind.Fraction, MathRunKind.Radical);
        runs[0].Numerator.Should().Be("a + b");
        runs[0].Denominator.Should().Be("c");
        runs[1].Base.Should().Be("x + 1");
        runs[1].Degree.Should().Be("3");
    }

    [StaFact]
    public void EquationMathLayout_NAryLimitsAreScriptsInlineAndCentredInDisplay()
    {
        var inline = new Equation([MathRun.NAry("∑", "i=1", "n", "i")]);
        var (view, inlineVisual) = LoadSingleEquation(inline);

        var inlineTexts = TextItems(inlineVisual);
        var lower = inlineTexts.Single(item => item.Text == "\U0001D456" && item.BaselineY > 0);
        var upper = inlineTexts.Single(item => item.Text == "\U0001D45B");
        lower.FontSize.Should().BeLessThan(14, "inline limits are script size");
        upper.BaselineY.Should().BeLessThan(0);
        upper.X.Should().BeGreaterThan(0, "inline limits sit to the side of the operator, as in Word");

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Equation.Should().NotBeNull();
        var run = recovered.Equation!.Runs.Should().ContainSingle().Subject;
        run.Kind.Should().Be(MathRunKind.NAry);
        run.Operator.Should().Be("∑");
        run.Sub.Should().Be("i=1");
        run.Sup.Should().Be("n");
        run.Base.Should().Be("i");

        var display = new Equation([MathRun.NAry("∑", "i=1", "n", "i")]) { IsDisplayMath = true };
        var (_, displayVisual) = LoadSingleEquation(display);
        var displayTexts = TextItems(displayVisual);
        var displayUpper = displayTexts.Single(item => item.Text == "\U0001D45B");
        var displayLower = displayTexts.First(item => item.Text == "\U0001D456" && item.BaselineY > 0);
        displayUpper.BaselineY.Should().BeLessThan(-displayVisual.Layout.Ascent / 2, "display limits are above the operator");
        displayLower.BaselineY.Should().BeGreaterThan(displayVisual.Layout.Descent / 2, "display limits are below the operator");
        displayUpper.X.Should().BeLessThan(displayLower.X + 10, "both limits are centred on the operator");
    }

    [StaFact]
    public void EquationMathLayout_MatrixLaysCellsOutInRowsAndColumnsWithoutImplicitBracketsAndRoundTrips()
    {
        var equation = new Equation([MathRun.MatrixOf(MathMatrix.Identity2x2())]);
        var (view, visual) = LoadSingleEquation(equation);

        var texts = TextItems(visual);
        texts.Select(item => item.Text).Should().BeEquivalentTo(["1", "0", "0", "1"],
            "an m:m matrix has no delimiters of its own; Word draws only its cells");
        texts.Select(item => Math.Round(item.BaselineY, 2)).Distinct().Should().HaveCount(2);
        texts.Select(item => Math.Round(item.X, 2)).Distinct().Should().HaveCount(2);
        visual.Layout.Items.OfType<MathGlyphDrawItem>().Should().BeEmpty();

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Equation.Should().NotBeNull();
        var run = recovered.Equation!.Runs.Should().ContainSingle().Subject;
        run.Kind.Should().Be(MathRunKind.Matrix);
        run.Matrix.Should().NotBeNull();
        run.Matrix!.RowCount.Should().Be(2);
        run.Matrix.ColumnCount.Should().Be(2);
        run.Matrix.Rows[0].Should().Equal("1", "0");
        run.Matrix.Rows[1].Should().Equal("0", "1");
    }

    [StaFact]
    public void EquationMathLayout_DecoratorsDrawMarksAroundTheirBaseAndRoundTrip()
    {
        var equation = new Equation([
            MathRun.AccentOf("x", "hat"),
            MathRun.BarOf("y"),
            MathRun.BarOf("z", top: false),
            MathRun.Delimiter("a + b", "[", "]"),
            MathRun.GroupCharOf("n", "⏞", "top"),
            MathRun.GroupCharOf("m", "⏟", "bot")
        ]);
        var (view, visual) = LoadSingleEquation(equation);

        var texts = TextItems(visual);
        var y = texts.Single(item => item.Text == "\U0001D466");
        var z = texts.Single(item => item.Text == "\U0001D467");
        var rules = visual.Layout.Items.OfType<MathRuleDrawItem>().ToList();
        rules.Should().Contain(rule => rule.Y < 0 && rule.X <= y.X + 1, "the overbar sits above y");
        rules.Should().Contain(rule => rule.Y > 0 && rule.X <= z.X + 1, "the underbar sits below z");
        visual.Layout.Items.Should().HaveCountGreaterThan(texts.Count + rules.Count - 1,
            "the accent, brackets and group characters are drawn as marks of their own");
        texts.Should().NotContain(item => item.Text == "hat" || item.Text.Contains('‾'),
            "decorators are drawn as marks, not as linear fallback text");

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Equation.Should().NotBeNull();
        var runs = recovered.Equation!.Runs;
        runs.Select(run => run.Kind).Should().Equal(
            MathRunKind.Accent,
            MathRunKind.Bar,
            MathRunKind.Bar,
            MathRunKind.Delimiter,
            MathRunKind.GroupChar,
            MathRunKind.GroupChar);
        runs[0].Base.Should().Be("x");
        runs[0].Accent.Should().Be("hat");
        runs[1].Base.Should().Be("y");
        runs[1].BarTop.Should().BeTrue();
        runs[2].Base.Should().Be("z");
        runs[2].BarTop.Should().BeFalse();
        runs[3].Base.Should().Be("a + b");
        runs[3].OpenChar.Should().Be("[");
        runs[3].CloseChar.Should().Be("]");
        runs[4].GroupChr.Should().Be("⏞");
        runs[4].GroupChrPos.Should().Be("top");
        runs[5].GroupChr.Should().Be("⏟");
        runs[5].GroupChrPos.Should().Be("bot");
    }

    [StaFact]
    public void EquationMathLayout_FunctionNameIsUprightWithThinSpaceAndRoundTrips()
    {
        var equation = new Equation([MathRun.FunctionApply("sin", "x + y")]);
        var (view, visual) = LoadSingleEquation(equation);

        var texts = TextItems(visual);
        texts.Select(item => item.Text).Should().Equal("sin", "\U0001D465", "+", "\U0001D466");
        var name = texts[0];
        var argument = texts[1];
        argument.X.Should().BeGreaterThan(name.X + 1, "Word separates the function name from its argument");
        texts.Should().NotContain(item => item.Text.Contains('('),
            "Word OfficeMath functions contain a function name and argument, not display parentheses");

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Equation.Should().NotBeNull();
        var run = recovered.Equation!.Runs.Should().ContainSingle().Subject;
        run.Kind.Should().Be(MathRunKind.FunctionApply);
        run.FuncName.Should().Be("sin");
        run.Base.Should().Be("x + y");
    }

    private static (DocumentView View, EquationMathVisual Visual) LoadSingleEquation(Equation equation)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Run.FromEquation(equation));
        doc.Blocks.Add(para);

        var view = new DocumentView();
        view.LoadModel(doc);
        var visual = LogicalDescendants<EquationMathVisual>(view.Document).Should().ContainSingle().Subject;
        visual.Tag.Should().BeSameAs(equation);
        visual.Layout.Width.Should().BeGreaterThan(0);
        return (view, visual);
    }

    private static List<MathTextDrawItem> TextItems(EquationMathVisual visual) =>
        visual.Layout.Items.OfType<MathTextDrawItem>().ToList();

    [StaFact]
    public void InsertEquation_PlacesStructuredEquationAtCaret()
    {
        var view = new DocumentView();
        view.LoadModel(TextDocument.CreateEmpty());

        view.InsertEquation(new Equation([MathRun.MatrixOf(MathMatrix.Identity2x2())]));
        view.CommitToModel();

        var equationRun = view.Model.Blocks.OfType<Paragraph>()
            .SelectMany(p => p.Runs).Single(r => r.Equation is not null);
        equationRun.Equation!.Runs[0].Kind.Should().Be(MathRunKind.Matrix);
        equationRun.Equation!.LinearText.Should().Be("[1, 0; 0, 1]");
    }

    [StaFact]
    public void DisplayMathEquation_ParagraphCentersOnItsOwnLine()
    {
        // Word's "Professional"/display layout (m:oMathPara -> Equation.IsDisplayMath) centres its
        // equation on a standalone line. DocxReader puts nothing else in a paragraph it built from an
        // oMathPara, so a paragraph made up entirely of display-math runs is the structural signal
        // BuildParagraph uses to approximate that layout (see freew-equations F1).
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var equation = Equation.FromText("a + b = c");
        equation.IsDisplayMath = true;
        var para = new Paragraph();
        para.Runs.Add(Run.FromEquation(equation));
        doc.Blocks.Add(para);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfParagraph = (System.Windows.Documents.Paragraph)view.Document.Blocks.First();
        wpfParagraph.TextAlignment.Should().Be(System.Windows.TextAlignment.Center,
            "a display-mode equation should render centred on its own line, like Word");
    }

    [StaFact]
    public void InlineMathEquation_ParagraphNotForceCentered()
    {
        // Sibling no-regression: an ordinary inline m:oMath (IsDisplayMath = false, the default and by
        // far the common case, including when it shares a paragraph with real text) must not be
        // force-centred the way a display-only paragraph now is.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("See "));
        para.Runs.Add(Run.FromEquation(Equation.FromText("a + b = c")));
        para.Runs.Add(new Run(" above."));
        doc.Blocks.Add(para);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfParagraph = (System.Windows.Documents.Paragraph)view.Document.Blocks.First();
        wpfParagraph.TextAlignment.Should().Be(System.Windows.TextAlignment.Left);
    }

    [StaFact]
    public void SmallCapsAndAllCaps_BothSurviveCommitWithoutAnyEdit()
    {
        // Word's w:smallCaps and w:caps are independent run flags. A run authored with both set (e.g.
        // opened from a .docx that already carries both) must survive a commit with NO edit at all --
        // FileCommands.cs calls CommitToModel before every save, so merely opening and re-saving such a
        // document must not silently drop SmallCaps (freew-equations F2 / freew-text-effects F2).
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("SHOUT", RunFormatting.Default with { SmallCaps = true, AllCaps = true }));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Formatting.SmallCaps.Should().BeTrue("SmallCaps must not be discarded just because AllCaps is also set");
        run.Formatting.AllCaps.Should().BeTrue();
    }

    [StaFact]
    public void AllCapsOnly_StillSurvivesCommit()
    {
        // Sibling no-regression: the common single-flag case (All Caps with no Small Caps) -- by far the
        // more frequent real-world combination -- must keep round-tripping exactly as before.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("SHOUT", RunFormatting.Default with { AllCaps = true }));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Formatting.AllCaps.Should().BeTrue();
        run.Formatting.SmallCaps.Should().BeFalse();
    }

    [StaFact]
    public void SmallCapsOnly_StillSurvivesCommit()
    {
        // Sibling no-regression: the plain Small Caps-only case must also keep round-tripping.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(new Run("Shout", RunFormatting.Default with { SmallCaps = true }));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Formatting.SmallCaps.Should().BeTrue();
        run.Formatting.AllCaps.Should().BeFalse();
    }

    [StaFact]
    public void Chart_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Run.FromChart(Chart.Create(
            ChartKind.Column, ["Q1", "Q2"], [3.0, 5.0], seriesName: "Sales", title: "Quarterly")));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.Chart.Should().NotBeNull();
        run.Chart!.Kind.Should().Be(ChartKind.Column);
        run.Chart.Title.Should().Be("Quarterly");
        run.Chart.Categories.Should().Equal("Q1", "Q2");
        run.Chart.Series.Should().ContainSingle();
        run.Chart.Series[0].Values.Should().Equal(3.0, 5.0);
    }

    [StaFact]
    public void WordArt_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var para = new Paragraph();
        para.Runs.Add(Run.FromWordArt(WordArt.Create("Banner", WordArtStyle.GradientFill)));
        doc.Blocks.Add(para);

        var run = FirstRun(RoundTrip(doc));

        run.WordArt.Should().NotBeNull();
        run.WordArt!.Text.Should().Be("Banner");
        run.WordArt.Style.Should().Be(WordArtStyle.GradientFill);
    }

    // Insert > Media > SmartArt: inserting a SmartArt via the view and committing recovers a run carrying
    // the diagram (its kind + node texts survive the InsertSmartArt -> BuildSmartArtRun -> ReadInline path).
    [StaFact]
    public void InsertSmartArt_RoundTripsThroughView()
    {
        var view = new DocumentView();
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph());
        view.LoadModel(doc);

        view.InsertSmartArt(SmartArt.Create(SmartArtKind.Process, ["First", "Second", "Third"]));
        view.CommitToModel();

        var run = view.Model.Blocks.OfType<Paragraph>()
            .SelectMany(p => p.Runs)
            .Single(r => r.SmartArt is not null);
        run.SmartArt!.Kind.Should().Be(SmartArtKind.Process);
        run.SmartArt.Nodes.Select(n => n.Text).Should().Equal("First", "Second", "Third");
    }

    // Insert > Media > Object: inserting an embedded OLE object via the view and committing recovers a run
    // carrying the object (its payload + ProgID survive the InsertEmbeddedObject -> ReadInline path).
    [StaFact]
    public void InsertEmbeddedObject_RoundTripsThroughView()
    {
        var view = new DocumentView();
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph());
        view.LoadModel(doc);

        var payload = System.Text.Encoding.UTF8.GetBytes("payload");
        view.InsertEmbeddedObject(EmbeddedObject.Create(payload, progId: "Package"));
        view.CommitToModel();

        var run = view.Model.Blocks.OfType<Paragraph>()
            .SelectMany(p => p.Runs)
            .Single(r => r.EmbeddedObject is not null);
        run.EmbeddedObject!.ProgId.Should().Be("Package");
        run.EmbeddedObject.Payload.Should().Equal(payload);
    }

    [StaFact]
    public void EmbeddedObject_RealizesSharedVisualAndAccessibilityPlan()
    {
        var view = new DocumentView();
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph());
        view.LoadModel(doc);
        var embedded = EmbeddedObject.CreateLinked("book.xlsx", " ");
        embedded.WidthPt = 0;
        embedded.HeightPt = double.NaN;

        view.InsertEmbeddedObject(embedded);

        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var container = paragraph.Inlines.OfType<InlineUIContainer>().Single();
        var border = container.Child.Should().BeOfType<Border>().Subject;
        border.Width.Should().Be(EmbeddedObjectVisualPlanner.DefaultSizePt * 96.0 / 72.0);
        border.Height.Should().Be(EmbeddedObjectVisualPlanner.DefaultSizePt * 96.0 / 72.0);
        border.Child.Should().BeOfType<TextBlock>().Which.Text.Should().Be("Embedded object");
        System.Windows.Automation.AutomationProperties.GetName(border).Should().Be("Embedded object");
        System.Windows.Automation.AutomationProperties.GetHelpText(border).Should().Be("Linked embedded object");
    }

    // ── SectionBreak round-trip ───────────────────────────────────────────────────────────────────

    [StaFact]
    public void SectionBreak_NextPage_RoundTrips()
    {
        // A SectionBreak on a paragraph has no FlowDocument slot; it must be preserved via the
        // ParagraphTag so CommitToModel restores it losslessly.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var sec1Para = new Paragraph("Section 1 end");
        sec1Para.SectionBreak = new FreeW.Core.Model.Section(new PageSettings(), SectionBreakKind.NextPage);
        doc.Blocks.Add(sec1Para);
        doc.Blocks.Add(new Paragraph("Section 2 content"));

        var result = RoundTrip(doc);

        result.Blocks.Should().HaveCount(2);
        var recovered = (Paragraph)result.Blocks[0];
        recovered.SectionBreak.Should().NotBeNull("SectionBreak must survive render→CommitToModel");
        recovered.SectionBreak!.BreakKind.Should().Be(SectionBreakKind.NextPage);
    }

    [StaFact]
    public void SectionBreak_AllKinds_RoundTrip()
    {
        // Every SectionBreakKind must survive the render→CommitToModel cycle intact.
        var kinds = new[]
        {
            SectionBreakKind.NextPage,
            SectionBreakKind.Continuous,
            SectionBreakKind.EvenPage,
            SectionBreakKind.OddPage
        };

        foreach (var kind in kinds)
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var sectionPara = new Paragraph("Break para");
            sectionPara.SectionBreak = new FreeW.Core.Model.Section(new PageSettings(), kind);
            doc.Blocks.Add(sectionPara);
            doc.Blocks.Add(new Paragraph("Body"));

            var result = RoundTrip(doc);

            var recovered = (Paragraph)result.Blocks[0];
            recovered.SectionBreak.Should().NotBeNull($"SectionBreak ({kind}) must survive commit");
            recovered.SectionBreak!.BreakKind.Should().Be(kind,
                $"BreakKind {kind} must round-trip unchanged");
        }
    }

    [StaFact]
    public void SectionBreak_SectionCount_PreservedAcrossCommit()
    {
        // A three-paragraph doc with two section breaks must still have three sections
        // (section count = sectionBreak paragraphs + 1) after render→CommitToModel.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var p1 = new Paragraph("End of section 1");
        p1.SectionBreak = new FreeW.Core.Model.Section(new PageSettings(), SectionBreakKind.NextPage);
        var p2 = new Paragraph("End of section 2");
        p2.SectionBreak = new FreeW.Core.Model.Section(new PageSettings(), SectionBreakKind.Continuous);
        doc.Blocks.Add(p1);
        doc.Blocks.Add(p2);
        doc.Blocks.Add(new Paragraph("Section 3 body"));

        var result = RoundTrip(doc);

        result.Sections.Should().HaveCount(3,
            "section count must be preserved after render→CommitToModel");
        result.Sections[0].BreakKind.Should().Be(SectionBreakKind.NextPage);
        result.Sections[1].BreakKind.Should().Be(SectionBreakKind.Continuous);
    }

    // ── Table render fixes (FreeW fidelity pass, 2026-06-25) ─────────────────────────────────────

    /// <summary>
    /// Banded-rows off-by-one fix: Word's Band 1 = first data row (bodyIndex 0). After the fix,
    /// <c>IsBandedBodyRow</c> returns true for bodyIndex 0 (even) so the first body row gets the
    /// grey BandedRowFill, and the second body row (bodyIndex 1, odd) is white.
    /// </summary>
    [StaFact]
    public void BandedRows_FirstBodyRow_IsBanded()
    {
        // 3-row table: header + 2 body rows. BandedRows=true, HeaderRow=true.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(2, 2);
        table.Formatting = table.Formatting with { HeaderRow = true, BandedRows = true };
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("Header");
        table.Rows[1].Cells[0].Paragraphs[0] = new Paragraph("Body1");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        // Inspect the rendered WPF table cells: body row 0 (rowIndex=1) must have a non-null
        // Background (the grey banded fill); body row 1 (rowIndex=2) must be null/transparent.
        var wpfTable = (System.Windows.Documents.Table)view.Document.Blocks.First();
        var bodyRow0 = wpfTable.RowGroups[0].Rows[1]; // first body row (after header)
        var bodyRow1 = wpfTable.RowGroups[0].Rows.Count > 2 ? wpfTable.RowGroups[0].Rows[2] : null;

        bodyRow0.Cells[0].Background.Should().NotBeNull(
            "first data row (bodyIndex 0) must receive the banded fill");
        bodyRow0.Cells[0].Background.Should().BeOfType<System.Windows.Media.SolidColorBrush>(
            "banded fill is always a SolidColorBrush");

        if (bodyRow1 is not null)
        {
            var brush = bodyRow1.Cells[0].Background as System.Windows.Media.SolidColorBrush;
            var hasNoFill = brush is null || brush.Color.A == 0;
            hasNoFill.Should().BeTrue("second data row (bodyIndex 1) must be white / no fill");
        }
    }

    /// <summary>
    /// Row height fix: a row with <c>HeightPt=60, HeightRule=AtLeast</c> must produce a
    /// <see cref="BlockUIContainer"/> spacer (a <see cref="System.Windows.Controls.Border"/>
    /// with <c>MinHeight = 60 × PxPerPoint</c>) in every non-Continue cell so the WPF
    /// FlowDocument row is at least that tall.
    /// </summary>
    [StaFact]
    public void TableRow_ExplicitHeight_UsesSingleMinHeightContentHost()
    {
        const double heightPt = 60.0;
        const double pxPerPt = 96.0 / 72.0;

        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        table.Rows[0].HeightPt = heightPt;
        table.Rows[0].HeightRule = TableRowHeightRule.AtLeast;
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("Content");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfTable = (System.Windows.Documents.Table)view.Document.Blocks.First();
        var wpfCell = wpfTable.RowGroups[0].Rows[0].Cells[0];

        // The one content host holds the authored minimum height.
        var host = wpfCell.Blocks.OfType<BlockUIContainer>()
            .Should().ContainSingle().Subject;
        host.Child.Should().BeOfType<System.Windows.Controls.Grid>();

        var grid = (System.Windows.Controls.Grid)host.Child;
        grid.MinHeight.Should().BeApproximately(heightPt * pxPerPt, 0.01,
            "spacer MinHeight must equal HeightPt × PxPerPoint");
    }

    [StaFact]
    public void TableRow_ExactHeight_ReservesCellChromeOutsideTheContentHost()
    {
        const double heightPt = 60.0;
        const double pxPerPt = 96.0 / 72.0;

        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 1);
        table.Rows[0].HeightPt = heightPt;
        table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("Content");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfCell = view.Document.Blocks.OfType<System.Windows.Documents.Table>().Single()
            .RowGroups.Single().Rows.Single().Cells.Single();
        var host = wpfCell.Blocks.OfType<BlockUIContainer>().Single();
        var grid = host.Child.Should().BeOfType<System.Windows.Controls.Grid>().Subject;
        // Default cell margins have no top margin, so the fixed box is the authored height less the
        // ~1 DIP grid line FlowDocument draws around the host.
        grid.Height.Should().BeApproximately(heightPt * pxPerPt - 1, 0.01,
            "exact row heights include the surrounding FlowDocument cell chrome");
    }

    /// <summary>
    /// Cell vertical alignment fix: <see cref="TableCellVerticalAlignment"/> survives the
    /// Build→Commit round-trip (stashed in <c>TableCellTag</c> and recovered by <c>ReadTable</c>).
    /// </summary>
    [StaFact]
    public void TableCell_VerticalAlignment_RoundTrips()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 3);
        table.Rows[0].Cells[0].VerticalAlignment = TableCellVerticalAlignment.Top;
        table.Rows[0].Cells[1].VerticalAlignment = TableCellVerticalAlignment.Center;
        table.Rows[0].Cells[2].VerticalAlignment = TableCellVerticalAlignment.Bottom;
        doc.Blocks.Add(table);

        var result = RoundTrip(doc);

        var resultTable = result.Blocks.OfType<Table>().Single();
        resultTable.Rows[0].Cells[0].VerticalAlignment.Should().Be(TableCellVerticalAlignment.Top);
        resultTable.Rows[0].Cells[1].VerticalAlignment.Should().Be(TableCellVerticalAlignment.Center);
        resultTable.Rows[0].Cells[2].VerticalAlignment.Should().Be(TableCellVerticalAlignment.Bottom);
    }

    [StaFact]
    public void PerCellBorderChrome_UsesTheCellEdgeWhileOrdinaryCellsKeepTheirInset()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Borders = new CellBorders
        {
            Top = new CellBorderEdge(BorderLineStyle.Single, "#CC0000", 3)
        };
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var renderedCells = RenderedTables(view.Document).Single().RowGroups.Single().Rows.Single().Cells;
        var customCell = renderedCells[0];
        customCell.Padding.Left.Should().Be(0);
        customCell.Padding.Right.Should().Be(0);
        var customHost = customCell.Blocks.OfType<BlockUIContainer>().Single().Child
            .Should().BeOfType<System.Windows.Controls.Grid>().Subject;
        customHost.RenderTransform.Should().BeSameAs(System.Windows.Media.Transform.Identity,
            "a flow-table cell with its own borders keeps its chrome registered on the cell edge");
        // Word's default 5.4pt side margins still inset the text of a custom-bordered cell (w:tcMar /
        // w:tblCellMar are independent of w:tcBorders); the nested editor contributes the first 6 DIP.
        var contentStack = customHost.Children.OfType<System.Windows.Controls.StackPanel>().Single();
        contentStack.Margin.Left.Should().BeApproximately(5.4 * 96.0 / 72.0 - 6, 0.001);
        contentStack.Margin.Right.Should().BeApproximately(5.4 * 96.0 / 72.0 - 6, 0.001);

        renderedCells[1].Padding.Left.Should().Be(4);
        renderedCells[1].Padding.Right.Should().Be(4);
    }

    [StaFact]
    public void TableVerticalMerge_RendersFiniteMergedRegion_AndRoundTrips()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildComplexTableLayoutDocument();
        var view = new DocumentView();
        view.LoadModel(doc);

        var renderedTable = RenderedTables(view.Document).Should().ContainSingle().Subject;
        var rows = renderedTable.RowGroups.SelectMany(group => group.Rows).ToList();
        var restartCell = rows[1].Cells[0];

        // The fixture authors w:tblCellSpacing, so Word draws the merge as ONE detached box that
        // spans the gap between its two rows: a real RowSpan, with the continuation cell absorbed.
        rows.Should().HaveCount(5);
        rows[1].Cells.Should().HaveCount(4);
        rows[2].Cells.Should().HaveCount(3);
        restartCell.RowSpan.Should().Be(2);
        restartCell.Background.Should().BeOfType<System.Windows.Media.SolidColorBrush>();
        restartCell.BorderThickness.Bottom.Should().BeGreaterThan(0);

        view.CommitToModel();
        var committedTable = view.Model.Blocks.OfType<Table>().Should().ContainSingle().Subject;
        committedTable.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
        committedTable.Rows[2].Cells.Should().HaveCount(4);
        committedTable.Rows[2].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
    }

    [StaFact]
    public void TableVerticalMerge_WithoutCellSpacing_KeepsSeamlessExplicitCells()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(2, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        var rows = rendered.RowGroups.Single().Rows;
        rendered.CellSpacing.Should().Be(0, "Word collapses cell borders unless w:tblCellSpacing is authored");
        // The merge renders as one real RowSpan cell so its content height is shared by the spanned
        // rows (Word) instead of inflating the restart row; the continuation is re-synthesised on read.
        rows[1].Cells.Should().HaveCount(1);
        rows[0].Cells[0].RowSpan.Should().Be(2);
        rows[0].Cells[0].BorderThickness.Bottom.Should().Be(0);
    }

    [StaTheory]
    [InlineData(CellTextDirection.Rotate90, -90.0, HorizontalAlignment.Left, VerticalAlignment.Bottom)]
    [InlineData(CellTextDirection.Rotate270, 90.0, HorizontalAlignment.Right, VerticalAlignment.Top)]
    public void TableCellTextDirection_RotatesTheWayWordReadsIt(
        CellTextDirection direction,
        double expectedAngle,
        HorizontalAlignment expectedHorizontal,
        VerticalAlignment expectedVertical)
    {
        // btLr reads bottom-to-top starting at the cell's bottom-left; tbRl reads top-to-bottom
        // starting at its top-right. WPF rotation angles are clockwise-positive.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 1);
        table.Rows[0].HeightPt = 60;
        table.Rows[0].Cells[0].TextDirection = direction;
        table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("Key account"));
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var cell = RenderedTables(view.Document).Single().RowGroups.Single().Rows.Single().Cells.Single();
        var host = cell.Blocks.OfType<BlockUIContainer>().Single().Child!;
        var rotated = LogicalDescendants<System.Windows.Controls.StackPanel>(host)
            .Single(panel => panel.LayoutTransform is System.Windows.Media.RotateTransform);
        ((System.Windows.Media.RotateTransform)rotated.LayoutTransform).Angle.Should().Be(expectedAngle);
        var anchor = (System.Windows.Controls.StackPanel)rotated.Parent;
        anchor.HorizontalAlignment.Should().Be(expectedHorizontal);
        anchor.VerticalAlignment.Should().Be(expectedVertical);
    }

    [StaFact]
    public void TableSlightlyWiderThanTheTextColumn_IsScaledToFit_WithoutRewritingTheAuthoredGrid()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var contentWidthPt = DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page).ContentWidthDip * 72.0 / 96.0;
        var table = Table.Create(1, 2);
        // A near miss (10pt over); a grid far wider than the column keeps Word's authored widths instead
        // (CharacterScaleAndGridSkipRenderTests.OverwideGrid_KeepsAuthoredWidths_...).
        table.ColumnWidthsPt.Add(contentWidthPt / 2 + 5);
        table.ColumnWidthsPt.Add(contentWidthPt / 2 + 5);
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        (rendered.Columns.Sum(column => column.Width.Value)
                + rendered.BorderThickness.Left + rendered.BorderThickness.Right).Should().BeApproximately(
            DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page).ContentWidthDip, 0.01,
            "an over-wide grid would otherwise lose its right border to the page column clip");

        view.CommitToModel();
        view.Model.Blocks.OfType<Table>().Single().ColumnWidthsPt
            .Should().Equal(table.ColumnWidthsPt);
    }

    private static TextDocument ImportedDocumentWithCellSpacingCascade(string? tableStylePPr, out Table table)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Styles.Clear();
        // What DocxReader produces for a package whose docDefaults declare 8pt after: the value rides on
        // the paragraph with its IsSet flag clear (nothing but the document default set it).
        doc.DefaultParagraph = ParagraphFormatting.Default with { SpaceBeforePt = 0, SpaceAfterPt = 8 };
        const string ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        doc.Styles["TableNormal"] = new DocumentStyle
        {
            Id = "TableNormal",
            Name = "Normal Table",
            Type = StyleType.Table,
            IsDefault = true,
            PreservedTableStyleXml = $"<w:style {ns} w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"/>"
        };
        doc.Styles["TableGrid"] = new DocumentStyle
        {
            Id = "TableGrid",
            Name = "Table Grid",
            Type = StyleType.Table,
            BasedOnStyleId = "TableNormal",
            Paragraph = tableStylePPr is null
                ? ParagraphFormatting.Default
                : ParagraphFormatting.Default with { SpaceAfterPt = 0, SpaceAfterIsSet = true },
            PreservedTableStyleXml =
                $"<w:style {ns} w:type=\"table\" w:styleId=\"TableGrid\">{tableStylePPr}</w:style>"
        };
        table = Table.Create(1, 2);
        foreach (var cell in table.Rows[0].Cells)
        {
            cell.Paragraphs.Clear();
            cell.Paragraphs.Add(new Paragraph("cell")
            {
                Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 8 }
            });
        }
        table.Rows[0].Cells[1].Borders = new CellBorders
        {
            Top = new CellBorderEdge(BorderLineStyle.Single, "#1F4E79", 1)
        };
        doc.Blocks.Add(table);
        return doc;
    }

    [StaFact]
    public void TableCellSpacing_UnstyledImportedTable_KeepsTheDocumentDefaultSpaceAfter()
    {
        // No w:tblStyle => Word's default "Table Normal", which declares no paragraph spacing, so the
        // docDefaults' 8pt-after applies inside the cells (and Word keeps it under the last paragraph).
        var doc = ImportedDocumentWithCellSpacingCascade(tableStylePPr: null, out _);
        var view = new DocumentView();
        view.LoadModel(doc);

        var cells = RenderedTables(view.Document).Single().RowGroups.Single().Rows.Single().Cells;
        var expected = 8 * 96.0 / 72.0;
        RenderedCellParagraphs(cells[0]).Single().Margin.Bottom.Should().BeApproximately(expected, 0.001);
        cells[0].Padding.Bottom.Should().Be(0,
            "the trailing space-after is already inside the cell via the paragraph margin; reserving it as "
            + "padding too counted it twice and made every row one space-after too tall");
        // A cell with its own borders keeps the reserve INSIDE its border chrome host.
        cells[1].Padding.Bottom.Should().Be(0);
        ((System.Windows.Controls.Grid)cells[1].Blocks.OfType<BlockUIContainer>().Single().Child)
            .Children.OfType<System.Windows.Controls.StackPanel>().Single()
            .Margin.Bottom.Should().BeApproximately(expected, 0.001);
    }

    [StaFact]
    public void TableCellSpacing_TableStyleParagraphSpacing_OverridesTheDocumentDefault()
    {
        // Table Grid declares <w:spacing w:after="0"/>: the table style sits between the paragraph
        // style and docDefaults, so its cells are compact.
        var doc = ImportedDocumentWithCellSpacingCascade(
            "<w:pPr><w:spacing w:after=\"0\"/></w:pPr>", out var table);
        table.TableStyleId = "TableGrid";
        var view = new DocumentView();
        view.LoadModel(doc);

        var cells = RenderedTables(view.Document).Single().RowGroups.Single().Rows.Single().Cells;
        RenderedCellParagraphs(cells[0]).Single().Margin.Bottom.Should().Be(0);
        cells[0].Padding.Bottom.Should().Be(0);
    }

    [StaFact]
    public void CellBordersRemovedWithNil_HideTheInheritedGrid_AndSurviveCommit()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        var removed = new CellBorders { NoTop = true, NoLeft = true, NoBottom = true, NoRight = true };
        table.Rows[0].Cells[0].Borders = removed;
        table.Rows[0].Cells[1].Borders = removed;
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        rendered.BorderThickness.Should().Be(new Thickness(0), "a layout table has no outer frame");
        rendered.RowGroups.Single().Rows.Single().Cells
            .Should().OnlyContain(cell => cell.BorderThickness == new Thickness(0));

        view.CommitToModel();
        view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells
            .Should().OnlyContain(cell => cell.Borders == removed);
    }

    [StaFact]
    public void BidiVisualTable_MirrorsColumns_AndSurvivesCommit()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        table.RightToLeft = true;
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        RenderedTables(view.Document).Single().FlowDirection
            .Should().Be(System.Windows.FlowDirection.RightToLeft);
        view.CommitToModel();
        view.Model.Blocks.OfType<Table>().Single().RightToLeft.Should().BeTrue();
    }

    [StaFact]
    public void UnstyledImportedTable_DoesNotPaintLegacyHeaderOrBandFills()
    {
        // stress010: no w:tblStyle, w:tblLook noHBand="0". Word resolves the look against the default
        // table style, which has no band formatting, so nothing is shaded.
        var doc = ImportedDocumentWithCellSpacingCascade(tableStylePPr: null, out var table);
        table.Formatting = table.Formatting with { HeaderRow = true, BandedRows = true };
        var view = new DocumentView();
        view.LoadModel(doc);

        RenderedTables(view.Document).Single().RowGroups.Single().Rows.Single().Cells
            .Should().OnlyContain(cell => cell.Background == null);
    }

    [StaFact]
    public void ImportedTableStyle_DrivesConditionalFormatting_WithoutBakingItIntoTheModel()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Styles["Ledger"] = new DocumentStyle
        {
            Id = "Ledger",
            Name = "Ledger",
            Type = StyleType.Table,
            PreservedTableStyleXml =
                """
                <w:style xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" w:type="table" w:styleId="Ledger">
                  <w:tblPr>
                    <w:tblStyleRowBandSize w:val="1"/>
                    <w:tblBorders><w:top w:val="single" w:sz="4" w:color="auto"/></w:tblBorders>
                  </w:tblPr>
                  <w:tblStylePr w:type="firstRow"><w:rPr><w:b/><w:i/><w:u w:val="single"/><w:sz w:val="36"/><w:color w:val="FFFFFF"/></w:rPr><w:tcPr><w:shd w:val="clear" w:fill="1F4E79"/></w:tcPr></w:tblStylePr>
                  <w:tblStylePr w:type="firstCol"><w:rPr><w:b/></w:rPr></w:tblStylePr>
                  <w:tblStylePr w:type="band1Horz"><w:tcPr><w:shd w:val="clear" w:fill="DDEBF7"/></w:tcPr></w:tblStylePr>
                </w:style>
                """
        };
        var table = Table.Create(4, 2);
        table.TableStyleId = "Ledger";
        table.Formatting = table.Formatting with { HeaderRow = true, FirstColumn = true, BandedRows = false };
        foreach (var row in table.Rows)
        {
            foreach (var modelCell in row.Cells)
            {
                modelCell.Paragraphs.Clear();
                modelCell.Paragraphs.Add(new Paragraph("cell"));
            }
        }
        table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Formatting = new RunFormatting
        {
            FontSizePt = 12,
            ExplicitlyOff = RunToggleOverrides.Bold | RunToggleOverrides.Italic
        };
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        RenderedTables(view.Document).Single().BorderBrush
            .Should().BeOfType<System.Windows.Media.SolidColorBrush>()
            .Which.Color.Should().Be(System.Windows.Media.Colors.Black,
                "the imported style's w:tblBorders colour 'auto' is black, not the gallery fallback grey");
        var rows = RenderedTables(view.Document).Single().RowGroups.Single().Rows;
        static System.Windows.Documents.Run RunOf(System.Windows.Documents.TableCell cell) =>
            RenderedCellParagraphs(cell).Single().Inlines.OfType<System.Windows.Documents.Run>().First();

        ((System.Windows.Media.SolidColorBrush)rows[0].Cells[1].Background!).Color
            .Should().Be(System.Windows.Media.Color.FromRgb(0x1F, 0x4E, 0x79));
        RunOf(rows[0].Cells[1]).FontWeight.Should().Be(FontWeights.Bold);
        RunOf(rows[0].Cells[1]).FontStyle.Should().Be(FontStyles.Italic);
        RunOf(rows[0].Cells[1]).FontSize.Should().BeApproximately(24, 0.01);
        RunOf(rows[0].Cells[1]).TextDecorations.Should().Contain(System.Windows.TextDecorations.Underline[0]);
        RunOf(rows[0].Cells[0]).FontWeight.Should().Be(FontWeights.Normal);
        RunOf(rows[0].Cells[0]).FontStyle.Should().Be(FontStyles.Normal);
        RunOf(rows[0].Cells[0]).FontSize.Should().BeApproximately(16, 0.01);
        ((System.Windows.Media.SolidColorBrush)RunOf(rows[0].Cells[1]).Foreground).Color
            .Should().Be(System.Windows.Media.Colors.White);
        RunOf(rows[2].Cells[0]).FontWeight.Should().Be(FontWeights.Bold, "w:tblLook firstColumn is on");
        RunOf(rows[2].Cells[1]).FontWeight.Should().Be(FontWeights.Normal);
        rows[1].Cells[1].Background.Should().BeNull(
            "w:tblLook noHBand suppresses the style's band shading, and no legacy grey band replaces it");
        rows[2].Cells[1].Background.Should().BeNull();

        view.CommitToModel();
        var committed = view.Model.Blocks.OfType<Table>().Single();
        committed.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)
            .SelectMany(paragraph => paragraph.Runs)
            .Should().OnlyContain(run => !run.Formatting.Bold && run.Formatting.ColorHex == null,
                "style-derived run formatting is render-only");
        committed.Rows.SelectMany(row => row.Cells).Should().OnlyContain(cell => cell.ShadingColorHex == null);
        committed.Rows[0].Cells[1].Paragraphs[0].Runs[0].Formatting.FontSizePt.Should().BeNull();
        committed.Rows[0].Cells[0].Paragraphs[0].Runs[0].Formatting.FontSizePt.Should().Be(12);
    }

    [StaFact]
    public void TableRepeatHeader_RenderedRows_DoNotRoundTripIntoModel()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildTablePaginationRepeatHeaderDocument();
        var modelTable = doc.Blocks.OfType<Table>().Single();
        var pagination = DocumentViewLayoutPlanner.BuildTablePaginationPlan(modelTable, doc.Page);
        var repeatedPage = pagination.Pages.Single(page => page.IncludesRepeatedHeader);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfTables = RenderedTables(view.Document);
        var tableSections = RenderedTableSections(view.Document);
        wpfTables.Should().HaveCount(pagination.Pages.Count);
        tableSections.Should().HaveCount(pagination.Pages.Count);
        tableSections[0].BreakPageBefore.Should().BeFalse();
        tableSections[1].BreakPageBefore.Should().BeTrue();
        wpfTables[0].RowGroups.SelectMany(group => group.Rows).Should().HaveCount(5);
        wpfTables[1].RowGroups.SelectMany(group => group.Rows).Should().HaveCount(5);
        wpfTables[1].RowGroups[0].Rows[1].Cells[0].Padding.Top.Should().Be(0,
            "an exact-height row keeps its vertical cell margin inside the fixed row box");
        CellContentStack(wpfTables[1].RowGroups[0].Rows[1].Cells[0]).Margin.Top.Should().BeApproximately(
            (modelTable.Rows[5].Cells[0].Margins ?? modelTable.DefaultCellMargins!).TopPt * (96.0 / 72.0),
            0.001,
            "a page segment honours the authored tcMar exactly like an unsplit flow table");
        wpfTables.Should().OnlyContain(table => table.CellSpacing == 0,
            "Word collapses cell borders unless w:tblCellSpacing is authored, on every page segment");
        CellContentStack(wpfTables[1].RowGroups[0].Rows[1].Cells[0]).RenderTransform
            .Should().BeSameAs(System.Windows.Media.Transform.Identity,
                "the no-cell-spacing pagination control keeps its existing content baseline");
        // Word pitches these 54pt exact rows at 74.6px (authored height + 2pt top margin); FlowDocument
        // adds ~1 DIP of grid line around the host.
        var bodyHost = (System.Windows.Controls.Grid)CellContentStack(wpfTables[1].RowGroups[0].Rows[1].Cells[0]).Parent;
        (bodyHost.Height + 1).Should().BeApproximately(74.6, 0.5);

        var renderedRows = wpfTables.SelectMany(table => table.RowGroups.SelectMany(group => group.Rows)).ToList();
        renderedRows.Should().HaveCount(modelTable.Rows.Count + repeatedPage.RepeatedHeaderRowIndexes.Count);
        var secondPageRows = wpfTables[1].RowGroups.SelectMany(group => group.Rows).ToList();
        RenderedRowText(secondPageRows[0]).Should().Contain("Step");
        RenderedRowText(secondPageRows[0]).Should().Contain("Pagination evidence");
        RenderedRowText(secondPageRows[1]).Should().Contain("Row 5");

        view.CommitToModel();

        var committedTable = view.Model.Blocks.OfType<Table>().Single();
        committedTable.Rows.Should().HaveCount(modelTable.Rows.Count);
        committedTable.Rows[0].Cells.Select(cell => cell.PlainText)
            .Should().Equal(modelTable.Rows[0].Cells.Select(cell => cell.PlainText));
        committedTable.Rows.Select(row => row.HeightPt)
            .Should().Equal(modelTable.Rows.Select(row => row.HeightPt));
        committedTable.Rows.Select(row => row.HeightRule)
            .Should().Equal(modelTable.Rows.Select(row => row.HeightRule));
        committedTable.Rows.Select(row => row.AllowBreakAcrossPages)
            .Should().Equal(modelTable.Rows.Select(row => row.AllowBreakAcrossPages));
    }

    // Regression for freew-table-pagination F2: a repeated-header render row (page 2+ of a paginated
    // table) is a second, independent visual copy of the header. ReadTable already discards this row's
    // content on every commit (TableRepeatHeader_RenderedRows_DoNotRoundTripIntoModel above), so a plain
    // click-and-type into the visible duplicate used to silently vanish at the next CommitToModel. The
    // fix hosts the repeated row's paragraphs inside a nested, IsReadOnly RichTextBox -- the same idiom
    // BuildCellContentHost already uses for bordered/rotated/vertically-aligned cells -- instead of
    // adding the Paragraph blocks directly to the WpfTableCell. A direct Paragraph child is part of the
    // outer RichTextBox's own editable text stream (the outer RichTextBox places its caret straight into
    // it and native typing mutates it); a Paragraph hosted inside a nested IsReadOnly RichTextBox is not
    // -- WPF refuses all edits to that inner document. This asserts the actual rendered structure the fix
    // changes, rather than a substring of some output.
    //
    // The header row here deliberately has NO explicit row height/rule, NO per-cell Borders override,
    // default (Top) vertical alignment and horizontal text -- i.e. it is the "plain" shape that takes the
    // final fallback branch in AppendRenderedRow (BuildCellContentHost only runs for an explicit row
    // height, a per-cell border plan, rotated text, or non-Top alignment; none apply here). This is the
    // one shape F2 actually reaches -- FreeWVisualEvidenceDocumentFactory.BuildTablePaginationRepeatHeaderDocument
    // is NOT usable for this test because its header cells set both an Exact row height and a per-cell
    // Borders override, both of which already route through BuildCellContentHost's nested-RichTextBox
    // rendering for a different reason, masking the bug this test targets.
    [StaFact]
    public void TableRepeatHeader_RenderedRowContent_IsHostedInAReadOnlyNestedEditor()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Page.WidthPt = 612;
        doc.Page.HeightPt = 300;
        doc.Page.MarginLeftPt = 36;
        doc.Page.MarginRightPt = 36;
        doc.Page.MarginTopPt = 36;
        doc.Page.MarginBottomPt = 36;
        doc.Blocks.Clear();

        var table = Table.Create(17, 1);
        table.Formatting = new TableFormatting { HeaderRow = true, RepeatHeaderRow = true };
        table.ColumnWidthsPt.Add(300);
        table.Rows[0].Cells[0] = new FreeW.Core.Model.TableCell("Plain Header Label");
        for (var i = 1; i < table.Rows.Count; i++)
            table.Rows[i].Cells[0] = new FreeW.Core.Model.TableCell($"Body row {i}");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfTables = RenderedTables(view.Document);
        wpfTables.Should().HaveCountGreaterThan(1,
            "the table must actually paginate onto a second page for this test to exercise a repeated header");
        var secondPageRows = wpfTables[1].RowGroups.SelectMany(group => group.Rows).ToList();
        var repeatedHeaderRow = secondPageRows[0];
        RenderedRowText(repeatedHeaderRow).Should().Contain("Plain Header Label",
            "the test must be inspecting the duplicate render-only header row, not some other row");
        var repeatedHeaderCell = repeatedHeaderRow.Cells[0];

        repeatedHeaderCell.Blocks.OfType<System.Windows.Documents.Paragraph>().Should().BeEmpty(
            "the repeated header's paragraphs must not be direct children of the outer, editable RichTextBox");
        var nestedEditor = repeatedHeaderCell.Blocks.OfType<BlockUIContainer>()
            .Select(container => container.Child).OfType<RichTextBox>().ToList();
        nestedEditor.Should().ContainSingle(
            "the repeated header's content must be hosted in one isolated nested editor");
        nestedEditor[0].IsReadOnly.Should().BeTrue(
            "the nested editor hosting the repeated header must refuse edits");

        // Sibling no-regression: the real page-1 header row is untouched -- its paragraph is still a
        // direct child of the outer document, so editing the genuine header (not the duplicate) still
        // works exactly as it did before this fix.
        var firstPageRows = wpfTables[0].RowGroups.SelectMany(group => group.Rows).ToList();
        var realHeaderCell = firstPageRows[0].Cells[0];
        realHeaderCell.Blocks.OfType<System.Windows.Documents.Paragraph>().Should().NotBeEmpty(
            "the real header row must keep its paragraphs directly editable, unlike the repeated copy");
    }

    [StaFact]
    public void CenteredFixedWidthPaginatedTable_RendersWithWordLikeBlockMargin()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildTablePaginationRepeatHeaderDocument();
        var table = doc.Blocks.OfType<Table>().Single();
        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).First();
        var contentWidth = DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page).ContentWidthDip;
        var expected = (contentWidth - table.PreferredWidthPt!.Value * (96.0 / 72.0)) / 2;

        Assert.InRange(rendered.Margin.Left, expected - 0.01, expected + 0.01);
        Assert.InRange(rendered.Margin.Right, expected - 0.01, expected + 0.01);
    }

    [StaFact]
    public void CenteredFixedWidthFlowTable_UsesTheAuthoredWidthConstraint()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildComplexTableLayoutDocument();
        var sourceTable = doc.Blocks.OfType<Table>().Single();
        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).First();
        rendered.Margin.Left.Should().Be(0);
        rendered.Margin.Right.Should().Be(0);
        // Word's table width includes the authored cell spacing; WPF adds it on top of the columns,
        // so the rendered columns plus every gap must still equal the authored width.
        var spacingDip = sourceTable.CellSpacingPt!.Value * (96.0 / 72.0) * 2;
        rendered.CellSpacing.Should().BeApproximately(spacingDip, 0.001);
        (rendered.Columns.Sum(column => column.Width.Value) + spacingDip * (rendered.Columns.Count + 1)
                + rendered.BorderThickness.Left + rendered.BorderThickness.Right)
            .Should().BeApproximately(sourceTable.PreferredWidthPt!.Value * (96.0 / 72.0), 0.01);
        // A bordered cell keeps its tcMar inside the border chrome: the text starts the authored top
        // margin below the inner side of the cell's top border.
        var sourceCell = sourceTable.Rows[0].Cells[0];
        var renderedCell = rendered.RowGroups[0].Rows[0].Cells[0];
        var topBorderExtent = TableCellBorderVisualPlanner.StrokeExtentDip(
            TableCellBorderVisualPlanner.Build(sourceCell.Borders, 96.0 / 72.0).Edge(TableCellBorderVisualEdge.Top));
        renderedCell.Padding.Top.Should().Be(0);
        CellContentStack(renderedCell).Margin.Top.Should()
            .BeApproximately(sourceCell.Margins!.TopPt * (96.0 / 72.0) + topBorderExtent, 0.01);
        rendered.RowGroups[0].Rows[0].Cells[0].Background.Should().NotBeNull(
            "ordinary flow tables retain their existing WPF cell-surface ownership");
    }

    [StaFact]
    public void FloatingTablePlacement_UsesTheSharedPlacementContractAndSurvivesCommit()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var inline = Table.Create(1, 1);
        inline.PreferredWidthPt = 120;
        inline.ColumnWidthsPt.Add(120);
        var floating = Table.Create(1, 1);
        floating.PreferredWidthPt = 120;
        floating.ColumnWidthsPt.Add(120);
        floating.FloatingPosition = new TableFloatingPosition(
            HorizontalAnchor: TableHorizontalAnchor.Text,
            VerticalAnchor: TableVerticalAnchor.Text,
            HorizontalOffsetPt: 36,
            VerticalOffsetPt: 24,
            LeftFromTextPt: 3,
            RightFromTextPt: 4,
            TopFromTextPt: 5,
            BottomFromTextPt: 6);
        floating.FloatingTableAllowsOverlap = false;
        doc.Blocks.Add(inline);
        doc.Blocks.Add(floating);

        var view = new DocumentView();
        view.LoadModel(doc);
        var rendered = RenderedTables(view.Document);
        var figure = RenderedFloatingTableFigures(view.Document).Should().ContainSingle().Subject;
        var tablePlan = DocumentViewLayoutPlanner.BuildTableLayoutPlan(
            floating,
            page: doc.Page,
            firstPageLeadingContentHeightDip: DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(doc, 1));
        var metrics = DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page);
        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(
            doc.Page,
            DocumentViewLayoutKind.PrintLayout,
            metrics.PageWidthDip + 48);
        var expectedPlacement = DocumentViewLayoutPlanner.BuildFloatingTablePlacement(
            surface,
            DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(doc, 1),
            1,
            160,
            tablePlan.Pagination.Rows.Sum(row => row.EstimatedHeightDip),
            tablePlan.FloatingPosition!,
            surface.ContentLeftDip,
            metrics.ContentWidthDip);

        rendered.Should().HaveCount(2);
        rendered[0].Margin.Left.Should().Be(0);
        view.Document.Blocks.OfType<System.Windows.Documents.Table>()
            .Should().ContainSingle().Which.Should().BeSameAs(rendered[0]);
        rendered[1].Margin.Should().Be(new Thickness(0));
        figure.Width.Value.Should().BeApproximately(160, 0.01);
        figure.HorizontalAnchor.Should().Be(FigureHorizontalAnchor.PageLeft);
        figure.VerticalAnchor.Should().Be(FigureVerticalAnchor.PageTop);
        var expectedTextDistance = new Thickness(
            tablePlan.FloatingPosition!.LeftFromTextDip!.Value,
            tablePlan.FloatingPosition.TopFromTextDip!.Value,
            tablePlan.FloatingPosition.RightFromTextDip!.Value,
            tablePlan.FloatingPosition.BottomFromTextDip!.Value);
        figure.Margin.Should().Be(expectedTextDistance);
        figure.HorizontalOffset.Should().BeApproximately(
            expectedPlacement.XDip - surface.PageLeftDip - expectedTextDistance.Left,
            0.01);
        figure.VerticalOffset.Should().BeApproximately(
            expectedPlacement.YDip - surface.PageTopDip(expectedPlacement.AnchorPageIndex) - expectedTextDistance.Top,
            0.01);
        figure.WrapDirection.Should().Be(WrapDirection.Both);
        figure.CanDelayPlacement.Should().BeFalse();

        view.CommitToModel();
        var committed = view.Model.Blocks.OfType<Table>().Last();
        committed.FloatingPosition.Should().Be(floating.FloatingPosition);
        committed.FloatingTableAllowsOverlap.Should().BeFalse();
    }

    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void PageAnchoredFloatingTables_RespectOverlapWithoutChangingAuthoredPositions(bool allowsOverlap)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        for (var index = 0; index < 2; index++)
        {
            var table = Table.Create(1, 1);
            table.ColumnWidthsPt.Add(120);
            table.FloatingPosition = new TableFloatingPosition(
                HorizontalAnchor: TableHorizontalAnchor.Page,
                VerticalAnchor: TableVerticalAnchor.Page,
                HorizontalOffsetPt: 80,
                VerticalOffsetPt: 100);
            table.FloatingTableAllowsOverlap = allowsOverlap;
            doc.Blocks.Add(table);
        }

        var view = new DocumentView();
        view.LoadModel(doc);
        var figures = RenderedFloatingTableFigures(view.Document);
        figures.Should().HaveCount(2);
        if (allowsOverlap)
            figures[1].VerticalOffset.Should().BeApproximately(figures[0].VerticalOffset, 0.01);
        else
            figures[1].VerticalOffset.Should().BeGreaterThan(figures[0].VerticalOffset);

        view.CommitToModel();
        view.Model.Blocks.OfType<Table>().Select(table => table.FloatingPosition)
            .Distinct().Should().ContainSingle();
        view.Model.Blocks.OfType<Table>().Select(table => table.FloatingTableAllowsOverlap)
            .Should().Equal(allowsOverlap, allowsOverlap);
    }

    [StaFact]
    public void FloatingTableAllowOverlap_RemainsMetadataWithoutInventingFigureCollisionBehavior()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();

        foreach (var allowsOverlap in new[] { true, false })
        {
            var table = Table.Create(1, 1);
            table.PreferredWidthPt = 120;
            table.ColumnWidthsPt.Add(120);
            table.FloatingPosition = new TableFloatingPosition(
                HorizontalAnchor: TableHorizontalAnchor.Text,
                VerticalAnchor: TableVerticalAnchor.Text,
                LeftFromTextPt: 3,
                RightFromTextPt: 4,
                TopFromTextPt: 5,
                BottomFromTextPt: 6);
            table.FloatingTableAllowsOverlap = allowsOverlap;
            doc.Blocks.Add(table);
        }

        var view = new DocumentView();
        view.LoadModel(doc);
        var figures = RenderedFloatingTableFigures(view.Document);

        figures.Should().HaveCount(2);
        figures.Select(figure => figure.Margin).Distinct().Should().ContainSingle();
        figures.Should().OnlyContain(figure =>
            figure.WrapDirection == WrapDirection.Both && !figure.CanDelayPlacement);

        view.CommitToModel();
        view.Model.Blocks.OfType<Table>()
            .Select(table => table.FloatingTableAllowsOverlap)
            .Should().Equal(true, false);
    }

    [StaFact]
    public void LeftAlignedPreferredWidthFlowTable_ReservesTrailingWidth()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        table.PreferredWidthPt = 460;
        table.Alignment = TableAlignment.Left;
        table.ColumnWidthsPt.AddRange([230.0, 230.0]);
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        var contentWidth = DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page).ContentWidthDip;
        var expectedTrailing = contentWidth - 460 * (96.0 / 72.0);
        rendered.Margin.Left.Should().Be(0);
        rendered.Margin.Right.Should().BeApproximately(expectedTrailing, 0.01);
        rendered.RowGroups[0].Rows[0].Cells[0].Padding.Top.Should().Be(0);
        rendered.RowGroups[0].Rows[0].Cells[0].Padding.Bottom.Should().Be(0);
    }

    [StaFact]
    public void ContentAutoFitFlowTable_UsesMeasuredColumnWidthsAndTrailingReservation()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(2, 2);
        table.AutoFit = AutoFitMode.Contents;
        table.Rows[0].Cells[0] = new FreeW.Core.Model.TableCell("Tiny");
        table.Rows[0].Cells[1] = new FreeW.Core.Model.TableCell("A substantially longer cell value");
        table.Rows[1].Cells[0] = new FreeW.Core.Model.TableCell("X");
        table.Rows[1].Cells[1] = new FreeW.Core.Model.TableCell("Y");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        rendered.Margin.Right.Should().BeGreaterThan(0);
        rendered.Columns.Should().HaveCount(2);
        rendered.Columns[1].Width.Value.Should().BeGreaterThan(rendered.Columns[0].Width.Value);
        rendered.Columns.Sum(column => column.Width.Value)
            .Should().BeApproximately(
                DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page).ContentWidthDip - rendered.Margin.Right,
                0.01);
    }

    [StaFact]
    public void ContentAutoFitFlowTable_UsesAuthoredWidthAsMeasuredDistributionTarget()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(2, 3);
        table.AutoFit = AutoFitMode.Contents;
        table.PreferredWidthPt = 360;
        table.ColumnWidthsPt.AddRange([120.0, 120.0, 120.0]);
        table.Rows[0].Cells[0] = new FreeW.Core.Model.TableCell("Left:double-blue");
        table.Rows[0].Cells[1] = new FreeW.Core.Model.TableCell("Dashed-green");
        table.Rows[0].Cells[2] = new FreeW.Core.Model.TableCell("Thick");
        table.Rows[1].Cells[0] = new FreeW.Core.Model.TableCell("Top:thick-red");
        table.Rows[1].Cells[1] = new FreeW.Core.Model.TableCell("borders");
        table.Rows[1].Cells[2] = new FreeW.Core.Model.TableCell("gray");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        rendered.Columns.Should().HaveCount(3);
        rendered.Columns[0].Width.Value.Should().BeGreaterThan(rendered.Columns[2].Width.Value);
        rendered.Columns[1].Width.Value.Should().BeGreaterThan(rendered.Columns[2].Width.Value);
        rendered.Columns.Sum(column => column.Width.Value)
            .Should().BeApproximately(360 * (96.0 / 72.0), 0.01);
    }

    [StaFact]
    public void ContentAutoFitFlowTable_SatisfiesMergedCellContentWithinAuthoredWidth()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(3, 3);
        table.AutoFit = AutoFitMode.Contents;
        table.PreferredWidthPt = 360;
        table.ColumnWidthsPt.AddRange([120.0, 120.0, 120.0]);
        table.Rows[0].Cells.Clear();
        table.Rows[0].Cells.Add(new FreeW.Core.Model.TableCell("A long merged heading across two columns")
        {
            GridSpan = 2
        });
        table.Rows[0].Cells.Add(new FreeW.Core.Model.TableCell("C"));
        table.Rows[1].Cells[0] = new FreeW.Core.Model.TableCell("Wide first-column content");
        table.Rows[1].Cells[1] = new FreeW.Core.Model.TableCell("B");
        table.Rows[1].Cells[2] = new FreeW.Core.Model.TableCell("C");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        rendered.Columns.Should().HaveCount(3);
        rendered.Columns[0].Width.Value.Should().BeGreaterThan(rendered.Columns[1].Width.Value);
        rendered.Columns[1].Width.Value.Should().BeApproximately(rendered.Columns[2].Width.Value, 1,
            "the widest column in the merged span owns the unmet minimum");
        rendered.Columns.Sum(column => column.Width.Value)
            .Should().BeApproximately(360 * (96.0 / 72.0), 0.01);
    }

    [StaFact]
    public void ContentAutoFitFlowTable_WithIndent_DoesNotOverflowPastTheRightMargin()
    {
        // freew-wpf-contents-autofit-ignores-table-indent: an indented Contents-autofit table must be
        // sized into (content width - indent), not the full content width, or its right edge overflows
        // past the page's right margin. The authored column widths (400pt total) are deliberately wider
        // than (content width - indent) but narrower than the full (un-indented) content width, so this
        // test only passes if the indent was actually subtracted before the columns were scaled.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Contents;
        table.IndentFromLeftPt = 144; // 2in
        table.ColumnWidthsPt.AddRange([200.0, 200.0]); // 400pt authored total
        table.Rows[0].Cells[0] = new FreeW.Core.Model.TableCell("A");
        table.Rows[0].Cells[1] = new FreeW.Core.Model.TableCell("B");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        var contentWidth = DocumentViewLayoutPlanner.BuildPageMetrics(doc.Page).ContentWidthDip;
        var indentDip = table.IndentFromLeftPt.Value * (96.0 / 72.0);

        rendered.Margin.Left.Should().BeApproximately(indentDip, 0.01);
        var tableWidth = rendered.Columns.Sum(column => column.Width.Value);
        (rendered.Margin.Left + tableWidth).Should().BeLessThanOrEqualTo(contentWidth + 0.01,
            "an indented Contents-autofit table must not be sized to overflow past the page's right margin");
    }

    [StaFact]
    public void ContentAutoFitFlowTable_WithoutIndent_StillUsesTheFullContentWidthAsTarget()
    {
        // Sibling/regression check for the fix above: with no indent, the exact same authored column
        // widths (400pt, narrower than the full content width) must still reach their full authored
        // target -- the indent-aware change must not shrink an un-indented table's target width too.
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Contents;
        table.ColumnWidthsPt.AddRange([200.0, 200.0]); // 400pt authored total
        table.Rows[0].Cells[0] = new FreeW.Core.Model.TableCell("A");
        table.Rows[0].Cells[1] = new FreeW.Core.Model.TableCell("B");
        doc.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(doc);

        var rendered = RenderedTables(view.Document).Single();
        rendered.Margin.Left.Should().Be(0);
        rendered.Columns.Sum(column => column.Width.Value)
            .Should().BeApproximately(400 * (96.0 / 72.0), 0.01);
    }

    [StaFact]
    public void TablePagination_WithoutRepeatHeader_RendersPlannedPageBreakSegments()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildTablePaginationRepeatHeaderDocument();
        var modelTable = doc.Blocks.OfType<Table>().Single();
        modelTable.Formatting = modelTable.Formatting with { RepeatHeaderRow = false };
        var pagination = DocumentViewLayoutPlanner.BuildTablePaginationPlan(modelTable, doc.Page);

        var view = new DocumentView();
        view.LoadModel(doc);

        var wpfTables = RenderedTables(view.Document);
        var tableSections = RenderedTableSections(view.Document);
        wpfTables.Should().HaveCount(pagination.Pages.Count);
        tableSections.Should().HaveCount(pagination.Pages.Count);
        tableSections[1].BreakPageBefore.Should().BeTrue();
        var secondPageRows = wpfTables[1].RowGroups.SelectMany(group => group.Rows).ToList();
        secondPageRows.Should().HaveCount(4);
        RenderedRowText(secondPageRows[0]).Should().Contain("Row 5");
        RenderedRowText(secondPageRows[0]).Should().NotContain("Pagination evidence");

        view.CommitToModel();

        var committedTable = view.Model.Blocks.OfType<Table>().Single();
        committedTable.Rows.Should().HaveCount(modelTable.Rows.Count);
        committedTable.Formatting.RepeatHeaderRow.Should().BeFalse();
    }

    [StaFact]
    public void FloatingTableTextDistances_LeavePaginatedTablesOnTheExistingSectionPath()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildTablePageCompositionStressDocument();
        var sourceTable = doc.Blocks.OfType<Table>().Single();
        sourceTable.FloatingPosition = new TableFloatingPosition(
            HorizontalAnchor: TableHorizontalAnchor.Text,
            VerticalAnchor: TableVerticalAnchor.Text,
            LeftFromTextPt: 3,
            RightFromTextPt: 4,
            TopFromTextPt: 5,
            BottomFromTextPt: 6);
        sourceTable.FloatingTableAllowsOverlap = true;
        var pagination = DocumentViewLayoutPlanner.BuildTableLayoutPlans(doc).Single().Pagination;

        var view = new DocumentView();
        view.LoadModel(doc);

        RenderedFloatingTableFigures(view.Document).Should().BeEmpty();
        RenderedTableSections(view.Document).Should().HaveCount(pagination.Pages.Count);
        RenderedTables(view.Document).Should().OnlyContain(table =>
            table.Margin.Top == 0 && table.Margin.Bottom == 0);

        view.CommitToModel();
        var committed = view.Model.Blocks.OfType<Table>().Single();
        committed.FloatingPosition.Should().Be(sourceTable.FloatingPosition);
        committed.FloatingTableAllowsOverlap.Should().BeTrue();
    }

    [StaFact]
    public void TablePageCompositionStress_RendersWordLikePhysicalSegments()
    {
        var doc = FreeWVisualEvidenceDocumentFactory.BuildTablePageCompositionStressDocument();
        var sourceTable = doc.Blocks.OfType<Table>().Single();
        var pagination = DocumentViewLayoutPlanner.BuildTableLayoutPlans(doc).Single().Pagination;

        var view = new DocumentView();
        view.LoadModel(doc);

        var tables = RenderedTables(view.Document);
        var sections = RenderedTableSections(view.Document);
        tables.Should().HaveCount(3);
        tables.Count.Should().Be(pagination.Pages.Count);
        pagination.Pages[0].SourceRowIndexes.Should().Equal(0, 1, 2);
        pagination.Pages[1].SourceRowIndexes.Should().Equal(3, 4, 5, 6);
        pagination.Pages[2].SourceRowIndexes.Should().Equal(7, 8);
        sections.Should().HaveCount(3);
        sections.Select(section => section.BreakPageBefore).Should().Equal(false, true, true);
        sections.Should().OnlyContain(section =>
            section.Padding.Top == 0
            && section.Padding.Left == 0
            && section.Padding.Right == 0
            && section.Padding.Bottom == 0);

        // Every page segment is laid out exactly like the unsplit flow table (shared BuildTable code):
        // the authored spacing is the WPF CellSpacing (twice the per-cell value) plus the outer half
        // WPF omits at the table edge, and the grid gives that spacing back so the authored width holds.
        var spacingDip = sourceTable.CellSpacingPt!.Value * (96.0 / 72.0) * 2;
        tables.Should().OnlyContain(table =>
            Math.Abs(table.CellSpacing - spacingDip) < 0.001
            && Math.Abs(table.Padding.Left - spacingDip / 2) < 0.001
            && Math.Abs(table.Padding.Top - spacingDip / 2) < 0.001);
        tables.Select(table => table.Columns.Sum(column => column.Width.Value) + spacingDip * (table.Columns.Count + 1)
                + table.BorderThickness.Left + table.BorderThickness.Right)
            .Should().AllSatisfy(width => width.Should().BeApproximately(
                sourceTable.PreferredWidthPt!.Value * (96.0 / 72.0), 0.01));

        var pageRows = tables
            .Select(table => table.RowGroups.SelectMany(group => group.Rows).ToList())
            .ToList();
        pageRows.Select(rows => rows.Count).Should().Equal(3, 5, 3);
        var spacedCell = tables[1].RowGroups[0].Rows[1].Cells[0];
        spacedCell.Padding.Should().Be(new Thickness(0),
            "a bordered cell keeps its tcMar inside the border chrome, not as cell padding");
        spacedCell.Background.Should().NotBeNull(
            "page segments keep the ordinary WPF cell-surface ownership of flow tables");
        var resolvedMargins = sourceTable.Rows[3].Cells[0].Margins ?? sourceTable.DefaultCellMargins!;
        var borderPlan = TableCellBorderVisualPlanner.Build(sourceTable.Rows[3].Cells[0].Borders, 96.0 / 72.0);
        var contentStack = CellContentStack(spacedCell);
        contentStack.Margin.Left.Should().BeApproximately(
            Math.Max(0, resolvedMargins.LeftPt * (96.0 / 72.0) - 6.0)
                + TableCellBorderVisualPlanner.StrokeExtentDip(borderPlan.Edge(TableCellBorderVisualEdge.Left)),
            0.01,
            "the tcMar starts at the inner side of the cell border, less the inset WPF's cell hosts own");
        contentStack.Margin.Top.Should().BeApproximately(
            resolvedMargins.TopPt * (96.0 / 72.0)
                + TableCellBorderVisualPlanner.StrokeExtentDip(borderPlan.Edge(TableCellBorderVisualEdge.Top)),
            0.01);
        var exactRowHost = (System.Windows.Controls.Grid)contentStack.Parent;
        // Fitted to Word's rendering of this fixture: an exact body row pitches at the authored height
        // plus the cell's top margin plus the spacing gap (58pt + 2pt tcMar + 2 x 1.8pt = 84.3px).
        exactRowHost.Height.Should().BeApproximately(
            (sourceTable.Rows[3].HeightPt!.Value + resolvedMargins.TopPt) * (96.0 / 72.0), 0.01);
        (exactRowHost.Height + tables[1].CellSpacing).Should().BeApproximately(84.3, 0.6);
        var headerHost = (System.Windows.Controls.Grid)CellContentStack(tables[1].RowGroups[0].Rows[0].Cells[0]).Parent;
        (headerHost.Height + tables[1].CellSpacing).Should().BeApproximately(43, 0.6,
            "a w:tblHeader row keeps Word's unspaced 43px pitch in a spaced table");
        contentStack.ClipToBounds.Should().BeTrue("Word clips text that overflows an exact-height row");
        RenderedRowText(pageRows[0][0]).Should().Contain("Page area");
        RenderedRowText(pageRows[0][1]).Should().Contain("Segment 1");
        RenderedRowText(pageRows[0][2]).Should().Contain("Segment 2");
        RenderedRowText(pageRows[1][0]).Should().Contain("Page area");
        RenderedRowText(pageRows[1][1]).Should().Contain("Segment 3");
        RenderedRowText(pageRows[1][4]).Should().Contain("Segment 6");
        RenderedRowText(pageRows[2][0]).Should().Contain("Page area");
        RenderedRowText(pageRows[2][1]).Should().Contain("Segment 7");
        RenderedRowText(pageRows[2][2]).Should().Contain("Segment 8");
        pageRows[2].Select(RenderedRowText).Should().OnlyContain(text => !string.IsNullOrWhiteSpace(text));

        view.CommitToModel();
        view.Model.Blocks.OfType<Table>().Should().ContainSingle()
            .Which.Rows.Should().HaveCount(sourceTable.Rows.Count);
    }

    private static string RenderedRowText(System.Windows.Documents.TableRow row)
    {
        var text = row.Cells.SelectMany(RenderedCellParagraphs)
            .Select(paragraph => new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Trim());
        return string.Join(" ", text);
    }

    [StaFact]
    public void PageOnlyRender_KeepsInWordSolidusTogetherLikeWord_EditorTextUntouched()
    {
        static TextDocument SlashDocument()
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("column flow, and header/footer composition"));
            return document;
        }

        static string RenderedText(DocumentView view) => string.Concat(view.Document.Blocks
            .OfType<System.Windows.Documents.Paragraph>()
            .SelectMany(paragraph => paragraph.Inlines.OfType<System.Windows.Documents.Run>())
            .Select(run => run.Text));

        // A print/preview/fidelity render (no editor chrome) suppresses WPF's break after the solidus.
        var pageView = new DocumentView { RenderPageBreakMarkers = false };
        pageView.LoadModel(SlashDocument());
        RenderedText(pageView).Should().Be("column flow, and header/⁠footer composition");
        pageView.CommitToModel();
        pageView.Model.Paragraphs.Single().Runs.Single().Text
            .Should().Be("column flow, and header/footer composition", "the joiner is display-only");

        // The interactive editor never receives the joiner (no invisible caret stop), even on the same
        // thread right after a page-only render.
        var editor = new DocumentView();
        editor.LoadModel(SlashDocument());
        RenderedText(editor).Should().Be("column flow, and header/footer composition");
    }

    [StaFact]
    public void HiddenText_CollapsesInTheEditorAndSurvivesRoundTrip()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Visible A"));
        paragraph.Runs.Add(new Run("SECRET", RunFormatting.Default with
        {
            Hidden = true,
            FontSizePt = 17,
            ColorHex = "#123456",
        }));
        paragraph.Runs.Add(new Run("Visible B"));
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadModel(document);

        var renderedParagraph = view.Document.Blocks
            .OfType<System.Windows.Documents.Paragraph>()
            .Single();
        var renderedRuns = renderedParagraph.Inlines
            .OfType<System.Windows.Documents.Run>()
            .ToArray();
        var hidden = renderedRuns.Single(run => run.Text == "SECRET");
        hidden.FontSize.Should().Be(0.015);
        hidden.Foreground.Should().BeSameAs(System.Windows.Media.Brushes.Transparent);
        hidden.Background.Should().BeNull();
        hidden.TextDecorations.Should().BeNull();

        view.CommitToModel();

        var recovered = view.Model.Paragraphs.Single().Runs;
        recovered.Select(run => run.Text).Should().Equal("Visible A", "SECRET", "Visible B");
        recovered[1].Formatting.Hidden.Should().BeTrue();
        recovered[1].Formatting.FontSizePt.Should().Be(17);
        recovered[1].Formatting.ColorHex.Should().Be("#123456");
        recovered[0].Formatting.Hidden.Should().BeFalse();
        recovered[2].Formatting.Hidden.Should().BeFalse();
    }

    [StaFact]
    public void WebHiddenText_CollapsesOnlyInWebLayoutAndSurvivesRoundTrip()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Visible A"));
        paragraph.Runs.Add(new Run("WEB_ONLY", RunFormatting.Default with
        {
            WebHidden = true,
            FontSizePt = 16,
            ColorHex = "#345678",
        }));
        paragraph.Runs.Add(new Run("Visible B"));
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadModel(document);

        System.Windows.Documents.Run RenderedWebRun() => view.Document.Blocks
            .OfType<System.Windows.Documents.Paragraph>()
            .Single()
            .Inlines
            .OfType<System.Windows.Documents.Run>()
            .Single(run => run.Text == "WEB_ONLY");

        RenderedWebRun().FontSize.Should().BeGreaterThan(1);

        view.SetViewMode(DocumentViewMode.WebLayout);
        RenderedWebRun().FontSize.Should().Be(0.015);
        RenderedWebRun().Foreground.Should().BeSameAs(System.Windows.Media.Brushes.Transparent);

        view.SetViewMode(DocumentViewMode.Draft);
        RenderedWebRun().FontSize.Should().BeGreaterThan(1);
        RenderedWebRun().Foreground.Should().NotBeSameAs(System.Windows.Media.Brushes.Transparent);

        view.CommitToModel();
        var recovered = view.Model.Paragraphs.Single().Runs.Single(run => run.Text == "WEB_ONLY");
        recovered.Formatting.WebHidden.Should().BeTrue();
        recovered.Formatting.Hidden.Should().BeFalse();
        recovered.Formatting.FontSizePt.Should().Be(16);
        recovered.Formatting.ColorHex.Should().Be("#345678");
    }

    private static System.Windows.Controls.StackPanel CellContentStack(System.Windows.Documents.TableCell cell) =>
        cell.Blocks.OfType<BlockUIContainer>().Single().Child
            .Should().BeOfType<System.Windows.Controls.Grid>().Subject.Children
            .OfType<System.Windows.Controls.StackPanel>().Single();

    private static List<System.Windows.Documents.Table> RenderedTables(FlowDocument document)
    {
        static IEnumerable<System.Windows.Documents.Block> FlattenBlocks(BlockCollection blocks)
        {
            foreach (var block in blocks)
            {
                if (block is System.Windows.Documents.Section section)
                {
                    foreach (var nested in FlattenBlocks(section.Blocks))
                        yield return nested;
                }
                else if (block is System.Windows.Documents.Paragraph paragraph)
                {
                    foreach (var figure in paragraph.Inlines.OfType<Figure>())
                    {
                        foreach (var nested in FlattenBlocks(figure.Blocks))
                            yield return nested;
                    }
                }
                else
                {
                    yield return block;
                }
            }
        }

        return FlattenBlocks(document.Blocks)
            .OfType<System.Windows.Documents.Table>()
            .ToList();
    }

    private static List<Figure> RenderedFloatingTableFigures(FlowDocument document) =>
        document.Blocks
            .OfType<System.Windows.Documents.Paragraph>()
            .SelectMany(paragraph => paragraph.Inlines.OfType<Figure>())
            .Where(figure => figure.Blocks.OfType<System.Windows.Documents.Table>().Any())
            .ToList();

    private static List<System.Windows.Documents.Section> RenderedTableSections(FlowDocument document) =>
        document.Blocks
            .OfType<System.Windows.Documents.Section>()
            .Where(section => section.Blocks.OfType<System.Windows.Documents.Table>().Any())
            .ToList();

    private static IEnumerable<System.Windows.Documents.Paragraph> RenderedCellParagraphs(System.Windows.Documents.TableCell cell)
    {
        foreach (var paragraph in cell.Blocks.OfType<System.Windows.Documents.Paragraph>())
            yield return paragraph;

        foreach (var blockUi in cell.Blocks.OfType<BlockUIContainer>())
        {
            if (blockUi.Child is null)
                continue;

            foreach (var richTextBox in RichTextBoxes(blockUi.Child))
            {
                foreach (var paragraph in richTextBox.Document.Blocks.OfType<System.Windows.Documents.Paragraph>())
                    yield return paragraph;
            }
        }
    }

    private static IEnumerable<System.Windows.Controls.RichTextBox> RichTextBoxes(System.Windows.DependencyObject root)
    {
        if (root is System.Windows.Controls.RichTextBox richTextBox)
            yield return richTextBox;

        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            foreach (var nested in RichTextBoxes(child))
                yield return nested;
        }
    }

    // A valid 1x1 PNG so the WPF image decoder in BuildImageRun succeeds under test.
    private static byte[] OnePixelPng() => System.Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    // freew-fields-update F1: Ctrl+F11 ("Lock Field") must stop a complex field's live-resolving keywords
    // (DATE/TIME/PAGE/AUTHOR/FILENAME/NUMPAGES) from being recomputed on render and re-saved. AUTHOR is
    // used here (rather than DATE/TIME) because its live value (document.Properties.Author) is fully
    // deterministic, unlike DateTime.Now, so the test cannot flake on a clock/culture boundary.
    [StaFact]
    public void LockedComplexField_KeepsCachedValue_ThroughRenderAndCommit()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Properties.Author = "Live Author";
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Cached Author")
        {
            ComplexField = new ComplexField(
                " AUTHOR ",
                Sequence: new ComplexFieldSequenceMetadata(IsLocked: true))
        });
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadModel(document);

        // The render path (BuildComplexFieldRun -> ResolveComplexFieldText) must not have overwritten the
        // displayed text with the live document property while the field is locked.
        var rendered = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var renderedRun = rendered.Inlines.OfType<System.Windows.Documents.Run>().Single();
        renderedRun.Text.Should().Be("Cached Author");

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Text.Should().Be("Cached Author");
        recovered.ComplexField!.IsLocked.Should().BeTrue();
    }

    // Sibling/regression case: an *unlocked* AUTHOR field must keep resolving live on render and commit,
    // exactly as before this fix -- the lock check must not suppress recompute for the common case.
    [StaFact]
    public void UnlockedComplexField_StillResolvesLiveValue_ThroughRenderAndCommit()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Properties.Author = "Live Author";
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Cached Author")
        {
            ComplexField = new ComplexField(" AUTHOR ")
        });
        document.Blocks.Add(paragraph);

        var view = new DocumentView();
        view.LoadModel(document);

        var rendered = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var renderedRun = rendered.Inlines.OfType<System.Windows.Documents.Run>().Single();
        renderedRun.Text.Should().Be("Live Author");

        view.CommitToModel();
        var recovered = FirstRun(view.Model);
        recovered.Text.Should().Be("Live Author");
        recovered.ComplexField!.IsLocked.Should().BeFalse();
    }
}
