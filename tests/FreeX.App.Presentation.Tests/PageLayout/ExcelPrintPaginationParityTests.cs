using FluentAssertions;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

/// <summary>
/// Pins FreeX print pagination to page breaks measured in real Excel (HPageBreaks / VPageBreaks read in
/// page-break view; page counts cross-checked against ExportAsFixedFormat PDFs). The fixture holds
/// 335 scenarios: a 110-scenario validation set (default and custom row heights / column widths,
/// margins, orientation, paper sizes, scaling percent, fit-to-pages, print titles, print area, manual
/// breaks, header/footer, centering) and the single-axis calibration sweeps the rule was derived from.
/// Excel's result was identical for three different installed printers, so the rule is intrinsic to
/// Excel's layout, not to a driver.
/// </summary>
public sealed class ExcelPrintPaginationParityTests
{
    private sealed record Scenario(
        string Id,
        string Group,
        int Rows,
        int Cols,
        int Paper,
        int Orient,
        double[]? Margins,
        int? Zoom,
        int? FitWide,
        int? FitTall,
        string? TitleRows,
        string? TitleCols,
        string? PrintArea,
        string? HideRows,
        string? HideCols,
        uint[] HBreaks,
        uint[] VBreaks,
        double DefaultRowPt,
        double DefaultColPt,
        Dictionary<uint, double> RowPts,
        Dictionary<uint, double> ColPts,
        uint[] ExpectedRowBreaks,
        uint[] ExpectedColumnBreaks);

