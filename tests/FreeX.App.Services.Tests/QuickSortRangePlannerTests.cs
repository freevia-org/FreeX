using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class QuickSortRangePlannerTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void Create_UsesFirstTwoValueKindsToGuessHeader(bool firstText, bool secondText, bool hasHeader)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), firstText ? new TextValue("Zebra") : new NumberValue(30));
        sheet.SetCell(Address(sheet, 2, 1), secondText ? new TextValue("Apple") : new NumberValue(20));
        sheet.SetCell(Address(sheet, 3, 1), new NumberValue(10));

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 1));
        QuickSortRangePlanner.HasLikelyHeaderRow(sheet, range).Should().Be(hasHeader);
    }

    [Fact]
    public void Create_DoesNotTreatBlankSecondRowAsAHeaderSignal()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Zebra"));
        sheet.SetCell(Address(sheet, 3, 1), new NumberValue(10));
        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 1));
        QuickSortRangePlanner.Create(sheet, range, range.Start).Range.Should().Be(range);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void Create_ExcludesTextHeaderWhenFormattingDiffersFromData(bool firstBold, bool secondBold, bool thirdBold)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Name"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("Zoe"));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("Amy"));
        var bold = CellStyle.Default.Clone();
        bold.Bold = true;
        var boldId = workbook.RegisterStyle(bold);
        if (firstBold) sheet.GetCell(1, 1)!.StyleId = boldId;
        if (secondBold) sheet.GetCell(2, 1)!.StyleId = boldId;
        if (thirdBold) sheet.GetCell(3, 1)!.StyleId = boldId;

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 1));
        QuickSortRangePlanner.Create(sheet, range, range.Start).Range
            .Should().Be(new GridRange(Address(sheet, 2, 1), Address(sheet, 3, 1)));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    public void Create_DoesNotInferHeaderFromFormattingAfterTheSecondRow(bool firstBold, bool secondBold, bool thirdBold)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var bold = CellStyle.Default.Clone();
        bold.Bold = true;
        var boldId = workbook.RegisterStyle(bold);
        foreach (var (row, value, isBold) in new[] { (1u, "Zebra", firstBold), (2u, "Apple", secondBold), (3u, "Mango", thirdBold) })
        {
            sheet.SetCell(Address(sheet, row, 1), new TextValue(value));
            if (isBold) sheet.GetCell(row, 1)!.StyleId = boldId;
        }

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 1));
        QuickSortRangePlanner.Create(sheet, range, range.Start).Range.Should().Be(range);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Create_ExcludesNumericHeaderWhenFirstTwoFormatsDiffer(bool firstBold, bool secondBold)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var bold = CellStyle.Default.Clone();
        bold.Bold = true;
        var boldId = workbook.RegisterStyle(bold);
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(Address(sheet, row, 1), new NumberValue(40 - row * 10));
        if (firstBold) sheet.GetCell(1, 1)!.StyleId = boldId;
        if (secondBold) sheet.GetCell(2, 1)!.StyleId = boldId;

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 1));
        QuickSortRangePlanner.Create(sheet, range, range.Start).Range
            .Should().Be(new GridRange(Address(sheet, 2, 1), Address(sheet, 3, 1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_IncludesTextFirstRowWhenFormattingIsUniform(bool bold)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var style = CellStyle.Default.Clone();
        style.Bold = bold;
        var styleId = workbook.RegisterStyle(style);
        foreach (var (row, value) in new[] { (1u, "Name"), (2u, "Zoe"), (3u, "Amy") })
        {
            sheet.SetCell(Address(sheet, row, 1), new TextValue(value));
            sheet.GetCell(row, 1)!.StyleId = styleId;
        }

        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 1));
        QuickSortRangePlanner.Create(sheet, range, range.Start).Range.Should().Be(range);
    }

    [Fact]
    public void Create_ExpandsSingleCellCurrentRegionAndUsesActiveColumn()
    {
        var sheet = CreateSheetWithSalesList();
        var selectedCell = Address(sheet, 3, 2);

        var plan = QuickSortRangePlanner.Create(sheet, new GridRange(selectedCell, selectedCell), selectedCell);

        plan.Range.Should().Be(new GridRange(Address(sheet, 2, 1), Address(sheet, 4, 3)));
        plan.SortByColOffset.Should().Be(1);
    }

    [Fact]
    public void Create_PreservesExplicitSelectionAndUsesActiveColumnInsideRange()
    {
        var sheet = CreateSheetWithSalesList();
        var selectedRange = new GridRange(Address(sheet, 2, 1), Address(sheet, 4, 3));

        var plan = QuickSortRangePlanner.Create(sheet, selectedRange, Address(sheet, 2, 3));

        plan.Range.Should().Be(selectedRange);
        plan.SortByColOffset.Should().Be(2);
    }

    [Fact]
    public void Create_FallsBackToSelectedRangeStartWhenActiveCellIsOutsideSelection()
    {
        var sheet = CreateSheetWithSalesList();
        var selectedRange = new GridRange(Address(sheet, 2, 1), Address(sheet, 4, 3));

        var plan = QuickSortRangePlanner.Create(sheet, selectedRange, Address(sheet, 6, 2));

        plan.Range.Should().Be(selectedRange);
        plan.SortByColOffset.Should().Be(0);
    }

    [Fact]
    public void Create_DoesNotDropFirstRowWhenHeaderIsNotTextLike()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new NumberValue(10));
        sheet.SetCell(Address(sheet, 1, 2), new NumberValue(20));
        sheet.SetCell(Address(sheet, 2, 1), new NumberValue(30));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(40));
        var selectedCell = Address(sheet, 1, 2);

        var plan = QuickSortRangePlanner.Create(sheet, new GridRange(selectedCell, selectedCell), selectedCell);

        plan.Range.Should().Be(new GridRange(Address(sheet, 1, 1), Address(sheet, 2, 2)));
        plan.SortByColOffset.Should().Be(1);
    }

    [Fact]
    public void ResolveCandidateRange_ExpandsSingleCellSelectionToCurrentRegion()
    {
        var sheet = CreateSheetWithSalesList();
        var selectedCell = Address(sheet, 3, 2);

        var range = QuickSortRangePlanner.ResolveCandidateRange(
            sheet,
            new GridRange(selectedCell, selectedCell),
            selectedCell);

        range.Should().Be(new GridRange(Address(sheet, 1, 1), Address(sheet, 4, 3)));
    }

    [Fact]
    public void HasLikelyHeaderRow_DetectsTextHeadersWithBodyData()
    {
        var sheet = CreateSheetWithSalesList();

        QuickSortRangePlanner.HasLikelyHeaderRow(
                sheet,
                new GridRange(Address(sheet, 1, 1), Address(sheet, 4, 3)))
            .Should().BeTrue();
    }

    [Fact]
    public void HasLikelyHeaderRow_RejectsNumericFirstRows()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new NumberValue(10));
        sheet.SetCell(Address(sheet, 1, 2), new NumberValue(20));
        sheet.SetCell(Address(sheet, 2, 1), new NumberValue(30));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(40));

        QuickSortRangePlanner.HasLikelyHeaderRow(
                sheet,
                new GridRange(Address(sheet, 1, 1), Address(sheet, 2, 2)))
            .Should().BeFalse();
    }

    [Fact]
    public void HasLikelyHeaderRow_UsesStructuredTableHeaderMetadataForTextBody()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 2));
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 3,
            Name = "People",
            DisplayName = "People",
            Range = range,
            HeaderRowCount = 1
        });
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("First"));
        sheet.SetCell(Address(sheet, 1, 2), new TextValue("Last"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("Ada"));
        sheet.SetCell(Address(sheet, 2, 2), new TextValue("Lovelace"));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("Grace"));
        sheet.SetCell(Address(sheet, 3, 2), new TextValue("Hopper"));

        QuickSortRangePlanner.HasLikelyHeaderRow(sheet, range).Should().BeTrue();
    }

    [Fact]
    public void SourceOwnership_DelegatesHeaderInterpretationWithoutCellScanning()
    {
        var source = File.ReadAllText(RepositoryFileLocator.Find("src", "FreeX.App.Services", "QuickSortRangePlanner.cs"));

        source.Should().Contain("QuickAnalysisSelectionReader.HasSortHeaderRow(sheet, range)");
        source.Should().NotContain("for (var row =");
        source.Should().NotContain("for (var col =");
    }

    private static Sheet CreateSheetWithSalesList()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Name"));
        sheet.SetCell(Address(sheet, 1, 2), new TextValue("Score"));
        sheet.SetCell(Address(sheet, 1, 3), new TextValue("Team"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("Beth"));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(4));
        sheet.SetCell(Address(sheet, 2, 3), new TextValue("West"));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("Ada"));
        sheet.SetCell(Address(sheet, 3, 2), new NumberValue(2));
        sheet.SetCell(Address(sheet, 3, 3), new TextValue("East"));
        sheet.SetCell(Address(sheet, 4, 1), new TextValue("Cy"));
        sheet.SetCell(Address(sheet, 4, 2), new NumberValue(3));
        sheet.SetCell(Address(sheet, 4, 3), new TextValue("North"));
        return sheet;
    }

    [Fact]
    public void Create_SingleCellInTable_SortsTableBodyOnly_NotRowsBelowIt()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(Address(sheet, 1, 1), new TextValue("Item"));
        sheet.SetCell(Address(sheet, 1, 2), new TextValue("Qty"));
        sheet.SetCell(Address(sheet, 2, 1), new TextValue("Pear"));
        sheet.SetCell(Address(sheet, 2, 2), new NumberValue(3));
        sheet.SetCell(Address(sheet, 3, 1), new TextValue("Fig"));
        sheet.SetCell(Address(sheet, 3, 2), new NumberValue(7));
        sheet.SetCell(Address(sheet, 4, 1), new TextValue("Total"));
        sheet.SetCell(Address(sheet, 4, 2), Cell.FromFormula("SUM(B2:B3)"));
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Table1",
            DisplayName = "Table1",
            Range = new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 2)),
            Columns = { new StructuredTableColumnModel(1, "Item"), new StructuredTableColumnModel(2, "Qty") },
        });

        var plan = QuickSortRangePlanner.Create(sheet, new GridRange(Address(sheet, 2, 2), Address(sheet, 2, 2)), Address(sheet, 2, 2));

        plan.Range.Should().Be(new GridRange(Address(sheet, 2, 1), Address(sheet, 3, 2)));
        plan.SortByColOffset.Should().Be(1u);

        // The session first widens a single cell to its candidate range; that has to stay inside the table too.
        var candidate = QuickSortRangePlanner.ResolveCandidateRange(sheet, new GridRange(Address(sheet, 2, 2), Address(sheet, 2, 2)), Address(sheet, 2, 2));
        candidate.Should().Be(new GridRange(Address(sheet, 1, 1), Address(sheet, 3, 2)));
        QuickSortRangePlanner.Create(sheet, candidate, Address(sheet, 2, 2)).Range
            .Should().Be(new GridRange(Address(sheet, 2, 1), Address(sheet, 3, 2)));
    }

    private static CellAddress Address(Sheet sheet, uint row, uint col) =>
        new(sheet.Id, row, col);
}
