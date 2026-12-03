using System.Globalization;
using FluentAssertions;
using FreeX.App.Presentation.FillSeries;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FillSeries;

/// <summary>Home > Fill > Series (Range.DataSeries) scenarios measured against real Excel via COM.</summary>
public sealed class ExcelParityFillSeriesProbeTests
{
    private static string Show(ScalarValue v) => v switch
    {
        NumberValue n => Math.Round(n.Value, 6).ToString(CultureInfo.InvariantCulture),
        DateTimeValue d => DateTime.FromOADate(d.Value).ToString("M/d/yyyy", CultureInfo.InvariantCulture),
        TextValue t => t.Value,
        _ => "",
    };

    public static IEnumerable<object[]> Cases()
    {
        object[] C(string label, string[] seeds, int total, bool columns, FillSeriesType type, FillSeriesDateUnit unit, double step, double? stop, bool trend, string expected) =>
            [label, seeds, total, columns, (int)type, (int)unit, step, stop!, trend, expected];
        var L = FillSeriesType.Linear; var G = FillSeriesType.Growth; var D = FillSeriesType.Date;
        var day = FillSeriesDateUnit.Day;
        yield return C("linear step2", ["1"], 6, true, L, day, 2, null, false, "1 | 3 | 5 | 7 | 9 | 11");
        yield return C("linear stop6", ["1"], 6, true, L, day, 2, 6, false, "1 | 3 | 5 |  |  | ");
        yield return C("linear stop7", ["1"], 6, true, L, day, 2, 7, false, "1 | 3 | 5 | 7 |  | ");
        yield return C("linear step-1 stop7", ["10"], 6, true, L, day, -1, 7, false, "10 | 9 | 8 | 7 |  | ");
        yield return C("linear step .5", ["1"], 5, true, L, day, 0.5, null, false, "1 | 1.5 | 2 | 2.5 | 3");
        yield return C("linear step 0", ["1"], 4, true, L, day, 0, null, false, "1 | 1 | 1 | 1");
        yield return C("linear row dir", ["1"], 5, false, L, day, 3, null, false, "1 | 4 | 7 | 10 | 13");
        yield return C("growth step2", ["1"], 6, true, G, day, 2, null, false, "1 | 2 | 4 | 8 | 16 | 32");
        yield return C("growth stop20", ["1"], 6, true, G, day, 2, 20, false, "1 | 2 | 4 | 8 | 16 | ");
        yield return C("growth .5 seed 8", ["8"], 5, true, G, day, 0.5, null, false, "8 | 4 | 2 | 1 | 0.5");
        yield return C("growth -2", ["1"], 4, true, G, day, -2, null, false, "1 | -2 | 4 | -8");
        yield return C("growth seed 0", ["0"], 4, true, G, day, 2, null, false, "0 | 0 | 0 | 0");
        yield return C("date day step3", ["d:45000"], 4, true, D, day, 3, null, false, "3/15/2023 | 3/18/2023 | 3/21/2023 | 3/24/2023");
        yield return C("date weekday 1", ["d:45000"], 6, true, D, FillSeriesDateUnit.Weekday, 1, null, false, "3/15/2023 | 3/16/2023 | 3/17/2023 | 3/20/2023 | 3/21/2023 | 3/22/2023");
        yield return C("date weekday 2", ["d:45000"], 4, true, D, FillSeriesDateUnit.Weekday, 2, null, false, "3/15/2023 | 3/17/2023 | 3/21/2023 | 3/23/2023");
        yield return C("date month Jan31", ["d:44957"], 5, true, D, FillSeriesDateUnit.Month, 1, null, false, "1/31/2023 | 2/28/2023 | 3/31/2023 | 4/30/2023 | 5/31/2023");
        yield return C("date month 3", ["d:45000"], 3, true, D, FillSeriesDateUnit.Month, 3, null, false, "3/15/2023 | 6/15/2023 | 9/15/2023");
        yield return C("date year Feb29", ["d:45351"], 4, true, D, FillSeriesDateUnit.Year, 1, null, false, "2/29/2024 | 2/28/2025 | 2/28/2026 | 2/28/2027");
        yield return C("date year 2", ["d:45000"], 4, true, D, FillSeriesDateUnit.Year, 2, null, false, "3/15/2023 | 3/15/2025 | 3/15/2027 | 3/15/2029");
        yield return C("date day stop", ["d:45000"], 6, true, D, day, 1, 45002, false, "3/15/2023 | 3/16/2023 | 3/17/2023 |  |  | ");
        yield return C("date weekday from saturday", ["d:45003"], 4, true, D, FillSeriesDateUnit.Weekday, 1, null, false, "3/18/2023 | 3/20/2023 | 3/21/2023 | 3/22/2023");
        yield return C("date neg step", ["d:45000"], 4, true, D, day, -1, null, false, "3/15/2023 | 3/14/2023 | 3/13/2023 | 3/12/2023");
        yield return C("linear trend 1,2,4", ["1", "2", "4"], 6, true, L, day, 1, null, true, "0.833333 | 2.333333 | 3.833333 | 5.333333 | 6.833333 | 8.333333");
        yield return C("growth trend 2,4,8", ["2", "4", "8"], 6, true, G, day, 1, null, true, "2 | 4 | 8 | 16 | 32 | 64");
        yield return C("growth trend 1,2,5", ["1", "2", "5"], 6, true, G, day, 1, null, true, "0.963492 | 2.154435 | 4.817462 | 10.77217 | 24.08731 | 53.86087");
        yield return C("linear trend 10,8", ["10", "8"], 5, true, L, day, 1, null, true, "10 | 8 | 6 | 4 | 2");
        yield return C("linear 2 seeds step1", ["1", "5"], 5, true, L, day, 1, null, false, "1 | 2 | 3 | 4 | 5");
        yield return C("linear 2 seeds step2", ["1", "5"], 5, true, L, day, 2, null, false, "1 | 3 | 5 | 7 | 9");
        yield return C("growth 2 seeds step2", ["2", "3"], 5, true, G, day, 2, null, false, "2 | 4 | 8 | 16 | 32");
        yield return C("trend row", ["1", "2", "4"], 6, false, L, day, 1, null, true, "0.833333 | 2.333333 | 3.833333 | 5.333333 | 6.833333 | 8.333333");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void DataSeriesMatchesExcel(string label, string[] seeds, int total, bool columns, int type, int unit, double step, double? stop, bool trend, string expected)
    {
        var sheet = new Workbook("series").AddSheet("Sheet1");
        const uint r0 = 20;
        for (var i = 0; i < seeds.Length; i++)
        {
            var a = columns ? new CellAddress(sheet.Id, r0 + (uint)i, 3) : new CellAddress(sheet.Id, r0, 3 + (uint)i);
            sheet.SetCell(a, seeds[i].StartsWith("d:")
                ? new DateTimeValue(double.Parse(seeds[i][2..], CultureInfo.InvariantCulture))
                : new NumberValue(double.Parse(seeds[i], CultureInfo.InvariantCulture)));
        }
        var range = columns
            ? new GridRange(new CellAddress(sheet.Id, r0, 3), new CellAddress(sheet.Id, r0 + (uint)total - 1, 3))
            : new GridRange(new CellAddress(sheet.Id, r0, 3), new CellAddress(sheet.Id, r0, 3 + (uint)total - 1));
        var options = new FillSeriesOptions(step, columns ? FillSeriesDirection.Columns : FillSeriesDirection.Rows, (FillSeriesType)type, (FillSeriesDateUnit)unit, stop, trend);
        foreach (var (address, cell) in FillSeriesPlanner.BuildSeriesEdits(sheet, range, options))
            sheet.SetCell(address, cell);
        var parts = range.AllCells().Select(a => Show(sheet.GetValue(a)));
        var actual = parts.ToList();
        var want = expected.Split(" | ");
        actual.Count.Should().Be(want.Length, label);
        for (var i = 0; i < want.Length; i++)
        {
            if (double.TryParse(want[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && double.TryParse(actual[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var a))
                Math.Abs(a - w).Should().BeLessThan(Math.Max(1e-5, Math.Abs(w) * 1e-6), label + " @" + i);
            else
                actual[i].Should().Be(want[i], label + " @" + i);
        }
    }
}
