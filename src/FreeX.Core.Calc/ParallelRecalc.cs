using System.Globalization;
using System.Runtime.ExceptionServices;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc;

/// <summary>
/// Resolves how many threads a recalculation pass may use, mirroring Excel's File &gt; Options &gt;
/// Advanced &gt; Formulas "Enable multi-threaded calculation" / "Number of calculation threads".
/// </summary>
public static class RecalcThreading
{
    /// <summary>Upper bound Excel accepts for the manual thread count.</summary>
    public const int MaxThreadCount = 1024;

    /// <summary>The thread count Excel shows for "Use all processors on this computer".</summary>
    public static int ProcessorCount => Math.Clamp(Environment.ProcessorCount, 1, MaxThreadCount);

    /// <summary>Number of threads a recalculation of <paramref name="workbook"/> may use (1 = single-threaded).</summary>
    public static int ResolveThreadCount(Workbook workbook)
    {
        if (!workbook.ConcurrentCalculation)
            return 1;

        return workbook.ConcurrentManualThreadCount is { } manual
            ? Math.Clamp(manual, 1, MaxThreadCount)
            : ProcessorCount;
    }
}

/// <summary>
/// Decides whether a formula may be evaluated on a worker thread alongside other formulas. Excel
/// runs every formula multi-threaded except those calling thread-unsafe functions (and
/// non-thread-safe UDFs), which it evaluates on the main thread. FreeX keeps the same split and is
/// deliberately conservative: anything whose result can depend on evaluation order outside the
/// static dependency graph (volatile functions, dynamic references, spill-anchor references,
/// pivot/cube/external data lookups) runs serially, in its original position.
/// </summary>
internal static class ParallelEvaluationSafety
{
    // Per-thread cache keyed by AST identity (records compare structurally, which would be far
    // slower and could conflate equal-looking formulas). ASTs are shared through the parse cache, so
    // a workbook usually has far fewer distinct ASTs than formula cells; the cache is simply reset
    // when it grows large rather than tracking AST lifetimes.
    [ThreadStatic] private static Dictionary<FormulaNode, bool>? t_cache;
    [ThreadStatic] private static Stack<FormulaNode>? t_stack;
    private const int MaxCacheEntries = 1 << 18;

    public static bool IsThreadSafe(FormulaNode ast)
    {
        var cache = t_cache ??= new Dictionary<FormulaNode, bool>(ReferenceEqualityComparer.Instance);
        if (cache.TryGetValue(ast, out var known))
            return known;

        if (cache.Count >= MaxCacheEntries)
            cache.Clear();

        var safe = !ContainsThreadUnsafeCall(ast);
        cache[ast] = safe;
        return safe;
    }

    internal static bool IsThreadUnsafeFunction(string name) =>
        BuiltInFunctions.IsVolatile(name) ||
        name is "ANCHORARRAY" or "GETPIVOTDATA" or "RTD" or "WEBSERVICE" or "CALL" or "REGISTER.ID"
            or "CUBEMEMBER" or "CUBEVALUE" or "CUBESET" or "CUBESETCOUNT" or "CUBERANKEDMEMBER"
            or "CUBEMEMBERPROPERTY" or "CUBEKPIMEMBER" or "IMAGE" or "STOCKHISTORY";

    private static bool ContainsThreadUnsafeCall(FormulaNode node)
    {
        // Iterative walk: formulas can nest deeply and this runs on the caller's stack.
        var stack = t_stack ??= new Stack<FormulaNode>();
        stack.Clear();
        stack.Push(node);
        while (stack.Count > 0)
        {
            switch (stack.Pop())
            {
                case FunctionCallNode call:
                    if (IsThreadUnsafeFunction(call.FunctionName.ToUpperInvariant()))
                        return true;
                    foreach (var argument in call.Arguments)
                        stack.Push(argument);
                    break;
                case BinaryOpNode binary:
                    stack.Push(binary.Left);
                    stack.Push(binary.Right);
                    break;
                case UnaryOpNode unary:
                    stack.Push(unary.Operand);
                    break;
                case IntersectionNode intersection:
                    stack.Push(intersection.Left);
                    stack.Push(intersection.Right);
                    break;
                case NamedRangeEndpointNode endpoints:
                    stack.Push(endpoints.Start);
                    stack.Push(endpoints.End);
                    break;
                case UnionNode union:
                    foreach (var area in union.Areas)
                        stack.Push(area);
                    break;
                case ArrayConstantNode array:
                    foreach (var row in array.Rows)
                        foreach (var item in row)
                            stack.Push(item);
                    break;
                case NumberNode or StringNode or BooleanNode or OmittedArgumentNode or ErrorNode
                    or CellRefNode or RangeRefNode or FullColumnRangeRefNode or FullRowRangeRefNode
                    or NamedRangeNode or StructuredReferenceNode or StructuredCurrentRowReferenceNode:
                    break;
                default:
                    // A node kind this classifier does not know: stay on the safe side.
                    return true;
            }
        }

        return false;
    }
}

/// <summary>
/// A small pool of dedicated, large-stack background threads used to evaluate independent formula
/// cells concurrently. Dedicated threads (rather than the shared thread pool) keep the formula
/// evaluator's recursion-depth budget, calibrated against a ~1 MB stack, safe on every host:
/// macOS gives secondary threads a much smaller default stack than the main thread.
/// </summary>
internal sealed class RecalcWorkerPool
{
    private const int WorkerStackSize = 16 * 1024 * 1024;

    internal static RecalcWorkerPool Shared { get; } = new();

