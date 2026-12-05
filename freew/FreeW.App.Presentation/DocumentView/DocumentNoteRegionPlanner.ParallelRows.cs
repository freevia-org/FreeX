using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public static partial class DocumentNoteRegionPlanner
{
    // Private continuation state over the existing captured source units. A selected cell can
    // advance while its parallel peer waits; no bounding text interval is treated as consumed.
    private sealed class ParallelNoteRowState
    {
        private readonly DocumentNoteBlockRange _source;
        private readonly IReadOnlyList<CapturedCantSplitRow> _rows;
        private readonly bool[] _pending;
        private readonly List<IReadOnlyList<int>>[] _gates;
        public int RemainingCount { get; private set; }
        public int FirstRemaining => Array.FindIndex(_pending, pending => pending);
        public ParallelNoteRowState(DocumentNoteBlockRange source, IReadOnlyList<CapturedCantSplitRow> rows)
        {
            _source = source; _rows = rows; RemainingCount = source.Units.Count;
            _pending = Enumerable.Repeat(true, RemainingCount).ToArray();
            _gates = Enumerable.Range(0, RemainingCount).Select(_ => new List<IReadOnlyList<int>>()).ToArray();
            BuildGates();
        }
        public static bool NeedsCellProgress(IReadOnlyList<CapturedCantSplitRow> rows)
        {
            var ordered = rows.OrderBy(row => row.Start).ToArray();
            for (var first = 0; first < ordered.Length; first++)
                for (var second = first + 1; second < ordered.Length && ordered[second].Start < ordered[first].End; second++)
                    if (!ordered[first].Members.IsSubsetOf(ordered[second].Members)
                        && !ordered[second].Members.IsSubsetOf(ordered[first].Members)) return true;
            return false;
        }
        public DocumentNoteBlockRange Range(IEnumerable<int> indices) => new(_source.Projection,
            indices.OrderBy(index => index).Select(index => _source.Units[index]).ToArray());
        public void Consume(IEnumerable<int> indices)
        {
            foreach (var index in indices)
            {
                if (!_pending[index]) throw new InvalidOperationException("A captured note unit cannot be consumed twice.");
                _pending[index] = false; RemainingCount--;
            }
        }
        public IReadOnlyList<int> Select(double capacity, bool freshFrame, Func<IReadOnlyList<int>, double> measure)
        {
            var selected = new HashSet<int>(); var splittable = new HashSet<CapturedCantSplitRow>();
            int[] Ordered(IEnumerable<int> indices) => indices.OrderBy(index => index).ToArray();
            bool Started(CapturedCantSplitRow row) => row.Members.Any(index => !_pending[index]);
            bool Ready(int index, IReadOnlySet<int> proposal) => _gates[index].All(gate =>
                gate.All(previous => previous == index || !_pending[previous] || proposal.Contains(previous)));
            bool ReadyAll(IReadOnlySet<int> proposal) => proposal.All(index => Ready(index, proposal));
            HashSet<int> Whole(CapturedCantSplitRow row, IEnumerable<int> basis) => basis.Concat(row.Members.Where(index => _pending[index])).ToHashSet();
            bool Fresh(CapturedCantSplitRow row, IReadOnlySet<int> proposal) => freshFrame && !row.Members.SelectMany(index => _gates[index])
                .SelectMany(gate => gate).Any(previous => !row.Members.Contains(previous) && proposal.Contains(previous));
            // Preserve the initial-band deferral for every ready parallel row, independent of which
            // column happened to contribute the first scalar unit. Own preceding content is a gate.
            if (!freshFrame)
                foreach (var row in _rows.Where(row => !Started(row)))
                {
                    var whole = Whole(row, selected);
                    if (ReadyAll(whole) && measure(Ordered(whole)) > capacity) return [];
                }
            var progress = true;
            while (progress)
            {
                progress = false;
                for (var index = 0; index < _pending.Length; index++)
                {
                    if (!_pending[index] || selected.Contains(index) || !Ready(index, selected)) continue;
                    HashSet<int>? proposal = null;
                    while (true)
                    {
                        var row = _rows.Where(row => !Started(row) && !splittable.Contains(row) && row.Members.Contains(index))
                            .OrderByDescending(row => row.Members.Count).FirstOrDefault();
                        if (row is null) { proposal = selected.Append(index).ToHashSet(); break; }
                        var whole = Whole(row, selected);
                        if (!ReadyAll(whole)) break;
                        if (measure(Ordered(whole)) <= capacity) { proposal = whole; break; }
                        if (!Fresh(row, selected)) break;
                        splittable.Add(row);
                    }
                    if (proposal is null) continue;
                    var changed = true;
                    while (changed)
                    {
                        changed = false;
                        foreach (var row in _rows.Where(row => !Started(row) && !splittable.Contains(row)))
                        {
                            if (!row.Members.Any(proposal.Contains) || row.Members.All(proposal.Contains)) continue;
                            var whole = Whole(row, proposal);
                            if (ReadyAll(whole) && Fresh(row, proposal) && measure(Ordered(whole)) > capacity)
                                splittable.Add(row);
                            else proposal.UnionWith(row.Members.Where(member => _pending[member]));
                            changed = true;
                        }
                    }
                    if (!ReadyAll(proposal) || measure(Ordered(proposal)) > capacity) continue;
                    if (proposal.Count > selected.Count) { selected = proposal; progress = true; }
                }
            }
            return Ordered(selected);
        }
        private sealed class Phase(object key, bool serial, IReadOnlyList<int>? previous)
        {
            public object Key { get; } = key;
            public bool Serial { get; } = serial;
            public IReadOnlyList<int>? Previous { get; } = previous;
            public List<int> Members { get; } = [];
        }
        private void BuildGates()
        {
            var streams = new Dictionary<object, Phase>(ReferenceEqualityComparer.Instance);
            var padding = new object();
            void Add(object stream, object key, bool serial, int index)
            {
                if (!streams.TryGetValue(stream, out var phase) || !Equals(phase.Key, key))
                {
                    var previous = phase?.Members;
                    streams[stream] = phase = new(key, serial, previous);
                }
                if (phase.Previous is not null) _gates[index].Add(phase.Previous);
                if (phase.Serial && phase.Members.Count > 0 && phase.Members[^1] != index)
                    _gates[index].Add(new[] { phase.Members[^1] });
                if (phase.Members.Count == 0 || phase.Members[^1] != index) phase.Members.Add(index);
            }
            void Visit(DocumentNoteBlockUnit unit, int index)
            {
                if (unit.Source is Table table) Add(table, (unit.FirstTableRow, unit.TableRowCount), false, index);
                if (unit.StructuralCells is { } cells)
                    foreach (var cell in cells)
                    {
                        Add(cell.SourceCell, (object?)cell.Line?.SourceParagraph ?? cell.NestedTable ?? padding,
                            cell.NestedTable is null, index);
                        if (cell.NestedUnits is { } nested) foreach (var child in nested) Visit(child, index);
                    }
                else if (unit.CellLines is { } lines)
                    foreach (var line in lines) Add(line.SourceCell, line.SourceParagraph, true, index);
            }
            for (var index = 0; index < _source.Units.Count; index++)
            {
                var unit = _source.Units[index];
                Add(_source.Projection.Owner, unit.Source, unit.Source is Paragraph, index);
                Visit(unit, index);
            }
        }
    }
}
