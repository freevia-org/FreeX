using System.Text;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Avalonia;

/// <summary>Selects text across the positioned text runs on a preview page.</summary>
internal sealed class PrintPreviewTextCanvas : Canvas
{
    private static readonly IBrush SelectionHighlight = new SolidColorBrush(Color.FromRgb(173, 214, 255));
    private readonly List<(int InstructionIndex, SelectableTextBlock Block)> _runs = [];
    private readonly List<SelectableTextBlock> _selectedRuns = [];
    private readonly Dictionary<int, PreviewTextSource> _sources = [];
    private readonly Dictionary<SelectableTextBlock, string> _logicalText = [];
    private string? _matchedText;
    private readonly List<IDisposable> _ownedResources = [];
    private bool _runsOrdered;
    private TextPosition? _anchor;
    private TextPosition? _selectionEnd;
    private double? _verticalCaretX;

    public event EventHandler? SelectionChanged;

    public bool HasSelection => _selectedRuns.Count > 0;

    public void Own(IDisposable resource) => _ownedResources.Add(resource);

    public void ReleaseOwnedResources()
    {
        foreach (var resource in _ownedResources)
            resource.Dispose();
        _ownedResources.Clear();
    }

    public PrintPreviewTextCanvas()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        // The page shows the printout, and the PDF/printer path rasterizes text with grayscale
        // antialiasing. Subpixel (LCD) text here gave cell, chart-axis and chart data-table text
        // colored fringes the printed page never has, so the preview and the PDF raster differed
        // wherever a chart carries much text (a data table under a column chart, for example).
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
    }

    public void RegisterText(int instructionIndex, SelectableTextBlock block, PreviewTextSource? source = null)
        => RegisterLogicalText(instructionIndex, block, source, block.Text);

    public void RegisterLogicalText(int instructionIndex, SelectableTextBlock block, PreviewTextSource? source, string? logicalText)
    {
        block.IsHitTestVisible = false;
        block.Focusable = false;
        block.SelectionBrush = SelectionHighlight;
        _runs.Add((instructionIndex, block));
        _logicalText[block] = logicalText ?? block.Text ?? "";
        if (source is not null) _sources[instructionIndex] = source;
        _runsOrdered = false;
    }

    public string GetSelectedText()
    {
        if (_matchedText is not null) return _matchedText;
        var text = new StringBuilder();
        double? lastTop = null;
        PreviewTextSource? previousSource = null;
        var previousEnd = 0;
        foreach (var run in _selectedRuns)
        {
            var top = GetTop(run);
            var entry = _runs.Find(item => ReferenceEquals(item.Block, run));
            _sources.TryGetValue(entry.InstructionIndex, out var source);
            if (source is not null && previousSource?.GroupIndex == source.GroupIndex)
            {
                var start = Math.Clamp(source.Offset + run.SelectionStart, previousEnd, source.Text.Length);
                text.Append(source.Text.AsSpan(previousEnd, start - previousEnd));
            }
            else if (lastTop is { } previousTop)
                text.Append(Math.Abs(previousTop - top) < 2 ? "\t" : Environment.NewLine);
            text.Append(run.SelectedText);
            previousSource = source;
            previousEnd = source is null ? 0 : Math.Clamp(source.Offset + run.SelectionEnd, 0, source.Text.Length);
            lastTop = top;
        }
        return text.ToString();
    }

    public SelectableTextBlock? SelectMatch(PrintPreviewTextMatch match)
    {
        EnsureReadingOrder();
        var run = _runs.FindIndex(entry => entry.InstructionIndex == match.InstructionIndex);
        if (run < 0)
            return null;

        if (match.EndInstructionIndex is { } endIndex && match.EndOffset is { } endOffset &&
            _sources.TryGetValue(match.InstructionIndex, out var source))
        {
            ClearSelection();
            var endRun = _runs.FindIndex(entry => entry.InstructionIndex == endIndex);
            if (endRun < 0) return null;
            _anchor = new(run, match.Start);
            _selectionEnd = new(endRun, endOffset);
            foreach (var entry in _runs.OrderBy(entry => entry.InstructionIndex))
            {
                if (entry.InstructionIndex < match.InstructionIndex || entry.InstructionIndex > endIndex ||
                    !_sources.TryGetValue(entry.InstructionIndex, out var segment) || segment.GroupIndex != source.GroupIndex)
                    continue;
                entry.Block.SelectionStart = entry.InstructionIndex == match.InstructionIndex ? match.Start : 0;
                entry.Block.SelectionEnd = entry.InstructionIndex == endIndex ? endOffset : _logicalText[entry.Block].Length;
                _selectedRuns.Add(entry.Block);
            }
            _matchedText = source.Text.Substring(match.SourceStart ?? (source.Offset + match.Start), match.Length);
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        else
            SetSelection(new TextPosition(run, match.Start), new TextPosition(run, match.Start + match.Length));
        return _runs[run].Block;
    }

    public void ClearSelection() => SetSelection(null, null);

    public void SelectAllText()
    {
        EnsureReadingOrder();
        if (_runs.Count == 0)
            return;

        SetSelection(new TextPosition(0, 0),
            new TextPosition(_runs.Count - 1, _logicalText[_runs[^1].Block].Length));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.A && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            SelectAllText();
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End) ||
            (e.KeyModifiers & ~(KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt)) != 0)
            return;

        EnsureReadingOrder();
        if (_runs.Count == 0)
            return;

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var word = e.KeyModifiers.HasFlag(KeyModifiers.Alt) || control;
        var current = _selectionEnd ?? new TextPosition(0, 0);
        var previous = current;
        if (e.Key is Key.Up or Key.Down)
        {
            current = MoveVertically(current, e.Key == Key.Down);
        }
        else if (!shift && HasSelection && e.Key is Key.Left or Key.Right && !word && !command && _anchor is { } anchor)
        {
            _verticalCaretX = null;
            var ordered = ComparePositions(anchor, current);
            current = e.Key == Key.Left ? (ordered <= 0 ? anchor : current) : (ordered >= 0 ? anchor : current);
        }
        else
        {
            _verticalCaretX = null;
            current = MoveTextPosition(current, e.Key, word, command, control);
        }

        SetSelection(shift ? _anchor ?? previous : current, current);
        e.Handled = true;
    }

    private static int ComparePositions(TextPosition left, TextPosition right) =>
        left.Run != right.Run ? left.Run.CompareTo(right.Run) : left.Offset.CompareTo(right.Offset);

    private TextPosition MoveVertically(TextPosition current, bool down)
    {
        var index = Math.Clamp(current.Run, 0, _runs.Count - 1);
        var block = _runs[index].Block;
        var caret = block.TextLayout.HitTestTextPosition(Math.Clamp(current.Offset, 0, _logicalText[block].Length));
        if (block.TranslatePoint(new Point(caret.X, caret.Y + caret.Height / 2), this) is not { } origin)
            return current;

        var x = _verticalCaretX ??= origin.X;
        var best = current;
        var bestDy = double.PositiveInfinity;
        var bestDx = double.PositiveInfinity;
        for (var i = 0; i < _runs.Count; i++)
        {
            var candidate = _runs[i].Block;
            var layout = candidate.TextLayout;
            var lineTop = 0d;
            foreach (var line in layout.TextLines)
            {
                var start = layout.HitTestTextPosition(line.FirstTextSourceIndex);
                var localCenter = new Point(start.X, lineTop + line.Height / 2);
                lineTop += line.Height;
                if (candidate.TranslatePoint(localCenter, this) is not { } center) continue;
                var dy = (center.Y - origin.Y) * (down ? 1 : -1);
                // Adjacent formatted runs can have slightly different baselines on the same line.
                if (dy <= Math.Min(caret.Height, line.Height) * 0.5) continue;
                if (this.TranslatePoint(new Point(x, center.Y), candidate) is not { } local) continue;
                var hit = layout.HitTestPoint(new Point(local.X, localCenter.Y));
                var position = Math.Clamp(hit.TextPosition, 0, _logicalText[candidate].Length);
                var hitCaret = layout.HitTestTextPosition(position);
                if (candidate.TranslatePoint(new Point(hitCaret.X, hitCaret.Y + hitCaret.Height / 2), this) is not { } hitPoint)
                    continue;
                var dx = Math.Abs(hitPoint.X - x);
                if (dy < bestDy - 2 || (Math.Abs(dy - bestDy) <= 2 && dx < bestDx))
                {
                    best = new TextPosition(i, position);
                    bestDy = dy;
                    bestDx = dx;
                }
            }
        }
        return best;
    }

    private TextPosition MoveTextPosition(TextPosition current, Key key, bool word, bool command, bool control)
    {
        var run = Math.Clamp(current.Run, 0, _runs.Count - 1);
        var text = _logicalText[_runs[run].Block];
        var offset = Math.Clamp(current.Offset, 0, text.Length);
        if (key is Key.Home or Key.End || command && key is Key.Left or Key.Right)
        {
            var end = key is Key.End or Key.Right;
            var lines = _runs[run].Block.TextLayout.TextLines;
            if (!control && lines.Count > 1)
            {
                var lineIndex = 0;
                for (var i = 1; i < lines.Count && lines[i].FirstTextSourceIndex <= offset; i++)
                    lineIndex = i;
                // At the outer edges, continue through adjacent formatted runs in the same group.
                if (end ? lineIndex < lines.Count - 1 : lineIndex > 0)
                {
                    var line = lines[lineIndex];
                    return new TextPosition(run, Math.Clamp(
                        end ? line.FirstTextSourceIndex + line.Length - line.NewLineLength : line.FirstTextSourceIndex,
                        0, text.Length));
                }
            }
            if (control && key is Key.Home or Key.End)
                run = end ? _runs.Count - 1 : 0;
            else if (_sources.TryGetValue(_runs[run].InstructionIndex, out var source))
            {
                // A formatted line can consist of several separately painted runs.
                var step = end ? 1 : -1;
                while (run + step >= 0 && run + step < _runs.Count &&
                    _sources.TryGetValue(_runs[run + step].InstructionIndex, out var adjacent) &&
                    adjacent.GroupIndex == source.GroupIndex)
                    run += step;
            }
            return new TextPosition(run, end ? _logicalText[_runs[run].Block].Length : 0);
        }

        var forward = key == Key.Right;
        // A single logical word can be painted in several differently formatted runs.
        // Navigate in the source text and translate the result back to a painted run.
        if (word && _sources.TryGetValue(_runs[run].InstructionIndex, out var wordSource) &&
            (forward ? wordSource.Offset + offset < wordSource.Text.Length : wordSource.Offset + offset > 0) &&
            wordSource.Offset >= 0 && wordSource.Offset + text.Length <= wordSource.Text.Length &&
            wordSource.Text.AsSpan(wordSource.Offset, text.Length).SequenceEqual(text.AsSpan()))
        {
            var target = MoveWordOffset(wordSource.Text, wordSource.Offset + offset, forward);
            for (var i = 0; i < _runs.Count; i++)
            {
                var entry = _runs[i];
                if (!_sources.TryGetValue(entry.InstructionIndex, out var segment) ||
                    segment.GroupIndex != wordSource.GroupIndex)
                    continue;
                var length = _logicalText[entry.Block].Length;
                var end = segment.Offset + length;
                if (target < segment.Offset || target > end ||
                    (forward && target == end && target < wordSource.Text.Length) ||
                    (!forward && target == segment.Offset && target > 0))
                    continue;
                return new TextPosition(i, target - segment.Offset);
            }
            // The target may be in an unpainted gap. Choose the closest run in
            // the direction of travel within this group.
            var candidates = _runs.Select((entry, i) => (entry, i))
                .Where(item => _sources.TryGetValue(item.entry.InstructionIndex, out var segment) &&
                    segment.GroupIndex == wordSource.GroupIndex)
                .Select(item => (item.i, Segment: _sources[item.entry.InstructionIndex],
                    Length: _logicalText[item.entry.Block].Length))
                .Where(item => forward ? item.Segment.Offset >= target : item.Segment.Offset + item.Length <= target)
                .OrderBy(item => forward ? item.Segment.Offset : -(item.Segment.Offset + item.Length))
                .ToArray();
            if (candidates.Length > 0)
            {
                var candidate = candidates[0];
                return new TextPosition(candidate.i, forward ? 0 : candidate.Length);
            }
            var edge = _runs.Select((entry, i) => (entry, i))
                .Where(item => _sources.TryGetValue(item.entry.InstructionIndex, out var segment) &&
                    segment.GroupIndex == wordSource.GroupIndex)
                .OrderBy(item => _sources[item.entry.InstructionIndex].Offset)
                .ToArray();
            if (edge.Length > 0)
            {
                var item = forward ? edge[^1] : edge[0];
                return new TextPosition(item.i, forward ? _logicalText[item.entry.Block].Length : 0);
            }
        }
        while (forward && offset == text.Length && run + 1 < _runs.Count)
        {
            text = _logicalText[_runs[++run].Block];
            offset = 0;
        }
        while (!forward && offset == 0 && run > 0)
        {
            text = _logicalText[_runs[--run].Block];
            offset = text.Length;
        }

        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var index = Array.BinarySearch(boundaries, offset);
        if (index < 0)
            index = ~index - 1;
        if (word)
            return new TextPosition(run, MoveWordOffset(text, offset, forward));
        index += forward ? 1 : (index >= 0 && boundaries[index] < offset ? 0 : -1);

        return new TextPosition(run, index < 0 ? 0 : index >= boundaries.Length ? text.Length : boundaries[index]);
    }

    private static int MoveWordOffset(string text, int offset, bool forward)
    {
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var index = Array.BinarySearch(boundaries, Math.Clamp(offset, 0, text.Length));
        if (index < 0) index = ~index - 1;
        bool IsWord(int i) => i >= 0 && i < boundaries.Length &&
            (char.IsLetterOrDigit(text, boundaries[i]) || text[boundaries[i]] == '_');
        if (forward)
        {
            while (index < boundaries.Length && IsWord(index)) index++;
            while (index < boundaries.Length && !IsWord(index)) index++;
        }
        else
        {
            if (index >= boundaries.Length || (index >= 0 && boundaries[index] == offset)) index--;
            while (index >= 0 && !IsWord(index)) index--;
            while (index > 0 && IsWord(index - 1)) index--;
        }
        return index < 0 ? 0 : index >= boundaries.Length ? text.Length : boundaries[index];
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        Focus();
        _verticalCaretX = null;
        var hit = HitText(e.GetPosition(this), exact: true);
        if (hit is null)
        {
            ClearSelection();
            return;
        }

        var anchor = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _anchor ?? hit : hit;
        SetSelection(anchor, hit);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            SetSelection(_anchor, HitText(e.GetPosition(this), exact: false));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this || e.InitialPressMouseButton != MouseButton.Left)
            return;

        SetSelection(_anchor, HitText(e.GetPosition(this), exact: false));
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private TextPosition? HitText(Point point, bool exact)
    {
        EnsureReadingOrder();
        var bestRun = -1;
        var bestDistance = double.PositiveInfinity;
        for (var index = 0; index < _runs.Count; index++)
        {
            var block = _runs[index].Block;
            if (exact && !IsVisibleAt(block, point)) continue;
            var local = this.TranslatePoint(point, block);
            if (local is not { } p) continue;
            var bounds = block.Bounds;
            var dx = Math.Max(0, Math.Max(-p.X, p.X - bounds.Width));
            var dy = Math.Max(0, Math.Max(-p.Y, p.Y - bounds.Height));
            var distance = dx * dx + dy * dy;
            if (distance >= bestDistance)
                continue;
            bestRun = index;
            bestDistance = distance;
        }

        if (bestRun < 0 || (exact && bestDistance > 0))
            return null;

        var run = _runs[bestRun].Block;
        var relativePoint = this.TranslatePoint(point, run);
        if (relativePoint is null) return null;
        var hit = run.TextLayout.HitTestPoint(relativePoint.Value);
        return new TextPosition(bestRun, hit.TextPosition);
    }

    private bool IsVisibleAt(Visual visual, Point point)
    {
        // Printed runs can be clipped by their own text box or by a page-body layer.
        // Translate into each visual's coordinates so rotated text follows the same clips.
        for (Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (this.TranslatePoint(point, current) is not { } local || !current.IsVisible)
                return false;
            if (current.Clip is { } clip && !clip.FillContains(local))
                return false;
            if (current.ClipToBounds && !new Rect(current.Bounds.Size).Contains(local))
                return false;
            if (ReferenceEquals(current, this))
                return true;
        }

        return false;
    }

    private void SetSelection(TextPosition? anchor, TextPosition? end)
    {
        if (_anchor == anchor && _selectionEnd == end)
            return;

        _matchedText = null;
        _anchor = anchor;
        _selectionEnd = end;
        foreach (var run in _selectedRuns)
            run.ClearSelection();
        _selectedRuns.Clear();

        if (anchor is { } first && end is { } last && first != last)
        {
            if (first.Run > last.Run || (first.Run == last.Run && first.Offset > last.Offset))
                (first, last) = (last, first);

            for (var index = first.Run; index <= last.Run; index++)
            {
                var run = _runs[index].Block;
                var start = index == first.Run ? first.Offset : 0;
                var stop = index == last.Run ? last.Offset : _logicalText[run].Length;
                if (start >= stop)
                    continue;
                run.SelectionStart = start;
                run.SelectionEnd = stop;
                _selectedRuns.Add(run);
            }
        }

        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EnsureReadingOrder()
    {
        if (_runsOrdered)
            return;

        // Keep the runs of a formatted text unit together when their font sizes differ.
        var anchors = _runs.ToDictionary(entry => entry.InstructionIndex, entry => entry.Block);
        SelectableTextBlock Anchor((int InstructionIndex, SelectableTextBlock Block) entry) =>
            _sources.TryGetValue(entry.InstructionIndex, out var source) && anchors.TryGetValue(source.GroupIndex, out var anchor)
                ? anchor : entry.Block;
        _runs.Sort((left, right) =>
        {
            var leftAnchor = Anchor(left);
            var rightAnchor = Anchor(right);
            var top = GetTop(leftAnchor).CompareTo(GetTop(rightAnchor));
            if (top != 0) return top;
            var column = GetLeft(leftAnchor).CompareTo(GetLeft(rightAnchor));
            return column != 0 ? column : left.InstructionIndex.CompareTo(right.InstructionIndex);
        });
        _runsOrdered = true;
    }

    private readonly record struct TextPosition(int Run, int Offset);
}
