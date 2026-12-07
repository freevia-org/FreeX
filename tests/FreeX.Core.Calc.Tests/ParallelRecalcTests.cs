using System.Globalization;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// Multi-threaded recalculation (Excel's "Enable multi-threaded calculation") must give exactly the
/// values single-threaded calculation gives. Each test builds the same workbook twice, calculates
/// one with concurrent calculation off and one with eight threads, and compares every cell.
/// </summary>
public class ParallelRecalcTests
{
    private const int Rows = 600;

    private sealed record Run(Workbook Workbook, RecalcEngine Engine);

    private static Run Build(Action<Workbook> populate, bool concurrent, Action<Workbook>? configure = null)
    {
        var workbook = new Workbook
        {
            ConcurrentCalculation = concurrent,
            ConcurrentManualThreadCount = concurrent ? 8 : null,
        };
        configure?.Invoke(workbook);
        populate(workbook);
        return new Run(workbook, new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()));
    }

    private static List<string> Snapshot(Workbook workbook)
    {
        var values = new List<string>();
        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.GetUsedRange() is not { } used)
                continue;

            for (var row = used.Start.Row; row <= used.End.Row; row++)
            {
                for (var col = used.Start.Col; col <= used.End.Col; col++)
                {
                    var value = sheet.GetValue(row, col);
                    var text = value switch
                    {
                        NumberValue number => "N:" + number.Value.ToString("R", CultureInfo.InvariantCulture),
                        _ => value.GetType().Name + ":" + value,
                    };
                    values.Add($"{sheet.Name}!R{row}C{col}={text}");
                }
            }
        }

        return values;
    }

    private static void AssertIdentical(
        Action<Workbook> populate,
        Action<Workbook>? configure = null,
        Func<Run, IReadOnlyList<CellAddress>>? edit = null)
    {
        var serial = Build(populate, concurrent: false, configure);
        var parallel = Build(populate, concurrent: true, configure);

        var serialReport = serial.Engine.RecalculateAllFormulas(serial.Workbook);
        var parallelReport = parallel.Engine.RecalculateAllFormulas(parallel.Workbook);
        Snapshot(parallel.Workbook).Should().Equal(Snapshot(serial.Workbook));
        parallel.Engine.ParallelCellsAppliedForTests.Should().BeGreaterThan(0, "the test must exercise the parallel path");
        serial.Engine.ParallelBatchCountForTests.Should().Be(0);
        Cells(parallel, parallelReport.RecalculatedCells).Should().Equal(Cells(serial, serialReport.RecalculatedCells));
        Errors(parallel, parallelReport).Should().Equal(Errors(serial, serialReport));
        Cells(parallel, parallelReport.CyclicCells).Should().Equal(Cells(serial, serialReport.CyclicCells));

        if (edit is null)
            return;

        var serialChanged = edit(serial);
        var parallelChanged = edit(parallel);
        var appliedBeforeEdit = parallel.Engine.ParallelCellsAppliedForTests;
        var serialEditReport = serial.Engine.Recalculate(serial.Workbook, serialChanged);
        var parallelEditReport = parallel.Engine.Recalculate(parallel.Workbook, parallelChanged);
        Snapshot(parallel.Workbook).Should().Equal(Snapshot(serial.Workbook));
        parallel.Engine.ParallelCellsAppliedForTests.Should().BeGreaterThan(appliedBeforeEdit, "the edit must exercise the parallel path");
        Cells(parallel, parallelEditReport.RecalculatedCells).Should().Equal(Cells(serial, serialEditReport.RecalculatedCells));
        Errors(parallel, parallelEditReport).Should().Equal(Errors(serial, serialEditReport));
    }

    private static string Name(Run run, CellAddress address) =>
        $"{run.Workbook.GetSheet(address.Sheet)!.Name}!R{address.Row}C{address.Col}";

    private static List<string> Cells(Run run, IEnumerable<CellAddress> addresses) =>
        addresses.Select(address => Name(run, address)).ToList();

    private static List<string> Errors(Run run, RecalcReport report) =>
        report.Errors.Select(error => Name(run, error.Cell) + "=" + error.Error).ToList();

    private static CellAddress At(Sheet sheet, uint row, uint col) => new(sheet.Id, row, col);

    private static void PopulateGrid(Workbook workbook)
    {
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Summary");
        for (uint row = 1; row <= Rows; row++)
        {
            sheet.SetCell(At(sheet, row, 1), new NumberValue(row * 1.5));
            sheet.SetCell(At(sheet, row, 2), new TextValue(row % 3 == 0 ? "fizz" : "buzz"));
            sheet.SetFormula(At(sheet, row, 3), $"A{row}*2+0.1");
            sheet.SetFormula(At(sheet, row, 4), $"IF(B{row}=\"fizz\",C{row}/3,SQRT(C{row}))");
            sheet.SetFormula(At(sheet, row, 5), $"SUM(A{row}:D{row})");
            sheet.SetFormula(At(sheet, row, 6), $"TEXT(E{row},\"0.00\")&\"-\"&B{row}");
            sheet.SetFormula(At(sheet, row, 7), $"IFERROR(1/(MOD(ROW(),7)),\"x\")");
            sheet.SetFormula(At(sheet, row, 8), $"1/(MOD(A{row},5)-1.5)");
            sheet.SetFormula(At(sheet, row, 9), $"VLOOKUP(MOD(ROW(),{Rows})+1,$J$1:$K${Rows},2,FALSE)");
            sheet.SetCell(At(sheet, row, 10), new NumberValue(row));
            sheet.SetFormula(At(sheet, row, 11), $"E{row}+H{row}");
            // A running total: a chain, which must stay strictly ordered.
            sheet.SetFormula(At(sheet, row, 12), row == 1 ? "C1" : $"L{row - 1}+C{row}");
        }

        other.SetFormula(At(other, 1, 1), "SUM(Data!E:E)");
        other.SetFormula(At(other, 2, 1), $"COUNTIF(Data!B1:B{Rows},\"fizz\")");
        other.SetFormula(At(other, 3, 1), $"SUMPRODUCT(Data!C1:C{Rows},Data!J1:J{Rows})");
        other.SetFormula(At(other, 4, 1), "A1+A2+A3");
        other.SetFormula(At(other, 5, 1), $"Data!L{Rows}");
    }

    [Fact]
    public void IndependentGridWithChainsAndCrossSheetAggregates_MatchesSingleThreaded()
    {
        AssertIdentical(PopulateGrid, edit: run =>
        {
            var sheet = run.Workbook.GetSheet("Data")!;
            var changed = new List<CellAddress>();
            for (uint row = 1; row <= Rows; row += 3)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row * -0.25));
                changed.Add(At(sheet, row, 1));
            }

            return changed;
        });
    }

    [Fact]
    public void LargeIndependentRun_UsesWorkerThreads()
    {
        var parallel = Build(PopulateGrid, concurrent: true);
        parallel.Engine.RecalculateAllFormulas(parallel.Workbook);
        RecalcWorkerPool.Shared.WorkerCount.Should().BeGreaterThan(0);
    }

    [Fact]
    public void SpillingFormulasAndSpillReaders_MatchSingleThreaded()
    {
        AssertIdentical(workbook =>
        {
            var sheet = workbook.AddSheet("Sheet1");
            for (uint row = 1; row <= Rows; row++)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row));
                sheet.SetFormula(At(sheet, row, 2), $"A{row}*3");
                // Every 10th row spills three cells to the right; the next columns read them.
                if (row % 10 == 0)
                    sheet.SetFormula(At(sheet, row, 3), $"SEQUENCE(1,3,A{row})");
                sheet.SetFormula(At(sheet, row, 6), $"IF(ISNUMBER(D{row}),D{row}+E{row},-1)");
                sheet.SetFormula(At(sheet, row, 7), $"B{row}+F{row}");
            }

            // A spill that is blocked, and one reading a whole spilled column.
            sheet.SetFormula(At(sheet, 1, 10), "SEQUENCE(5)");
            sheet.SetCell(At(sheet, 3, 10), new NumberValue(99));
            sheet.SetFormula(At(sheet, 1, 12), $"SORT(B1:B{Rows},1,-1)");
            sheet.SetFormula(At(sheet, 1, 13), "SUM(L1#)");
        }, edit: run =>
        {
            var sheet = run.Workbook.Sheets[0];
            var changed = new List<CellAddress>();
            for (uint row = 2; row <= Rows; row += 2)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(-(double)row));
                changed.Add(At(sheet, row, 1));
            }

            sheet.ClearCell(At(sheet, 3, 10));
            changed.Add(At(sheet, 3, 10));
            return changed;
        });
    }

    [Fact]
    public void VolatileAndDynamicReferences_SeeTheSameValuesAsSingleThreaded()
    {
        AssertIdentical(workbook =>
        {
            var sheet = workbook.AddSheet("Sheet1");
            for (uint row = 1; row <= Rows; row++)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row));
                sheet.SetFormula(At(sheet, row, 2), $"A{row}^2");
                // Reads B through INDIRECT/OFFSET: no static edge, so it must run after B settles.
                sheet.SetFormula(At(sheet, row, 3), $"INDIRECT(\"B\"&ROW())+OFFSET(B{row},0,0)");
                sheet.SetFormula(At(sheet, row, 4), $"C{row}+B{row}");
            }
        }, edit: run =>
        {
            var sheet = run.Workbook.Sheets[0];
            var changed = new List<CellAddress>();
            for (uint row = 1; row <= Rows; row += 2)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row + 1000));
                changed.Add(At(sheet, row, 1));
            }

            return changed;
        });
    }

    [Fact]
    public void IterativeCircularReferences_MatchSingleThreaded()
    {
        AssertIdentical(workbook =>
        {
            var sheet = workbook.AddSheet("Sheet1");
            for (uint row = 1; row <= Rows; row++)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row));
                sheet.SetFormula(At(sheet, row, 2), $"A{row}/2+1");
            }

            sheet.SetFormula(At(sheet, 1, 5), "F1/2+10");
            sheet.SetFormula(At(sheet, 1, 6), "E1/2+B1");
            sheet.SetFormula(At(sheet, 1, 7), "E1+F1");
        }, configure: workbook =>
        {
            workbook.IterativeCalculation = true;
            workbook.MaxCalculationIterations = 100;
            workbook.MaxCalculationChange = 0.0001;
        });
    }

    [Fact]
    public void NonIterativeCircularReferences_ReportTheSameCycles()
    {
        AssertIdentical(workbook =>
        {
            var sheet = workbook.AddSheet("Sheet1");
            for (uint row = 1; row <= Rows; row++)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row));
                sheet.SetFormula(At(sheet, row, 2), $"A{row}+1");
            }

            sheet.SetFormula(At(sheet, 1, 5), "F1+1");
            sheet.SetFormula(At(sheet, 1, 6), "E1+1");
        });
    }

    [Fact]
    public void PrecisionAsDisplayed_MatchesSingleThreaded()
    {
        AssertIdentical(workbook =>
        {
            var sheet = workbook.AddSheet("Sheet1");
            for (uint row = 1; row <= Rows; row++)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row / 7d));
                sheet.SetFormula(At(sheet, row, 2), $"A{row}*3");
                sheet.SetFormula(At(sheet, row, 3), $"B{row}*3");
            }
        }, configure: workbook => workbook.FullPrecision = false);
    }

    [Fact]
    public void NamedFormulasAndLambdas_MatchSingleThreaded()
    {
        AssertIdentical(workbook =>
        {
            var sheet = workbook.AddSheet("Sheet1");
            workbook.NamedFormulas["Twice"] = "LAMBDA(x,x*2)";
            workbook.NamedFormulas["Base"] = "Sheet1!$A$1*10";
            for (uint row = 1; row <= Rows; row++)
            {
                sheet.SetCell(At(sheet, row, 1), new NumberValue(row));
                sheet.SetFormula(At(sheet, row, 2), $"Twice(A{row})+Base");
                sheet.SetFormula(At(sheet, row, 3), $"LET(v,B{row},MAP(SEQUENCE(1,1,v),LAMBDA(q,q+1)))");
            }
        }, edit: run =>
        {
            var sheet = run.Workbook.Sheets[0];
            sheet.SetCell(At(sheet, 1, 1), new NumberValue(-3));
            return [At(sheet, 1, 1)];
        });
    }

    [Fact]
    public void TopologicalLayers_NeverHoldACellAndOneOfItsPrecedents()
    {
        var workbook = new Workbook();
        PopulateGrid(workbook);
        var graph = new DependencyGraph();
        var engine = new RecalcEngine(graph, new FormulaEvaluator());
        engine.RebuildFormulaDependencies(workbook);
        var formulaCells = workbook.Sheets.SelectMany(sheet => sheet.EnumerateFormulaCells()).ToHashSet();

        foreach (var plan in new[]
                 {
                     graph.GetEvaluationOrder(formulaCells),
                     graph.GetRecalcOrder([At(workbook.Sheets[0], 1, 1), At(workbook.Sheets[0], 7, 1)]),
                 })
        {
            plan.LayerStarts.Should().NotBeNull();
            plan.LayeredCount.Should().Be(plan.OrderedCells.Count);
            var starts = plan.LayerStarts!;
            starts.Count.Should().BeGreaterThan(2, "the running total forms a chain of layers");
            for (var layer = 0; layer < starts.Count; layer++)
            {
                var end = layer + 1 < starts.Count ? starts[layer + 1] : plan.LayeredCount;
                var members = new HashSet<CellAddress>();
                var index = CandidateIndex.CreateEmpty();
                for (var position = starts[layer]; position < end; position++)
                {
                    members.Add(plan.OrderedCells[position]);
                    index.Add(plan.OrderedCells[position]);
                }

                foreach (var member in members)
                    graph.HasPrecedentIn(member, members, index).Should().BeFalse($"{member} shares layer {layer} with a precedent");
            }
        }
    }

    [Fact]
    public void ThreadUnsafeFunctions_AreClassifiedForSerialEvaluation()
    {
        static bool Safe(string formula) => ParallelEvaluationSafety.IsThreadSafe(FormulaEvaluator.ParseFormula(formula));

        Safe("A1+SUM(B1:B9)*2").Should().BeTrue();
        Safe("XLOOKUP(A1,B:B,C:C)").Should().BeTrue();
        Safe("LET(x,A1,LAMBDA(y,y+x)(2))").Should().BeTrue();
        Safe("A1+RAND()").Should().BeFalse();
        Safe("IF(A1,NOW(),0)").Should().BeFalse();
        Safe("SUM(INDIRECT(\"A1:A3\"))").Should().BeFalse();
        Safe("SUM(OFFSET(A1,1,1,2,2))").Should().BeFalse();
        Safe("SUM(A1#)").Should().BeFalse();
        Safe("GETPIVOTDATA(\"Sales\",A3)").Should().BeFalse();
        Safe("CELL(\"width\",A1)").Should().BeFalse();
    }

    [Fact]
    public void ThreadCount_FollowsTheWorkbookSetting()
    {
        var workbook = new Workbook();
        workbook.ConcurrentCalculation.Should().BeTrue("Excel enables multi-threaded calculation by default");
        RecalcThreading.ResolveThreadCount(workbook).Should().Be(RecalcThreading.ProcessorCount);

        workbook.ConcurrentManualThreadCount = 3;
        RecalcThreading.ResolveThreadCount(workbook).Should().Be(3);

        workbook.ConcurrentManualThreadCount = 0;
        RecalcThreading.ResolveThreadCount(workbook).Should().Be(1);

        workbook.ConcurrentManualThreadCount = 5000;
        RecalcThreading.ResolveThreadCount(workbook).Should().Be(RecalcThreading.MaxThreadCount);

        workbook.ConcurrentCalculation = false;
        RecalcThreading.ResolveThreadCount(workbook).Should().Be(1);
    }

    [Fact]
    public void WorkerPool_RunsEveryIndexOnceAndFlowsCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var hits = new int[500];
            var cultures = new string[500];
            RecalcWorkerPool.Shared.Run(hits.Length, 4, index =>
            {
                Interlocked.Increment(ref hits[index]);
                cultures[index] = CultureInfo.CurrentCulture.Name;
            });

            hits.Should().OnlyContain(count => count == 1);
            cultures.Should().OnlyContain(name => name == "de-DE");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void WorkerPool_RethrowsAFailureAfterAllWorkersStop()
    {
        var act = () => RecalcWorkerPool.Shared.Run(200, 4, index =>
        {
            if (index == 37)
                throw new InvalidOperationException("boom");
        });

        act.Should().Throw<InvalidOperationException>().WithMessage("boom");

        // The pool stays usable afterwards.
        var count = 0;
        RecalcWorkerPool.Shared.Run(100, 4, _ => Interlocked.Increment(ref count));
        count.Should().Be(100);
    }

    [Fact]
    public void Cancellation_StopsAParallelFullRecalc()
    {
        var parallel = Build(PopulateGrid, concurrent: true);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var act = () => parallel.Engine.RecalculateAllFormulas(parallel.Workbook, cancellation.Token);
        act.Should().Throw<OperationCanceledException>();
    }
}
