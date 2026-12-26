using System.Text;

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
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        Focus();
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