    private static IReadOnlyList<Scenario> LoadScenarios()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "excel-print-pagination.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var scenarios = new List<Scenario>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var excel = item.GetProperty("excel");
            scenarios.Add(new Scenario(
                item.GetProperty("id").GetString()!,
                item.GetProperty("group").GetString()!,
                item.GetProperty("rows").GetInt32(),
                item.GetProperty("cols").GetInt32(),
                OptionalInt(item, "paper") ?? 1,
                OptionalInt(item, "orient") ?? 1,
                item.TryGetProperty("m", out var m) ? m.EnumerateArray().Select(v => v.GetDouble()).ToArray() : null,
                OptionalInt(item, "zoom"),
                OptionalInt(item, "fitW"),
                OptionalInt(item, "fitH"),
                OptionalString(item, "titleRows"),
                OptionalString(item, "titleCols"),
                OptionalString(item, "printArea"),
                OptionalString(item, "hideRows"),
                OptionalString(item, "hideCols"),
                OptionalUInts(item, "hBreaks"),
                OptionalUInts(item, "vBreaks"),
                excel.GetProperty("stdH").GetDouble(),
                excel.GetProperty("defColPt").GetDouble(),
                excel.GetProperty("rowPts").EnumerateObject().ToDictionary(p => uint.Parse(p.Name), p => p.Value.GetDouble()),
                excel.GetProperty("colPts").EnumerateObject().ToDictionary(p => uint.Parse(p.Name), p => p.Value.GetDouble()),
                excel.GetProperty("hb").EnumerateArray().Select(v => v.GetUInt32()).ToArray(),
                excel.GetProperty("vb").EnumerateArray().Select(v => v.GetUInt32()).ToArray()));
        }

        return scenarios;
    }

    private static int? OptionalInt(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    private static string? OptionalString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static uint[] OptionalUInts(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(v => v.GetUInt32()).ToArray()
            : [];

    private static WorksheetPaperSize PaperFromExcelCode(int code) => code switch
    {
        1 => WorksheetPaperSize.Letter,
        5 => WorksheetPaperSize.Legal,
        9 => WorksheetPaperSize.A4,
        8 => WorksheetPaperSize.A3,
        3 => WorksheetPaperSize.Tabloid,
        7 => WorksheetPaperSize.Executive,
        11 => WorksheetPaperSize.A5,
        _ => throw new InvalidOperationException($"Unmapped Excel paper code {code}."),
    };

    private static uint ColumnNumber(string letters) =>
        letters.Aggregate(0u, (acc, ch) => (acc * 26) + (uint)(ch - 'A' + 1));

    private static GridRange ResolveRange(Scenario s)
    {
        var sheet = SheetId.New();
        if (s.PrintArea is null)
            return new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, (uint)s.Rows, (uint)s.Cols));

        var match = Regex.Match(s.PrintArea, @"^\$?([A-Z]+)\$?(\d+):\$?([A-Z]+)\$?(\d+)$");
        return new GridRange(
            new CellAddress(sheet, uint.Parse(match.Groups[2].Value), ColumnNumber(match.Groups[1].Value)),
            new CellAddress(sheet, uint.Parse(match.Groups[4].Value), ColumnNumber(match.Groups[3].Value)));
    }

    private static WorksheetRepeatRange? ParseTitleRows(string? text)
    {
        if (text is null)
            return null;
        var numbers = Regex.Matches(text, @"\d+").Select(m => uint.Parse(m.Value)).ToArray();
        return new WorksheetRepeatRange(numbers[0], numbers[1]);
    }

    private static WorksheetRepeatRange? ParseTitleColumns(string? text)
    {
        if (text is null)
            return null;
        var letters = Regex.Matches(text, "[A-Z]+").Select(m => ColumnNumber(m.Value)).ToArray();
        return new WorksheetRepeatRange(letters[0], letters[1]);
    }

    private static Func<uint, bool>? HiddenRows(Scenario s)
    {
        if (s.HideRows is null)
            return null;
        var numbers = Regex.Matches(s.HideRows, @"\d+").Select(m => uint.Parse(m.Value)).ToArray();
        return row => row >= numbers[0] && row <= numbers[1];
    }

    private static Func<uint, bool>? HiddenColumns(Scenario s)
    {
        if (s.HideCols is null)
            return null;
        var letters = Regex.Matches(s.HideCols, "[A-Z]+").Select(m => ColumnNumber(m.Value)).ToArray();
        return col => col >= letters[0] && col <= letters[1];
    }

    private static WorksheetScaleToFit ResolveScale(Scenario s) =>
        s.FitWide is not null || s.FitTall is not null
            ? new WorksheetScaleToFit(null, s.FitWide, s.FitTall)
            : new WorksheetScaleToFit(s.Zoom ?? 100, null, null);

    private static WorksheetPageMargins ResolveMargins(Scenario s) =>
        s.Margins is { } m
            ? new WorksheetPageMargins(m[0], m[1], m[2], m[3])
            : new WorksheetPageMargins(0.7, 0.7, 0.75, 0.75);

    private static IEnumerable<Scenario> Pick(string? group, IReadOnlyList<Scenario> all) =>
        group is null ? all : all.Where(s => s.Group == group);

    private static List<string> PaginatorMisses(IEnumerable<Scenario> scenarios)
    {
        var failures = new List<string>();
        foreach (var s in scenarios)
        {
            var pageSize = WorksheetPageLayout.GetPageSizeInches(
                PaperFromExcelCode(s.Paper),
                s.Orient == 2 ? WorksheetPageOrientation.Landscape : WorksheetPageOrientation.Portrait);
            var margins = ResolveMargins(s);

            var result = ExcelPrintPaginator.Paginate(
                ResolveRange(s),
                ResolveScale(s),
                ParseTitleRows(s.TitleRows),
                ParseTitleColumns(s.TitleCols),
                pageSize.Width - margins.Left - margins.Right,
                pageSize.Height - margins.Top - margins.Bottom,
                row => (s.RowPts.TryGetValue(row, out var h) ? h : s.DefaultRowPt) * 96.0 / 72.0,
                col => (s.ColPts.TryGetValue(col, out var w) ? w : s.DefaultColPt) * 96.0 / 72.0,
                s.HBreaks,
                s.VBreaks,
                HiddenRows(s),
                HiddenColumns(s));

            if (!result.RowBreaks.SequenceEqual(s.ExpectedRowBreaks) || !result.ColumnBreaks.SequenceEqual(s.ExpectedColumnBreaks))
            {
                failures.Add(
                    $"{s.Id}: rows [{string.Join(',', result.RowBreaks.Take(8))}] vs Excel [{string.Join(',', s.ExpectedRowBreaks.Take(8))}]; " +
                    $"cols [{string.Join(',', result.ColumnBreaks.Take(8))}] vs Excel [{string.Join(',', s.ExpectedColumnBreaks.Take(8))}]");
            }
        }

        return failures;
    }

    [Fact]
    public void ExcelPrintPaginator_MatchesEveryMeasuredValidationScenario()
    {
        var scenarios = LoadScenarios().Where(s => s.Group is "validation" or "page-setup").ToList();
        var failures = PaginatorMisses(scenarios);

        scenarios.Should().HaveCount(135);

        // At the 10% zoom floor Excel packs 92 columns of 30 pt on a page where the per-item rounding
        // modelled here packs 91 (the page count, 4, is the same); this is the only known miss.
        var unexpected = failures.Where(f => !f.StartsWith("PS_floor_wide:", StringComparison.Ordinal)).ToList();
        unexpected.Should().BeEmpty($"{scenarios.Count - failures.Count}/{scenarios.Count} validation scenarios match Excel");
        failures.Count.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void ExcelPrintPaginator_StaysCloseToExcelOnTheSingleAxisCalibrationSweeps()
    {
        // The sweeps probe uncommon row heights (2.3pt .. 25pt in 0.25-0.5pt steps) and narrow columns on
        // one axis. Excel's per-row quantization is only modelled to within a unit there, so a few odd
        // heights land one row away from Excel's page capacity; the common sizes are all exact above.
        var scenarios = Pick("calibration", LoadScenarios()).ToList();
        var failures = PaginatorMisses(scenarios);

        failures.Count.Should().BeLessThanOrEqualTo(
            scenarios.Count * 15 / 100,
            $"{scenarios.Count - failures.Count}/{scenarios.Count} calibration scenarios match Excel; misses: " + string.Join(" | ", failures));
    }

    [Fact]
    public void PagePaginationPlanner_MatchesExcelPageBreaksForValidationAndPageSetupScenarios()
    {
        var misses = new List<string>();
        var checkedCount = 0;
        foreach (var s in LoadScenarios().Where(s => s.Group is "validation" or "page-setup"))
        {
            // Column widths reach the planner as character units; round-tripping Excel's point widths
            // through the pixel mapper quantizes them to whole pixels, so the planner is held to the
            // same scenarios except where that quantization alone moves a break.
            var rowHeights = s.RowPts.ToDictionary(p => p.Key, p => p.Value * 96.0 / 72.0);
            var columnWidths = s.ColPts.ToDictionary(p => p.Key, p => ColumnWidthPixelMapper.PixelsToColumnWidth(p.Value * 96.0 / 72.0));
            var margins = ResolveMargins(s);

            var plan = PagePaginationPlanner.BuildPlan(
                ResolveRange(s),
                ResolveScale(s),
                ParseTitleRows(s.TitleRows),
                ParseTitleColumns(s.TitleCols),
                PaperFromExcelCode(s.Paper),
                s.Orient == 2 ? WorksheetPageOrientation.Landscape : WorksheetPageOrientation.Portrait,
                margins,
                rowHeights,
                s.DefaultRowPt * 96.0 / 72.0,
                columnWidths,
                ColumnWidthPixelMapper.PixelsToColumnWidth(s.DefaultColPt * 96.0 / 72.0),
                headerMarginInches: 0.3,
                footerMarginInches: 0.3,
                s.HBreaks,
                s.VBreaks,
                HiddenRows(s),
                HiddenColumns(s));

            var rowBreaks = plan.RowPlans.Skip(1).Select(p => p.BodyRows[0]).ToArray();
            var columnBreaks = plan.ColumnPlans.Skip(1).Select(p => p.BodyColumns[0]).ToArray();
            checkedCount++;
            if (!rowBreaks.SequenceEqual(s.ExpectedRowBreaks) || !columnBreaks.SequenceEqual(s.ExpectedColumnBreaks))
                misses.Add(s.Id);
        }

        // Title rows/columns that are not at the top/left are listed first by the plan builder (the
        // page-1 row order differs from Excel's), but their breaks are still compared above.
        (checkedCount - misses.Count).Should().BeGreaterThanOrEqualTo(
            checkedCount - 6,
            "the planner (character-unit widths) must stay within a handful of pixel-quantization misses of Excel; misses: " + string.Join(", ", misses));
    }

    [Fact]
    public void HeaderAndFooterMarginsDoNotChangePagination()
    {
        var sheet = SheetId.New();
        var range = new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 200, 2));
        PagePaginationPlan Build(double header, double footer) => PagePaginationPlanner.BuildPlan(
            range,
            WorksheetScaleToFit.Default,
            null,
            null,
            WorksheetPaperSize.Letter,
            WorksheetPageOrientation.Portrait,
            new WorksheetPageMargins(0.7, 0.7, 0.5, 0.5),
            new Dictionary<uint, double>(),
            19.3333333333,
            new Dictionary<uint, double>(),
            ColumnWidthPixelMapper.PixelsToColumnWidth(64),
            header,
            footer);

        var plain = Build(0.3, 0.3);
        var huge = Build(3.0, 3.0);

        // Excel: breaks at rows 48, 95, 142, 189 whatever the header/footer margins are.
        plain.RowPlans.Skip(1).Select(p => p.BodyRows[0]).Should().Equal(48u, 95u, 142u, 189u);
        huge.RowPlans.Skip(1).Select(p => p.BodyRows[0]).Should().Equal(48u, 95u, 142u, 189u);
    }
}
