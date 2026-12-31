using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PageContentRenderModelBuilderTests
{
    private static readonly FakeTextMeasurer Measurer = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_PrintsColumnOrderAndHeadingsInSheetDirection(bool rightToLeft)
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.IsRightToLeft = rightToLeft;
        sheet.PrintHeadings = true;
        sheet.PrintGridlines = true;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A value"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("B value"));
        var layout = BuildFirstPage(workbook, sheet)!;
        var a = layout.Cells.Single(cell => cell.Row == 1 && cell.Column == 1);
        var b = layout.Cells.Single(cell => cell.Row == 1 && cell.Column == 2);
        var headingA = layout.ColumnHeadings.Single(heading => heading.Label == "A");
        var headingB = layout.ColumnHeadings.Single(heading => heading.Label == "B");
        a.Bounds.Left.Should().Be(headingA.Bounds.Left);
        b.Bounds.Left.Should().Be(headingB.Bounds.Left);
        (a.Bounds.Left > b.Bounds.Left).Should().Be(rightToLeft);
        (headingA.Bounds.Left > headingB.Bounds.Left).Should().Be(rightToLeft);
        var rowHeading = layout.RowHeadings.Single();
        (rowHeading.Bounds.Left >= layout.GridBounds.Right).Should().Be(rightToLeft);
        if (rightToLeft)
            rowHeading.Bounds.Right.Should().BeApproximately(layout.PrintableArea.Right, 0.001);
        layout.GridLines.Should().Contain(line => line.Start.X == a.Bounds.Left || line.Start.X == a.Bounds.Right);
    }

    [Fact]
    public void Build_RtlMergedCellsAndObjectsFollowTheirAnchorsWithoutFlippingContent()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PrintArea = GridRange.Parse("A1:D8", sheet.Id);
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Merged"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 1, 2)));
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Text = "Box", Width = 45, Height = 20
        });
        sheet.Pictures.Add(new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 5, 2), Kind = PictureKind.Image,
            ImageBytes = [1, 2, 3], ContentType = "image/png", Width = 35, Height = 20,
            FlipHorizontal = true
        });
        var ltr = BuildFirstPage(workbook, sheet)!;
        sheet.IsRightToLeft = true;
        var rtl = BuildFirstPage(workbook, sheet)!;
        double MirrorLeft(LayoutRect bounds) => rtl.GridBounds.Right - (bounds.Right - ltr.GridBounds.Left);
        var merged = rtl.Cells.Single(cell => cell.Row == 1 && cell.Column == 1);
        merged.Bounds.Left.Should().BeApproximately(MirrorLeft(ltr.Cells.Single(cell => cell.Row == 1 && cell.Column == 1).Bounds), 0.001);
        var box = rtl.TextBoxes.Should().ContainSingle().Subject;
        box.Bounds.Left.Should().BeApproximately(MirrorLeft(ltr.TextBoxes.Single().Bounds), 0.001);
        (box.TextBounds.Left - box.Bounds.Left).Should().BeApproximately(
            ltr.TextBoxes.Single().TextBounds.Left - ltr.TextBoxes.Single().Bounds.Left, 0.001);
        var picture = rtl.Pictures.Should().ContainSingle().Subject;
        picture.Bounds.Left.Should().BeApproximately(MirrorLeft(ltr.Pictures.Single().Bounds), 0.001);
        picture.FlipHorizontal.Should().BeTrue();
    }

    [Theory]
    [InlineData(WorksheetPageOrder.DownThenOver)]
    [InlineData(WorksheetPageOrder.OverThenDown)]
    public void Build_MultiPageGridUsesConfiguredOrderAndPageNumbers(WorksheetPageOrder order)
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PageOrder = order;
        sheet.PageHeader = new WorksheetHeaderFooter("", "Page &P of &N", "");
        var pages = new PagePaginationResult(
            [new PageAxisSegment(1, 2), new PageAxisSegment(3, 4)],
            [new PageAxisSegment(1, 2), new PageAxisSegment(3, 4)], 100);
        foreach (uint row in new uint[] { 1, 3 })
            foreach (uint col in new uint[] { 1, 3 })
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue($"{row},{col}"));

        for (var index = 0; index < 4; index++)
        {
            var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, index, Measurer)!;
            var row = order == WorksheetPageOrder.OverThenDown ? index / 2 : index % 2;
            var col = order == WorksheetPageOrder.OverThenDown ? index % 2 : index / 2;
            layout.Cells.Should().Contain(cell => cell.Text == $"{1 + row * 2},{1 + col * 2}");
            layout.HeaderRuns.Should().Contain(run => run.Text == $"Page {index + 1} of 4");
        }
    }

    [Fact]
    public void Build_ProducesCellBlocksWithText()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Hello"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(42));

        var layout = BuildFirstPage(workbook, sheet);

        layout.Should().NotBeNull();
        layout!.Cells.Should().Contain(c => c.Row == 1 && c.Column == 1 && c.Text == "Hello");
        layout.Cells.Should().Contain(c => c.Row == 2 && c.Column == 2 && c.Text == "42");
    }

    [Theory]
    [InlineData(WorksheetPrintErrorValue.Displayed, "#SPILL!")]
    [InlineData(WorksheetPrintErrorValue.Dash, "--")]
    [InlineData(WorksheetPrintErrorValue.NotAvailable, "#N/A")]
    [InlineData(WorksheetPrintErrorValue.Blank, "")]
    public void Build_PrintErrorPolicyDistinguishesErrorsFromText(WorksheetPrintErrorValue policy, string expected)
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PrintErrorValue = policy;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("#DIV/0!"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), ErrorValue.Spill);

        var layout = BuildFirstPage(workbook, sheet)!;
        layout.Cells.Should().Contain(cell => cell.Row == 1 && cell.Column == 1 && cell.Text == "#DIV/0!");
        layout.Cells.Where(cell => cell.Row == 1 && cell.Column == 2).Select(cell => cell.Text)
            .Should().Equal(expected.Length == 0 ? Array.Empty<string>() : [expected]);
    }

    [Fact]
    public void Build_NumberCellIsRightAlignedByGeneralAlignment()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(7));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("x"));

        var layout = BuildFirstPage(workbook, sheet);

        layout!.Cells.Single(c => c.Column == 1).Alignment.Should().Be(PageTextAlignment.Right);
        layout.Cells.Single(c => c.Column == 2).Alignment.Should().Be(PageTextAlignment.Left);
    }

    [Fact]
    public void Build_CellFillIsResolvedToPresentationRgb()
    {
        var (workbook, sheet) = CreateWorkbook();
        var style = new CellStyle { FillColor = new CellColor(10, 20, 30) };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new TextValue("filled"));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var layout = BuildFirstPage(workbook, sheet);

        var block = layout!.Cells.Single(c => c.Row == 1 && c.Column == 1);
        block.Fill.Should().Be(new PresentationRgb(10, 20, 30));
    }

    [Fact]
    public void Build_CellBordersAreResolvedPerEdge()
    {
        var (workbook, sheet) = CreateWorkbook();
        var style = new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Thin, new CellColor(1, 2, 3)),
            BorderBottom = new CellBorder(BorderStyle.Thick, new CellColor(4, 5, 6)),
        };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new TextValue("bordered"));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var layout = BuildFirstPage(workbook, sheet);

        var block = layout!.Cells.Single(c => c.Row == 1 && c.Column == 1);
        block.Borders.Top.Should().Be(new PageBorderEdge(BorderStyle.Thin, new PresentationRgb(1, 2, 3)));
        block.Borders.Bottom.Should().Be(new PageBorderEdge(BorderStyle.Thick, new PresentationRgb(4, 5, 6)));
        block.Borders.Left.IsVisible.Should().BeFalse();
        block.Borders.Right.IsVisible.Should().BeFalse();
    }

    [Fact]
    public void Build_FontReflectsStyle()
    {
        var (workbook, sheet) = CreateWorkbook();
        var style = new CellStyle
        {
            FontName = "Arial",
            FontSize = 14,
            Bold = true,
            Italic = true,
            FontColor = new CellColor(9, 8, 7),
        };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new TextValue("styled"));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var layout = BuildFirstPage(workbook, sheet);

        var font = layout!.Cells.Single(c => c.Row == 1 && c.Column == 1).Font;
        font.FontFamily.Should().Be("Arial");
        font.FontSize.Should().Be(14);
        font.Bold.Should().BeTrue();
        font.Italic.Should().BeTrue();
        font.Color.Should().Be(new PresentationRgb(9, 8, 7));
    }

    [Fact]
    public void Build_GridlinesToggle()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new TextValue("b"));

        sheet.PrintGridlines = false;
        BuildFirstPage(workbook, sheet)!.GridLines.Should().BeEmpty();

        sheet.PrintGridlines = true;
        var layout = BuildFirstPage(workbook, sheet)!;
        layout.GridLines.Should().NotBeEmpty();
        // 3 columns + 1 and 3 rows + 1 = 4 vertical + 4 horizontal lines.
        layout.GridLines.Should().HaveCount(8);
    }

    [Fact]
    public void Build_HeadingsToggle()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("b"));

        sheet.PrintHeadings = false;
        var noHeadings = BuildFirstPage(workbook, sheet)!;
        noHeadings.ColumnHeadings.Should().BeEmpty();
        noHeadings.RowHeadings.Should().BeEmpty();

        sheet.PrintHeadings = true;
        var headings = BuildFirstPage(workbook, sheet)!;
        headings.ColumnHeadings.Select(h => h.Label).Should().ContainInOrder("A", "B");
        headings.RowHeadings.Select(h => h.Label).Should().Contain("1");
    }

    [Fact]
    public void Build_MarginInsetIsAppliedToPrintableArea()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PaperSize = WorksheetPaperSize.Letter;
        sheet.PageOrientation = WorksheetPageOrientation.Portrait;
        sheet.PageMargins = new WorksheetPageMargins(1.0, 0.75, 0.5, 0.25);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));

        var layout = BuildFirstPage(workbook, sheet)!;

        const double dpi = 96.0;
        layout.PageBounds.Width.Should().BeApproximately(8.5 * dpi, 0.001);
        layout.PageBounds.Height.Should().BeApproximately(11.0 * dpi, 0.001);
        layout.PrintableArea.Left.Should().BeApproximately(1.0 * dpi, 0.001);
        layout.PrintableArea.Top.Should().BeApproximately(0.5 * dpi, 0.001);
        layout.PrintableArea.Right.Should().BeApproximately((8.5 - 0.75) * dpi, 0.001);
        layout.PrintableArea.Bottom.Should().BeApproximately((11.0 - 0.25) * dpi, 0.001);
    }

    [Fact]
    public void Build_LandscapeSwapsPageDimensions()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PaperSize = WorksheetPaperSize.Letter;
        sheet.PageOrientation = WorksheetPageOrientation.Landscape;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));

        var layout = BuildFirstPage(workbook, sheet)!;

        const double dpi = 96.0;
        layout.PageBounds.Width.Should().BeApproximately(11.0 * dpi, 0.001);
        layout.PageBounds.Height.Should().BeApproximately(8.5 * dpi, 0.001);
    }

    [Fact]
    public void Build_HeaderFooterTokensAreSubstituted()
    {
        var (workbook, sheet) = CreateWorkbook("Budget.xlsx");
        sheet.Name = "Sheet1";
        sheet.PageHeader = new WorksheetHeaderFooter("&F", "Page &P of &N", "&A");
        sheet.PageFooter = new WorksheetHeaderFooter("&D", "", "");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));

        var date = new DateTime(2026, 6, 16);
        var pagePlan = Paginate(sheet);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pagePlan, 0, Measurer, date)!;

        layout.HeaderRuns.Should().Contain(r => r.Text == "Budget.xlsx" && r.Alignment == PageTextAlignment.Left);
        layout.HeaderRuns.Should().Contain(r => r.Text == "Page 1 of 1" && r.Alignment == PageTextAlignment.Center);
        layout.HeaderRuns.Should().Contain(r => r.Text == "Sheet1" && r.Alignment == PageTextAlignment.Right);
        layout.FooterRuns.Should().Contain(r =>
            r.Text == date.ToString("d", System.Globalization.CultureInfo.CurrentCulture));
    }

    [Fact]
    public void Build_BracketedHeaderFooterTokensAreSubstituted()
    {
        var (workbook, sheet) = CreateWorkbook("Report.xlsx");
        sheet.Name = "Data";
        sheet.PageHeader = new WorksheetHeaderFooter("&[File]", "&[Page]/&[Pages]", "&[Tab]");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));

        var pagePlan = Paginate(sheet);
        var layout = PageContentRenderModelBuilder.Build(
            workbook, sheet, pagePlan, 0, Measurer, new DateTime(2026, 1, 1))!;

        layout.HeaderRuns.Select(r => r.Text).Should().Contain("Report.xlsx");
        layout.HeaderRuns.Select(r => r.Text).Should().Contain("1/1");
        layout.HeaderRuns.Select(r => r.Text).Should().Contain("Data");
    }

    [Fact]
    public void Build_PageNumberTokenReflectsLaterPage()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PaperSize = WorksheetPaperSize.A4;
        sheet.PageMargins = WorksheetPageMargins.Narrow;
        sheet.PageFooter = new WorksheetHeaderFooter("", "&P of &N", "");
        // Many rows so pagination produces multiple pages.
        for (uint row = 1; row <= 200; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));

        var pagePlan = Paginate(sheet);
        pagePlan.PageCount.Should().BeGreaterThan(1);

        var lastIndex = pagePlan.PageCount - 1;
        var layout = PageContentRenderModelBuilder.Build(
            workbook, sheet, pagePlan, lastIndex, Measurer, new DateTime(2026, 1, 1))!;

        layout.PageNumber.Should().Be(pagePlan.PageCount);
        layout.FooterRuns.Should().Contain(r => r.Text == $"{pagePlan.PageCount} of {pagePlan.PageCount}");
    }

    [Fact]
    public void Build_FirstPageNumberOffsetsPageNumbering()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.FirstPageNumber = 5;
        sheet.PageFooter = new WorksheetHeaderFooter("", "&P", "");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));

        var pagePlan = Paginate(sheet);
        var layout = PageContentRenderModelBuilder.Build(
            workbook, sheet, pagePlan, 0, Measurer, new DateTime(2026, 1, 1))!;

        layout.PageNumber.Should().Be(5);
        layout.FooterRuns.Should().Contain(r => r.Text == "5");
    }

    [Fact]
    public void Build_MergedCellEmittedOnceWithSpanningBounds()
    {
        var (workbook, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("merged"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 1, 3)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("below"));

        var layout = BuildFirstPage(workbook, sheet)!;

        var mergedBlocks = layout.Cells.Where(c => c.Row == 1 && c.Column >= 1 && c.Column <= 3).ToList();
        mergedBlocks.Should().ContainSingle();
        var block = mergedBlocks[0];
        block.Column.Should().Be(1);
        block.Text.Should().Be("merged");
        // The anchor block spans all three columns of the merge.
        block.Bounds.Width.Should().BeApproximately(layout.GridBounds.Width / 3 * 3, 0.001);
    }

    [Fact]
    public void Build_RtlMergedBordersUsePhysicalCellEdges()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.IsRightToLeft = true;
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Merged"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 1, 2)));
        sheet.SetStyleOnly(1, 1, workbook.RegisterStyle(new CellStyle
        {
            BorderLeft = new CellBorder(BorderStyle.Thin, new CellColor(220, 0, 0)),
            BorderRight = new CellBorder(BorderStyle.Thin, new CellColor(0, 0, 220))
        }));
        sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle
        {
            BorderLeft = new CellBorder(BorderStyle.Thin, new CellColor(0, 220, 0)),
            BorderRight = new CellBorder(BorderStyle.Thin, new CellColor(220, 220, 0))
        }));
        var block = BuildFirstPage(workbook, sheet)!.Cells.Single(c => c.Text == "Merged");
        var edges = block.BorderSegments!;
        edges.Should().HaveCount(2);
        edges.Should().Contain(e => e.Start.X == block.Bounds.Right && e.Edge.Color == new PresentationRgb(0, 0, 220));
        edges.Should().Contain(e => e.Start.X == block.Bounds.Left && e.Edge.Color == new PresentationRgb(0, 220, 0));
    }

    [Fact]
    public void Build_MergedBordersPreserveEachStyledPerimeterMember()
    {
        var (workbook, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Merged"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 2, 2)));
        sheet.GetCell(anchor)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Thin, new CellColor(220, 20, 20))
        });
        sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(20, 40, 220)),
            BorderLeft = new CellBorder(BorderStyle.Thick, CellColor.Black)
        }));
        sheet.SetStyleOnly(2, 2, workbook.RegisterStyle(new CellStyle
        {
            BorderBottom = new CellBorder(BorderStyle.Medium, CellColor.Black)
        }));

        var layout = BuildFirstPage(workbook, sheet)!;
        var block = layout.Cells.Single(c => c.Text == "Merged");
        var segments = block.BorderSegments!;
        segments.Should().HaveCount(3);
        segments.Should().Contain(s => s.Edge.Color == new PresentationRgb(220, 20, 20));
        segments.Should().Contain(s => s.Edge.Color == new PresentationRgb(20, 40, 220) && s.Edge.Style == BorderStyle.Thick);
        segments.Should().Contain(s => s.Edge.Style == BorderStyle.Medium);
        var painting = PrintPreviewInstructionBuilder.Build(layout);
        painting.Instructions.Count(i => i.Kind == PrintPreviewPaintKind.Line && i.Stroke == new PresentationRgb(20, 40, 220))
            .Should().Be(1);
    }

    [Fact]
    public void Build_MergedPerimeterUsesInheritedBordersForPopulatedCells()
    {
        var (workbook, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Merged"));
        sheet.GetCell(anchor)!.StyleId = workbook.RegisterStyle(new CellStyle { Bold = true });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("covered"));
        sheet.RowStyles[1] = workbook.RegisterStyle(new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(20, 40, 220))
        });
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 2, 2)));

        var segments = BuildFirstPage(workbook, sheet)!.Cells.Single(c => c.Text == "Merged").BorderSegments!;
        segments.Should().Contain(s => s.Edge.Style == BorderStyle.Thick &&
            s.Edge.Color == new PresentationRgb(20, 40, 220));
    }

    [Theory]
    [InlineData(BorderStyle.Dashed, 2)]
    [InlineData(BorderStyle.Dotted, 2)]
    [InlineData(BorderStyle.DashDot, 4)]
    [InlineData(BorderStyle.DashDotDot, 6)]
    [InlineData(BorderStyle.MediumDashed, 2)]
    [InlineData(BorderStyle.MediumDashDot, 4)]
    [InlineData(BorderStyle.MediumDashDotDot, 6)]
    [InlineData(BorderStyle.SlantDashDot, 4)]
    public void Preview_PreservesBorderDashPatterns(BorderStyle style, int segments)
    {
        var (workbook, sheet) = CreateWorkbook();
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Border"));
        sheet.GetCell(address)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            BorderTop = new CellBorder(style, new CellColor(220, 20, 20))
        });
        var layout = BuildFirstPage(workbook, sheet)!;
        var line = PrintPreviewInstructionBuilder.Build(layout).Instructions.Single(i =>
            i.Kind == PrintPreviewPaintKind.Line && i.Stroke == new PresentationRgb(220, 20, 20));
        line.StrokeDash.Should().NotBeNull();
        line.StrokeDash!.Count.Should().Be(segments);
        line.StrokeThickness.Should().Be(style is BorderStyle.MediumDashed or BorderStyle.MediumDashDot
            or BorderStyle.MediumDashDotDot or BorderStyle.SlantDashDot ? 2 : 1);
    }

    [Fact]
    public void Preview_DoubleBorderDrawsTwoParallelLines()
    {
        var (workbook, sheet) = CreateWorkbook();
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Border"));
        sheet.GetCell(address)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Double, new CellColor(220, 20, 20))
        });
        var lines = PrintPreviewInstructionBuilder.Build(BuildFirstPage(workbook, sheet)!).Instructions
            .Where(i => i.Kind == PrintPreviewPaintKind.Line && i.Stroke == new PresentationRgb(220, 20, 20)).ToList();
        lines.Should().HaveCount(2);
        lines.Select(i => i.Y1).Distinct().Should().HaveCount(2);
    }

    [Fact]
    public void DefaultPrintRangeIncludesFullMergedExtent()
    {
        var (_, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 2, 2);
        var end = new CellAddress(sheet.Id, 5, 6);
        sheet.SetCell(anchor, new TextValue("Heading"));
        sheet.AddMergedRegion(new GridRange(anchor, end));

        var range = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, sheet.GetUsedRange());
        range!.Value.Start.Should().Be(anchor);
        range.Value.End.Should().Be(end);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_DiagonalBordersSpanTheFullCellOrMerge(bool merge)
    {
        var (workbook, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Diagonal"));
        sheet.GetCell(anchor)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            BorderDiagonalDown = new CellBorder(BorderStyle.Thin, new CellColor(220, 20, 20)),
            BorderDiagonalUp = new CellBorder(BorderStyle.Thin, new CellColor(20, 40, 220))
        });
        if (merge)
            sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 2, 2)));

        var layout = BuildFirstPage(workbook, sheet)!;
        var block = layout.Cells.Single(c => c.Text == "Diagonal");
        block.DiagonalBorders.Should().HaveCount(2);
        block.DiagonalBorders[0].Start.Should().Be(new LayoutPoint(block.Bounds.Left, block.Bounds.Top));
        block.DiagonalBorders[0].End.Should().Be(new LayoutPoint(block.Bounds.Right, block.Bounds.Bottom));
        block.DiagonalBorders[1].Start.Should().Be(new LayoutPoint(block.Bounds.Left, block.Bounds.Bottom));
        PrintPreviewInstructionBuilder.Build(layout).Instructions.Count(i =>
            i.Kind == PrintPreviewPaintKind.Line && i.Stroke == new PresentationRgb(220, 20, 20)).Should().Be(1);
    }

    [Fact]
    public void Build_ConditionalDiagonalBordersOverrideTheMatchingDirection()
    {
        var (workbook, sheet) = CreateWorkbook();
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new NumberValue(10));
        sheet.GetCell(address)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            BorderDiagonalUp = new CellBorder(BorderStyle.Thin, new CellColor(20, 40, 220))
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "1",
            AppliesTo = new GridRange(address, address),
            FormatIfTrue = new CellStyle { BorderDiagonalDown = new CellBorder(BorderStyle.Thin, new CellColor(220, 20, 20)) }
        });

        var block = BuildFirstPage(workbook, sheet)!.Cells.Single(c => c.DiagonalBorders.Count == 2);
        block.DiagonalBorders[0].Edge.Color.Should().Be(new PresentationRgb(220, 20, 20));
        block.DiagonalBorders[1].Edge.Color.Should().Be(new PresentationRgb(20, 40, 220));
    }

    [Fact]
    public void Build_MergeClippedByPrintArea_UsesOriginalAnchorContentAndStyle()
    {
        var (workbook, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var styleId = workbook.RegisterStyle(new CellStyle { FillColor = new CellColor(10, 20, 30) });
        sheet.SetCell(anchor, new TextValue("Merged heading"));
        sheet.GetCell(anchor)!.StyleId = styleId;
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 3, 3)));
        sheet.PrintArea = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 3));

        var layout = BuildFirstPage(workbook, sheet)!;

        var block = layout.Cells.Should().ContainSingle(c => c.Text == "Merged heading").Subject;
        block.Row.Should().Be(2);
        block.Column.Should().Be(2);
        block.Fill.Should().Be(new PresentationRgb(10, 20, 30));
        layout.Cells.Should().ContainSingle();
    }

    [Fact]
    public void Build_HiddenMergeAnchor_UsesFirstVisibleMember()
    {
        var (workbook, sheet) = CreateWorkbook();
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Hidden anchor"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 3, 3)));
        sheet.PrintArea = new GridRange(anchor, new CellAddress(sheet.Id, 3, 3));
        sheet.HiddenRows.Add(1);
        sheet.HiddenCols.Add(1);

        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        var layout = context.BuildPage(0)!;

        var block = layout.Cells.Should().ContainSingle(c => c.Text == "Hidden anchor").Subject;
        block.Row.Should().Be(2);
        block.Column.Should().Be(2);
    }

    [Fact]
    public void Build_PrintErrorValueBlankReplacesErrors()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PrintErrorValue = WorksheetPrintErrorValue.Blank;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new ErrorValue("#DIV/0!"));

        var layout = BuildFirstPage(workbook, sheet)!;

        layout.Cells.Should().NotContain(c => c.Text == "#DIV/0!");
    }

    [Fact]
    public void Build_PrintErrorValueDashReplacesErrors()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PrintErrorValue = WorksheetPrintErrorValue.Dash;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new ErrorValue("#REF!"));

        var layout = BuildFirstPage(workbook, sheet)!;

        layout.Cells.Single(c => c.Row == 1 && c.Column == 1).Text.Should().Be("--");
    }

    [Fact]
    public void Build_TextOriginIsVerticallyCentered()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Hi"));

        var layout = BuildFirstPage(workbook, sheet)!;

        var block = layout.Cells.Single(c => c.Row == 1 && c.Column == 1);
        // x origin is the cell left + 2px inset (mirrors the desktop renderer).
        block.TextOrigin.X.Should().BeApproximately(block.Bounds.Left + 2, 0.001);
        // y origin is centered inside the cell, so strictly inside its vertical bounds.
        block.TextOrigin.Y.Should().BeGreaterThanOrEqualTo(block.Bounds.Top);
        block.TextOrigin.Y.Should().BeLessThan(block.Bounds.Bottom);
    }

    [Fact]
    public void Build_IncludesTextBoxBlocksFromSharedPlanner()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("Anchor"));
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 2),
            Text = "Printable note",
            Width = 96,
            Height = 42,
            FillColor = new CellColor(200, 220, 240),
            OutlineColor = new CellColor(20, 70, 120)
        });

        var layout = BuildFirstPage(workbook, sheet)!;

        var block = layout.TextBoxes.Should().ContainSingle().Subject;
        block.Text.Should().Be("Printable note");
        block.Fill.Should().Be(new PresentationRgb(200, 220, 240));
        block.Outline.Should().Be(new PresentationRgb(20, 70, 120));
        block.TextBounds.Left.Should().BeApproximately(block.Bounds.Left + PageTextBoxLayoutPlanner.TextInset, 0.001);
        block.TextBounds.Top.Should().BeApproximately(block.Bounds.Top + PageTextBoxLayoutPlanner.TextInset, 0.001);
    }

    [Fact]
    public void Build_IncludesVisibleChartBlocksWithSelectableTextOverlays()
    {
        var (workbook, sheet) = CreateWorkbook();
        PopulateChartSource(sheet);
        sheet.PrintArea = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 20, 8));
        var chart = CreatePrintedChart(sheet, "Printable chart title", left: 24, top: 24);
        chart.XAxisTitle = "Printable month axis";
        chart.YAxisTitle = "Printable sales axis";
        chart.ChartAreaFillColor = new CellColor(245, 250, 255);
        chart.ChartAreaBorderColor = new CellColor(20, 70, 120);
        sheet.Charts.Add(chart);

        var layout = BuildFirstPage(workbook, sheet)!;

        var block = layout.Charts.Should().ContainSingle().Subject;
        block.Id.Should().Be(chart.Id);
        block.Fill.Should().Be(new PresentationRgb(245, 250, 255));
        block.Outline.Should().Be(new PresentationRgb(20, 70, 120));
        // Chart anchors and the printed grid both measure a column as Excel does (width*7+5 px), so the
        // chart's anchor offset of 24 px lands 24 px into the grid on both axes.
        var expectedGridLeftOffset = 24.0;
        block.Bounds.Left.Should().BeApproximately(layout.GridBounds.Left + expectedGridLeftOffset, 0.001);
        block.Bounds.Top.Should().BeApproximately(layout.GridBounds.Top + 24, 0.001);
        block.TextOverlays.Select(overlay => overlay.Text).Should().Contain(
            ["Printable chart title", "Printable month axis", "Printable sales axis"]);
        block.TextOverlays.Single(overlay => overlay.Text == "Printable sales axis")
            .RotationDegrees.Should().Be(-90);
    }

    [Fact]
    public void Build_FiltersHiddenAndOffPageChartsAndClipsPartialCharts()
    {
        var (workbook, sheet) = CreateWorkbook();
        PopulateChartSource(sheet);
        sheet.PrintArea = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 20, 8));

        var visible = CreatePrintedChart(sheet, "Visible chart", left: 24, top: 24);
        var hidden = CreatePrintedChart(sheet, "Hidden chart", left: 24, top: 24);
        hidden.IsVisible = false;
        var nonPrinting = CreatePrintedChart(sheet, "Non-printing chart", left: 24, top: 24);
        nonPrinting.PrintObject = false;
        var offPage = CreatePrintedChart(sheet, "Off-page chart", left: 10000, top: 10000);
        // Straddles the right edge of A:H (8 default 64 px columns = 512 px).
        var clipped = CreatePrintedChart(sheet, "Clipped chart", left: 400, top: 24);
        sheet.Charts.Add(visible);
        sheet.Charts.Add(hidden);
        sheet.Charts.Add(nonPrinting);
        sheet.Charts.Add(offPage);
        sheet.Charts.Add(clipped);

        var layout = BuildFirstPage(workbook, sheet)!;

        layout.Charts.Select(chart => chart.Id).Should().Contain(visible.Id);
        layout.Charts.Select(chart => chart.Id).Should().Contain(clipped.Id);
        layout.Charts.Select(chart => chart.Id).Should().NotContain(hidden.Id);
        layout.Charts.Select(chart => chart.Id).Should().NotContain(nonPrinting.Id);
        nonPrinting.IsVisible.Should().BeTrue();
        layout.Charts.Select(chart => chart.Id).Should().NotContain(offPage.Id);
        layout.Charts.Single(chart => chart.Id == visible.Id).TextOverlays
            .Select(overlay => overlay.Text).Should().Contain("Visible chart");
        var partial = layout.Charts.Single(chart => chart.Id == clipped.Id);
        partial.BodyClip.Should().NotBeNull();
        partial.TextOverlays.Select(overlay => overlay.Text).Should().Contain("Clipped chart");
    }

    [Fact]
    public void Build_OutOfRangePageReturnsNull()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));
        var pagePlan = Paginate(sheet);

        PageContentRenderModelBuilder.Build(workbook, sheet, pagePlan, -1, Measurer).Should().BeNull();
        PageContentRenderModelBuilder.Build(workbook, sheet, pagePlan, pagePlan.PageCount, Measurer).Should().BeNull();
    }

    [Fact]
    public void Build_ShowFormulasEmitsFormulaText()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.ShowFormulas = true;
        var cell = Cell.FromFormula("A1+B1");
        cell.Value = new NumberValue(3);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var layout = BuildFirstPage(workbook, sheet)!;

        layout.Cells.Single(c => c.Row == 1 && c.Column == 1).Text.Should().Be("=A1+B1");
    }

    [Fact]
    public void Build_ShowZerosFalseBlanksZeroValuedCell()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.ShowZeros = false;
        // Give the cell a fill so the (now-empty) cell block is still emitted by the
        // "skip fully-blank cells" optimization, letting the test observe the blanked text.
        var style = new CellStyle { FillColor = new CellColor(10, 20, 30) };
        var styleId = workbook.RegisterStyle(style);
        var cell = Cell.FromValue(new NumberValue(0));
        cell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);

        var layout = BuildFirstPage(workbook, sheet)!;

        layout.Cells.Single(c => c.Row == 1 && c.Column == 1).Text.Should().BeEmpty();
    }

    [Fact]
    public void Build_ShowZerosTrueStillPrintsZeroValuedCell()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.ShowZeros = true;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(0));

        var layout = BuildFirstPage(workbook, sheet)!;

        layout.Cells.Single(c => c.Row == 1 && c.Column == 1).Text.Should().Be("0");
    }

    [Fact]
    public void Build_NullArguments_Throw()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("a"));
        var pagePlan = Paginate(sheet);

        var act1 = () => PageContentRenderModelBuilder.Build(null!, sheet, pagePlan, 0, Measurer);
        var act2 = () => PageContentRenderModelBuilder.Build(workbook, sheet, pagePlan, 0, null!);
        act1.Should().Throw<ArgumentNullException>();
        act2.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    /// Production-path wiring test: a sheet with tall rows (60px each) fits fewer rows per page than
    /// the same sheet with default rows (20px). PrintPreviewPaginationContext.TryCreate now calls the
    /// real-size Paginate overload, so page count must reflect the actual row heights.
    /// </summary>
    [Fact]
    public void TryCreate_TallRowsProduceMorePagesThanDefaultRows()
    {
        // Arrange: 60 rows of data — with default 20px rows all fit on 1 A4-narrow page (51 per page).
        // With 60px tall rows only ~17 rows fit per page, so 60 rows → 4 pages.
        const int rowCount = 60;
        const uint tallRowHeightPx = 60;

        var (workbook, sheetDefault) = CreateWorkbook();
        sheetDefault.PaperSize = WorksheetPaperSize.A4;
        sheetDefault.PageOrientation = WorksheetPageOrientation.Portrait;
        sheetDefault.PageMargins = WorksheetPageMargins.Narrow;
        // DefaultRowHeight stays at 20px (the Sheet default).
        for (uint r = 1; r <= rowCount; r++)
            sheetDefault.SetCell(new CellAddress(sheetDefault.Id, r, 1), new NumberValue(r));

        var (_, sheetTall) = CreateWorkbook();
        sheetTall.PaperSize = WorksheetPaperSize.A4;
        sheetTall.PageOrientation = WorksheetPageOrientation.Portrait;
        sheetTall.PageMargins = WorksheetPageMargins.Narrow;
        // All rows are 60px tall (3× the default).
        for (uint r = 1; r <= rowCount; r++)
        {
            sheetTall.RowHeights[r] = tallRowHeightPx;
            sheetTall.SetCell(new CellAddress(sheetTall.Id, r, 1), new NumberValue(r));
        }

        // Act: use PrintPreviewPaginationContext (the production path for the print preview).
        var defaultCreated = PrintPreviewPaginationContext.TryCreate(workbook, sheetDefault, Measurer, out var defaultCtx);
        var tallCreated = PrintPreviewPaginationContext.TryCreate(workbook, sheetTall, Measurer, out var tallCtx);

        // Assert: both contexts are valid, and tall rows produce more pages.
        defaultCreated.Should().BeTrue();
        tallCreated.Should().BeTrue();
        tallCtx.PageCount.Should().BeGreaterThan(defaultCtx.PageCount,
            "60px rows are 3× taller than default 20px rows so fewer rows fit per page and more pages are needed");
        // With 60px rows: ~17 rows/page → 60 rows → 4 pages (ceil(60/17)=4). Default: 1 page (60 < 51 is false → 2 pages actually).
        defaultCtx.PageCount.Should().Be(2, "60 rows at default 20px height: ~51 per page → 2 row pages");
        tallCtx.PageCount.Should().BeGreaterThanOrEqualTo(3, "60 rows at 60px height: ~17 per page → at least 3 row pages");
    }

    [Fact]
    public void HeaderFooterPreview_UsesWorkbookTheme()
    {
        var (workbook, sheet) = CreateWorkbook();
        workbook.Theme = WorkbookTheme.Office.WithFonts("Heading Test", "Body Test")
            .WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(40, 80, 120));
        sheet.PageHeader = new WorksheetHeaderFooter("", "&\"+\"Heading&K05+000Accent", "");
        var runs = BuildFirstPage(workbook, sheet)!.HeaderRuns.Single().FormattedRuns;
        runs[0].FontName.Should().Be("Heading Test");
        runs[1].Color.Should().Be(new FreeX.App.Presentation.ConditionalFormatting.PresentationRgb(40, 80, 120));
    }

    [Fact]
    public void HeaderFooterPreview_PreservesFormattedRunsAndScriptBaselines()
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.PageHeader = new WorksheetHeaderFooter("", "&BTitle&B &Xup&X &Ydown&Y &Uunder&U", "");
        var layout = BuildFirstPage(workbook, sheet)!;
        var spans = layout.HeaderRuns.Single().TextSpans!;
        var title = spans.Single(span => span.Text == "Title");
        var up = spans.Single(span => span.Text == "up");
        var down = spans.Single(span => span.Text == "down");
        title.Font.Bold.Should().BeTrue();
        up.Font.FontSize.Should().BeLessThan(title.Font.FontSize);
        up.Baseline.Should().BeLessThan(title.Baseline);
        down.Baseline.Should().BeGreaterThan(title.Baseline);
        spans.Single(span => span.Text == "under").Underline.Should().BeTrue();

        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        instructions.Single(i => i.Kind == PrintPreviewPaintKind.Text && i.Text == "Title").Font.Bold.Should().BeTrue();
        instructions.Single(i => i.Kind == PrintPreviewPaintKind.Text && i.Text == "up").Baseline.Should().Be(up.Baseline);
        instructions.Should().Contain(i => i.Kind == PrintPreviewPaintKind.Line && i.Stroke != null &&
            Math.Abs(i.X1 - spans.Single(span => span.Text == "under").X) < 0.001);
    }

    private static PageContentLayout? BuildFirstPage(Workbook workbook, Sheet sheet) =>
        PageContentRenderModelBuilder.Build(workbook, sheet, Paginate(sheet), 0, Measurer, new DateTime(2026, 1, 1));

    private static PagePaginationResult Paginate(Sheet sheet)
    {
        var printRange = sheet.PrintArea ?? sheet.GetUsedRange()
            ?? new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        return PagePaginationPlanner.Paginate(
            printRange,
            sheet.ScaleToFit,
            sheet.PrintTitleRows,
            sheet.PrintTitleColumns,
            sheet.PaperSize,
            sheet.PageOrientation,
            sheet.PageMargins,
            sheet.RowPageBreaks,
            sheet.ColumnPageBreaks);
    }

    private static (Workbook Workbook, Sheet Sheet) CreateWorkbook(string name = "Book1.xlsx")
    {
        var workbook = new Workbook { Name = name };
        var sheet = workbook.AddSheet("Sheet1");
        return (workbook, sheet);
    }

    private static void PopulateChartSource(Sheet sheet)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jan"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Feb"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(14));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Mar"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(11));
    }

    private static ChartModel CreatePrintedChart(Sheet sheet, string title, double left, double top) =>
        new()
        {
            Type = ChartType.Column,
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 4, 2)),
            Title = title,
            Left = left,
            Top = top,
            Width = 260,
            Height = 180,
        };
}
