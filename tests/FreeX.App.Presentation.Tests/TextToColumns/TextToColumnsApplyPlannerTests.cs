using System.Diagnostics;
using FluentAssertions;
using FreeX.App.Presentation.TextToColumns;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.TextToColumns;

public sealed class TextToColumnsApplyPlannerTests
{
    [Theory]
    [InlineData(false, TextToColumnsColumnFormat.General)]
    [InlineData(true, TextToColumnsColumnFormat.General)]
    [InlineData(false, TextToColumnsColumnFormat.DateYMD)]
    [InlineData(true, TextToColumnsColumnFormat.DateYMD)]
    public void BuildSheetPlans_UsesWorkbookDateSystemForEveryGroupedSheet(bool use1904, TextToColumnsColumnFormat format)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("test") { Uses1904DateSystem = use1904 };
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var range = GridRange.Parse("A1:A1", first.Id);
        first.SetCell(range.Start, new TextValue("2024-01-02"));
        second.SetCell(new CellAddress(second.Id, 1, 1), new TextValue("2024-01-03"));
        var options = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",", ColumnFormats: [format]);

        var plans = TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [first.Id, second.Id], range, options);
        var epoch = use1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30);
        plans.Select(plan => plan.Edits.Single().NewCell.Value).Should().Equal(
            new DateTimeValue((new DateTime(2024, 1, 2) - epoch).TotalDays),
            new DateTimeValue((new DateTime(2024, 1, 3) - epoch).TotalDays));
    }

    [Fact]
    public void Date1904_SourcePreviewAndTimeOnlyValuesKeepTheirMeaning()
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("test") { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("Sheet");
        var range = GridRange.Parse("A1:A1", sheet.Id);
        sheet.SetCell(range.Start, new DateTimeValue(0));
        TextToColumnsApplyPlanner.ReadSourceTexts(sheet, range, uses1904DateSystem: true)
            .Should().Equal("1904-01-01");
        var options = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
            Destination: new CellAddress(sheet.Id, 1, 2));
        var plan = TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [sheet.Id], range, options).Single();
        plan.Edits.Single().NewCell.Value.Should().Be(new DateTimeValue(0));
        TextToColumnsValueConverter.ConvertValue("12:00", TextToColumnsColumnFormat.General, uses1904DateSystem: true)
            .Should().Be(new DateTimeValue(0.5));
    }

    [Fact]
    public void WholeColumnSelection_ReadsAndEditsThroughContentWithoutLosingRowOffsets()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, CellAddress.MaxRow, 2));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("East,1"));
        sheet.SetCell(new CellAddress(sheet.Id, 5, 2), new TextValue("West,2"));
        sheet.SetCell(new CellAddress(sheet.Id, 8, 4), new TextValue("unrelated"));

        TextToColumnsApplyPlanner.ReadSourceTexts(sheet, range)
            .Should().Equal("", "East,1", "", "", "West,2");
        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, ',');
        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 2, 3),
            new CellAddress(sheet.Id, 5, 2), new CellAddress(sheet.Id, 5, 3));
    }

    [Fact]
    public void ReadSourceTexts_EmptySheet_ReturnsNoRows()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 10, 1), new CellAddress(sheet.Id, CellAddress.MaxRow, 1));
        TextToColumnsApplyPlanner.ReadSourceTexts(sheet, range).Should().BeEmpty();
        TextToColumnsApplyPlanner.BuildEdits(sheet, range, ',').Should().BeEmpty();
    }

    [Fact]
    public void BuildEdits_SplitsTextFromFirstColumnAcrossColumns()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 3), new CellAddress(sheet.Id, 3, 3));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new TextValue("East, 42, Open"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new TextValue("West, 7, Closed"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, ',');

        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheet.Id, 2, 3),
            new CellAddress(sheet.Id, 2, 4),
            new CellAddress(sheet.Id, 2, 5),
            new CellAddress(sheet.Id, 3, 3),
            new CellAddress(sheet.Id, 3, 4),
            new CellAddress(sheet.Id, 3, 5));
        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new TextValue("East"),
            new NumberValue(42),
            new TextValue(" Open"),
            new TextValue("West"),
            new NumberValue(7),
            new TextValue(" Closed"));
    }

    [Fact]
    public void BuildEdits_IgnoresNonTextCellsInSourceColumn()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A;B"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, ';');

        edits.Should().HaveCount(2);
        edits[0].Address.Should().Be(new CellAddress(sheet.Id, 2, 1));
        edits[0].NewCell.Value.Should().Be(new TextValue("A"));
        edits[1].Address.Should().Be(new CellAddress(sheet.Id, 2, 2));
        edits[1].NewCell.Value.Should().Be(new TextValue("B"));
    }

    [Fact]
    public void BuildEdits_CarriesNonTextSourceRowsThroughWhenDestinationDiffersFromSource()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1));
        var destination = new CellAddress(sheet.Id, 1, 5);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("East,42"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(500));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("West,7"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, destination, ',');

        // Row 2 (a genuine Number, not delimited text) must still land at its destination row
        // instead of vanishing -- it just has nothing to split on, so it carries through whole.
        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheet.Id, 1, 5),
            new CellAddress(sheet.Id, 1, 6),
            new CellAddress(sheet.Id, 2, 5),
            new CellAddress(sheet.Id, 3, 5),
            new CellAddress(sheet.Id, 3, 6));
        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new TextValue("East"),
            new NumberValue(42),
            new NumberValue(500),
            new TextValue("West"),
            new NumberValue(7));
    }

    [Fact]
    public void BuildEdits_CanWriteSplitOutputToExplicitDestination()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 3, 1));
        var destination = new CellAddress(sheet.Id, 2, 6);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("East,42"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("West,7"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, destination, ',');

        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheet.Id, 2, 6),
            new CellAddress(sheet.Id, 2, 7),
            new CellAddress(sheet.Id, 3, 6),
            new CellAddress(sheet.Id, 3, 7));
        edits.Select(edit => edit.Address.Col).Should().NotContain(1u);
    }

    [Fact]
    public void BuildEdits_SplitsOnAnySelectedDelimiter()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("East,42;Open"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, ",;");

        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new TextValue("East"),
            new NumberValue(42),
            new TextValue("Open"));
    }

    [Fact]
    public void SplitText_DefaultsToCommaWhenDelimiterListIsEmpty()
    {
        TextToColumnsApplyPlanner.SplitText("A,B", "").Should().Equal("A", "B");
    }

    [Fact]
    public void SplitText_HonorsExcelTextQualifier()
    {
        TextToColumnsApplyPlanner.SplitText("\"Smith, John\",42,\"He said \"\"OK\"\"\"", ",", '"', false)
            .Should()
            .Equal("Smith, John", "42", "He said \"OK\"");
    }

    [Fact]
    public void SplitText_CanTreatConsecutiveDelimitersAsOne()
    {
        TextToColumnsApplyPlanner.SplitText("A,,B", ",", '"', true)
            .Should()
            .Equal("A", "B");

        TextToColumnsApplyPlanner.SplitText("A,,B", ",", '"', false)
            .Should()
            .Equal("A", "", "B");
    }

    [Fact]
    public void BuildEdits_UsesTextQualifierAndConsecutiveDelimiterOptions()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("\"Smith, John\",,42"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, ",", '"', true);

        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new TextValue("Smith, John"),
            new NumberValue(42));
    }

    [Fact]
    public void SplitFixedWidthText_UsesSortedUniqueBreakPositions()
    {
        TextToColumnsApplyPlanner.SplitFixedWidthText("East0042Open", [8, 4, 4])
            .Should()
            .Equal("East", "0042", "Open");
    }

    [Fact]
    public void BuildFixedWidthEdits_SplitsTextAcrossColumns()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 3), new CellAddress(sheet.Id, 2, 3));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new TextValue("East0042Open"));

        var edits = TextToColumnsApplyPlanner.BuildFixedWidthEdits(sheet, range, [4, 8]);

        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new TextValue("East"),
            new NumberValue(42),
            new TextValue("Open"));
    }

    [Fact]
    public void BuildEdits_AppliesTextAndSkipColumnFormats()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 1));
        var destination = new CellAddress(sheet.Id, 2, 5);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("00123,Skip Me,42"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(
            sheet,
            range,
            destination,
            ',',
            [
                TextToColumnsColumnFormat.Text,
                TextToColumnsColumnFormat.Skip,
                TextToColumnsColumnFormat.General
            ]);

        edits.Select(edit => edit.Address).Should().Equal(
            new CellAddress(sheet.Id, 2, 5),
            new CellAddress(sheet.Id, 2, 6));
        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new TextValue("00123"),
            new NumberValue(42));
    }

    [Fact]
    public void BuildEdits_UsesAdvancedNumberOptionsForGeneralColumns()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("1.234,50;42-"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(
            sheet,
            range,
            new CellAddress(sheet.Id, 2, 3),
            ";",
            advancedOptions: new TextToColumnsAdvancedOptions(",", ".", TrailingMinusNumbers: true));

        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new NumberValue(1234.50),
            new NumberValue(-42));
    }

    [Fact]
    public void BuildEdits_UsesCurrentCultureForGeneralNumbersWithInvariantFallback()
    {
        using var cultureScope = TestCultureScope.CurrentCulture("fr-FR");

        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("1,25;1.25;NaN;Infinity"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, range, new CellAddress(sheet.Id, 2, 3), ";");

        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new NumberValue(1.25),
            new NumberValue(1.25),
            new TextValue("NaN"),
            new TextValue("Infinity"));
    }

    [Fact]
    public void BuildEdits_UsesSelectedDateColumnFormat()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("31/12/2025,2026-01-15"));

        var edits = TextToColumnsApplyPlanner.BuildEdits(
            sheet,
            range,
            new CellAddress(sheet.Id, 2, 3),
            ",",
            [
                TextToColumnsColumnFormat.DateDMY,
                TextToColumnsColumnFormat.DateYMD
            ]);

        edits.Select(edit => edit.NewCell.Value).Should().Equal(
            new DateTimeValue(new DateTime(2025, 12, 31).ToOADate()),
            new DateTimeValue(new DateTime(2026, 1, 15).ToOADate()));
    }

    [Fact]
    public void FindOverwriteTargets_ReportsExistingDestinationCells()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var sourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A,B"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Existing"));
        var edits = TextToColumnsApplyPlanner.BuildEdits(
            sheet,
            sourceRange,
            new CellAddress(sheet.Id, 1, 2),
            ',');

        TextToColumnsApplyPlanner.FindOverwriteTargets(sheet, edits, sourceRange)
            .Should()
            .Equal(new CellAddress(sheet.Id, 1, 3));
    }

    [Fact]
    public void FindOverwriteTargets_DoesNotWarnForOriginalSourceCellsInPlace()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var sourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A,B"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Existing"));
        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, sourceRange, ',');

        TextToColumnsApplyPlanner.FindOverwriteTargets(sheet, edits, sourceRange)
            .Should()
            .Equal(new CellAddress(sheet.Id, 1, 2));
    }

    [Fact]
    public void FindOverwriteTargets_ShiftedDestinationWarnsForOverlappingSourceRowsOnEachSheet()
    {
        var workbook = new Workbook("test");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var range = new GridRange(new CellAddress(first.Id, 1, 1), new CellAddress(first.Id, 2, 1));
        first.SetCell(new CellAddress(first.Id, 1, 1), new TextValue("A,B"));
        first.SetCell(new CellAddress(first.Id, 2, 1), new TextValue("C,D"));
        second.SetCell(new CellAddress(second.Id, 1, 1), new TextValue("E,F"));
        second.SetCell(new CellAddress(second.Id, 2, 1), new TextValue("G,H"));
        var result = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
            Destination: new CellAddress(first.Id, 2, 1));

        TextToColumnsApplyPlanner.FindOverwriteTargets(workbook, [first.Id, second.Id], range, result)
            .Should().Equal(new CellAddress(first.Id, 2, 1), new CellAddress(second.Id, 2, 1));
    }

    [Fact]
    public void FindOverwriteTargets_ReportsFormulaWithBlankCachedValue()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var source = new CellAddress(sheet.Id, 1, 1);
        var destination = new CellAddress(sheet.Id, 1, 2);
        sheet.SetCell(source, new TextValue("A,B"));
        sheet.SetCell(destination, Cell.FromFormula("IF(1=1,\"\",1)"));
        sheet.GetValue(destination).Should().BeOfType<BlankValue>();
        var sourceRange = new GridRange(source, source);
        var edits = TextToColumnsApplyPlanner.BuildEdits(sheet, sourceRange, ',');

        TextToColumnsApplyPlanner.FindOverwriteTargets(sheet, edits, sourceRange)
            .Should().Equal(destination);
    }

    [Fact]
    public void FindOverwriteTargets_IgnoresEmptyDestinationCells()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet1");
        var sourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A,B"));
        var edits = TextToColumnsApplyPlanner.BuildEdits(
            sheet,
            sourceRange,
            new CellAddress(sheet.Id, 2, 1),
            ',');

        TextToColumnsApplyPlanner.FindOverwriteTargets(sheet, edits, sourceRange)
            .Should()
            .BeEmpty();
    }

    [Fact]
    public void BuildSheetPlans_FlagsOverflowInAnyGroupedSheetAndRow()
    {
        var workbook = new Workbook("test");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        var range = new GridRange(new CellAddress(first.Id, 1, 1), new CellAddress(first.Id, 2, 1));
        first.SetCell(new CellAddress(first.Id, 1, 1), new TextValue("One"));
        second.SetCell(new CellAddress(second.Id, 2, 1), new TextValue("Two,Three"));
        var result = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
            Destination: new CellAddress(first.Id, 1, CellAddress.MaxCol));

        var plans = TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [first.Id, second.Id], range, result);
        plans[0].ExceedsWorksheetBounds.Should().BeFalse();
        plans[1].ExceedsWorksheetBounds.Should().BeTrue();

        var bottom = result with { Destination = new CellAddress(first.Id, CellAddress.MaxRow, 1) };
        TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [second.Id], range, bottom)[0]
            .ExceedsWorksheetBounds.Should().BeTrue();
    }

    [Fact]
    public void BuildSheetPlans_CreatesPerSheetGroupedPlans()
    {
        var workbook = new Workbook("test");
        var sheet1 = workbook.AddSheet("Sheet1");
        var sheet2 = workbook.AddSheet("Sheet2");
        var range = new GridRange(new CellAddress(sheet1.Id, 1, 1), new CellAddress(sheet1.Id, 1, 1));
        sheet1.SetCell(new CellAddress(sheet1.Id, 1, 1), new TextValue("East,42"));
        sheet2.SetCell(new CellAddress(sheet2.Id, 1, 1), new TextValue("West,7"));

        var plans = TextToColumnsApplyPlanner.BuildSheetPlans(
            workbook,
            [sheet1.Id, sheet2.Id],
            range,
            new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ","));

        plans.Should().HaveCount(2);
        plans.Select(plan => plan.SheetId).Should().Equal(sheet1.Id, sheet2.Id);
        plans[1].SourceRange.Start.Sheet.Should().Be(sheet2.Id);
        plans[1].Destination.Sheet.Should().Be(sheet2.Id);
        plans[0].Edits.Select(edit => edit.NewCell.Value).Should().Equal(new TextValue("East"), new NumberValue(42));
        plans[1].Edits.Select(edit => edit.NewCell.Value).Should().Equal(new TextValue("West"), new NumberValue(7));
    }

    [Fact]
    public void FindOverwriteTargets_FindsOverwritesAcrossGroupedSheets()
    {
        var workbook = new Workbook("test");
        var sheet1 = workbook.AddSheet("Sheet1");
        var sheet2 = workbook.AddSheet("Sheet2");
        var range = new GridRange(new CellAddress(sheet1.Id, 1, 1), new CellAddress(sheet1.Id, 1, 1));
        sheet1.SetCell(new CellAddress(sheet1.Id, 1, 1), new TextValue("East,42"));
        sheet2.SetCell(new CellAddress(sheet2.Id, 1, 1), new TextValue("West,7"));
        sheet2.SetCell(new CellAddress(sheet2.Id, 1, 2), new TextValue("Existing"));

        TextToColumnsApplyPlanner.FindOverwriteTargets(
                workbook,
                [sheet1.Id, sheet2.Id],
                range,
                new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ","))
            .Should()
            .Equal(new CellAddress(sheet2.Id, 1, 2));
    }

    [Fact]
    public void SplitFixedWidthText_SourceAvoidsEmptyBreakNormalizationAndPreallocatesParts()
    {
        var source = ReadPresentationTextToColumnsSource("TextToColumnsSplitter.cs");

        source.Should().Contain("if (breakPositions.Count == 0)");
        source.Should().Contain("new List<string>(positions.Count + 1)");
    }

    [Fact]
    public void SplitText_SourceAvoidsDelimiterArrayAllocation()
    {
        var source = ReadPresentationTextToColumnsSource("TextToColumnsSplitter.cs");

        // r200: the matcher takes a position rather than a char, so a delimiter outside the BMP can
        // match both of its code units -- but it must still walk the delimiter set without
        // allocating, which is what this test and its allocation-budget sibling exist to hold.
        source.Should().Contain("private static int DelimiterLengthAt(string text, int index, string delimiters)");
        source.Should().NotContain("GetTextElementEnumerator");
        source.Should().NotContain("delimiters.Distinct().ToArray()");
    }

    [Fact]
    public void SplitText_LongSingleDelimiterInput_StaysWithinInteractiveBudget()
    {
        var row = string.Join(",", Enumerable.Range(0, 200).Select(index => $"Value{index}"));

        var stopwatch = Stopwatch.StartNew();
        for (var index = 0; index < 1_000; index++)
            TextToColumnsApplyPlanner.SplitText(row, ",", '"', false).Should().HaveCount(200);
        stopwatch.Stop();

        Console.WriteLine($"Text-to-columns single-delimiter split benchmark: {stopwatch.Elapsed.TotalMilliseconds:F2}ms for 1000 runs");
        // R122-flaky-wallclock-budget: this ran ~209ms in isolation but failed the central gate in
        // r120, r121 AND r122 -- the gate runs 21 test assemblies in parallel, and a 1s ceiling left
        // only ~5x headroom over the isolated baseline, which contention alone eats.
        // Deliberately NOT moved to BenchmarkFactAttribute (gated behind FREEX_RUN_BENCHMARK_TESTS):
        // that would stop it running in the routine gate at all, trading a flaky check for a dead
        // one -- the exact class rounds 117-121 kept finding. 3s keeps it live while giving ~14x
        // headroom over the baseline, which still catches any real algorithmic regression (the
        // defect this guards -- quadratic re-scanning -- blows past 3s by orders of magnitude).
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void SplitText_UnqualifiedInput_AvoidsBuilderAndListOverhead()
    {
        var row = string.Join(",", Enumerable.Range(0, 200).Select(index => $"Value{index}"));

        TextToColumnsApplyPlanner.SplitText(row, ",", '"', false).Should().HaveCount(200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 500; index++)
            TextToColumnsApplyPlanner.SplitText(row, ",", '"', false).Should().HaveCount(200);
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Console.WriteLine($"Text-to-columns unqualified split allocations: {allocatedBytes:N0} bytes for 500 runs");
        allocatedBytes.Should().BeLessThan(7_000_000);
    }

    private static string ReadPresentationTextToColumnsSource(string fileName)
    {
        var presentationRoot = RepositoryFileLocator.FindDirectory("src", "FreeX.App.Presentation");
        return File.ReadAllText(Path.Combine(presentationRoot, "TextToColumns", fileName));
    }
}