    private readonly object _gate = new();
    private readonly object _runGate = new();
    private readonly List<Thread> _workers = [];
    private Job? _current;

    private sealed class Job(int count, int helperSlots, Action<int> body, CultureInfo culture, CultureInfo uiCulture)
    {
        public readonly int Count = count;
        public readonly Action<int> Body = body;
        public readonly CultureInfo Culture = culture;
        public readonly CultureInfo UiCulture = uiCulture;
        public int HelperSlots = helperSlots;
        public int ActiveHelpers;
        public int Next = -1;
        public ExceptionDispatchInfo? Failure;
    }

    /// <summary>Number of worker threads created so far (test hook).</summary>
    internal int WorkerCount
    {
        get { lock (_gate) return _workers.Count; }
    }

    /// <summary>
    /// Runs <paramref name="body"/> for every index in [0, <paramref name="count"/>) using up to
    /// <paramref name="parallelism"/> threads, the calling thread included, and returns once every
    /// index has finished. Indexes are handed out in ascending order. If another pass already owns
    /// the pool (two workbooks recalculating on different threads), this one runs on the caller only.
    /// </summary>
    public void Run(int count, int parallelism, Action<int> body)
    {
        if (count <= 0)
            return;

        if (parallelism <= 1 || count == 1 || !Monitor.TryEnter(_runGate))
        {
            for (var i = 0; i < count; i++)
                body(i);
            return;
        }

        try
        {
            var helpers = Math.Min(parallelism - 1, count - 1);
            var job = new Job(count, helpers, body, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
            lock (_gate)
            {
                EnsureWorkers(helpers);
                _current = job;
                Monitor.PulseAll(_gate);
            }

            Drain(job);

            lock (_gate)
            {
                _current = null;
                job.HelperSlots = 0;
                while (job.ActiveHelpers > 0)
                    Monitor.Wait(_gate);
            }

            job.Failure?.Throw();
        }
        finally
        {
            Monitor.Exit(_runGate);
        }
    }

    private void EnsureWorkers(int helpers)
    {
        while (_workers.Count < helpers)
        {
            var thread = new Thread(WorkerLoop, WorkerStackSize)
            {
                IsBackground = true,
                Name = $"FreeX recalc worker {_workers.Count + 1}",
            };
            _workers.Add(thread);
            thread.Start();
        }
    }

    private static void Drain(Job job)
    {
        while (true)
        {
            var index = Interlocked.Increment(ref job.Next);
            if (index >= job.Count)
                return;

            try
            {
                job.Body(index);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref job.Failure, ExceptionDispatchInfo.Capture(ex), null);
                // Stop handing out further work; the caller rethrows once everyone is done.
                Interlocked.Exchange(ref job.Next, job.Count);
                return;
            }
        }
    }

    private void WorkerLoop()
    {
        while (true)
        {
            Job job;
            lock (_gate)
            {
                while (true)
                {
                    var candidate = _current;
                    if (candidate is not null &&
                        candidate.HelperSlots > 0 &&
                        Volatile.Read(ref candidate.Next) < candidate.Count - 1)
                    {
                        candidate.HelperSlots--;
                        candidate.ActiveHelpers++;
                        job = candidate;
                        break;
                    }

                    Monitor.Wait(_gate);
                }
            }

            var previousCulture = CultureInfo.CurrentCulture;
            var previousUiCulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentCulture = job.Culture;
                CultureInfo.CurrentUICulture = job.UiCulture;
                Drain(job);
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
                CultureInfo.CurrentUICulture = previousUiCulture;
                lock (_gate)
                {
                    job.ActiveHelpers--;
                    if (job.ActiveHelpers == 0)
                        Monitor.PulseAll(_gate);
                }
            }
        }
    }
}

/// <summary>
/// One run of consecutive cells from a recalculation order whose formulas were evaluated
/// concurrently ahead of time. The engine still applies every result in the original order, so a
/// pass produces exactly the values single-threaded calculation would: no member of a batch is a
/// precedent of another member, and once applying a member changes state that the static
/// dependency graph cannot see (a spill range appears, moves or clears), the remaining
/// precomputed results are discarded and those cells are evaluated again in place.
/// </summary>
internal sealed class ParallelRecalcBatch
{
    private readonly int _start;
    private readonly ScalarValue?[] _results;
    private readonly Exception?[] _failures;
    private readonly bool[] _members;
    private bool _invalidated;

    public ParallelRecalcBatch(int start, int length)
    {
        _start = start;
        End = start + length;
        _results = new ScalarValue?[length];
        _failures = new Exception?[length];
        _members = new bool[length];
    }

    /// <summary>Exclusive end position of the batch within the order.</summary>
    public int End { get; }

    public void MarkMember(int position) => _members[position - _start] = true;

    public void SetResult(int position, ScalarValue result) => _results[position - _start] = result;

    public void SetFailure(int position, Exception failure) => _failures[position - _start] = failure;

    public void InvalidateRemaining() => _invalidated = true;

    public bool TryTake(int position, out ScalarValue? result, out Exception? failure)
    {
        result = null;
        failure = null;
        if (_invalidated || position < _start || position >= End)
            return false;

        var offset = position - _start;
        if (!_members[offset])
            return false;

        result = _results[offset];
        failure = _failures[offset];
        return result is not null || failure is not null;
    }

    /// <summary>True when applying <paramref name="result"/> may change state other members read without a graph edge.</summary>
    public static bool MayChangeUntrackedState(ScalarValue? result) =>
        result is RangeValue || ReferenceEquals(result, ErrorValue.RuntimeCircularSelfReference);
}
