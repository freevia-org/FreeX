namespace FreeW.Core.Model;

/// <summary>
/// The play/pause/stop state of a <see cref="ReadAloudController"/>. Mirrors Word's Read Aloud toolbar
/// states: <see cref="Stopped"/> (nothing speaking), <see cref="Playing"/> (actively speaking), and
/// <see cref="Paused"/> (a suspended utterance or an admitted slice awaiting explicit Resume).
/// </summary>
public enum ReadAloudState
{
    Stopped,
    Playing,
    Paused
}

/// <summary>
/// A single speakable paragraph or captured paragraph slice, in reading order.
/// <see cref="ParagraphIndex"/> is the host's source-location identifier; legacy extraction supplies
/// the nonempty paragraph ordinal, while captured planners retain their own location mapping.
/// </summary>
public readonly record struct ReadAloudSegment(int ParagraphIndex, string Text);

/// <summary>
/// A thin, audio-free abstraction over a text-to-speech engine, so the <see cref="ReadAloudController"/>
/// state machine is unit-testable without any sound hardware or installed voice. The Windows host supplies
/// a <c>System.Speech</c>-backed implementation; tests supply a fake that records calls.
///
/// The contract is deliberately small and asynchronous-by-convention: <see cref="SpeakAsync"/> begins
/// speaking a segment and the engine must invoke the supplied <c>onCompleted</c> callback exactly once
/// when that segment finishes naturally (not when it is cancelled). <see cref="Stop"/> cancels any
/// in-progress speech without firing the completion callback. <see cref="Pause"/>/<see cref="Resume"/>
/// suspend and continue the current utterance.
/// </summary>
public interface ISpeechEngine
{
    /// <summary>
    /// True when <see cref="Pause"/> and <see cref="Resume"/> suspend and continue the current utterance.
    /// Engines that only provide speak/stop should return false so the controller does not report a
    /// paused state that the backend cannot actually honour.
    /// </summary>
    bool SupportsPause => true;

    /// <summary>
    /// Begins speaking <paramref name="text"/>. The engine invokes <paramref name="onCompleted"/> once,
    /// when (and only when) the utterance finishes on its own. Cancelling via <see cref="Stop"/> must not
    /// invoke the callback.
    /// </summary>
    void SpeakAsync(string text, Action onCompleted);

    /// <summary>Pauses the current utterance (no-op when nothing is speaking).</summary>
    void Pause();

    /// <summary>Resumes a paused utterance (no-op when not paused).</summary>
    void Resume();

    /// <summary>
    /// Attempts to pause the current utterance. The default preserves the original void contract for
    /// engines whose pause operation cannot report failure; process-backed engines should override this
    /// so the controller does not expose a paused state after a failed signal.
    /// </summary>
    bool TryPause()
    {
        if (!SupportsPause)
            return false;

        Pause();
        return true;
    }

    /// <summary>Attempts to resume the current utterance and reports whether the operation succeeded.</summary>
    bool TryResume()
    {
        if (!SupportsPause)
            return false;

        Resume();
        return true;
    }

    /// <summary>Cancels all speech immediately; the pending completion callback must not fire.</summary>
    void Stop();
}

/// <summary>
/// Drives Word's Review &gt; Speech &gt; Read Aloud over a <see cref="TextDocument"/>: it flattens the
/// document into ordered, speakable paragraph segments and walks them through an <see cref="ISpeechEngine"/>
/// one at a time, exposing a Play / Pause / Stop state machine and a progress callback as it advances.
///
/// Pure and UI-free: all speech is delegated to the injected engine, so this class is fully unit-testable
/// (text-extraction order + the state transitions) without audio. Construction never touches a voice, so a
/// machine with no TTS voice installed cannot crash here — robustness lives in the host engine.
///
/// <para><b>Text extraction</b> walks body blocks in reading order. Tables follow logical grid cells,
/// placing nested tables at their authored positions among the cell paragraphs. Absorbed vertical-merge
/// continuations do not contribute a second reading of their preserved payload.
/// Empty / whitespace-only paragraphs are skipped (nothing to read), so the spoken sequence matches what a
/// listener expects.</para>
///
/// <para><b>Start position</b> for the legacy document adapter is an index into the ordered, non-empty
/// segment list. Exact caret suffixes and finite selections are supplied through an admitted
/// <see cref="ReadAloudScope"/>; the controller preserves that scope's text and source guard.</para>
/// </summary>
public sealed class ReadAloudController
{
    private readonly ISpeechEngine _engine;
    private IReadOnlyList<ReadAloudSegment> _segments = [];
    private int _current = -1;
    private ReadAloudScope? _scope;
    private long _generation;
    private long _utterance;
    private bool _completionAccepted, _completionPending, _staged, _pauseRequested;

    /// <summary>Raised after the state changes (host updates the ribbon toggle / status indicator).</summary>
    public event Action? StateChanged;

    /// <summary>
    /// Raised as each segment begins speaking, with the segment about to be spoken. The host can use
    /// <see cref="ReadAloudSegment.ParagraphIndex"/> to highlight or scroll to the matching paragraph.
    /// </summary>
    public event Action<ReadAloudSegment>? SegmentStarted;
    public event Action<ReadAloudProgress>? SegmentProgress;

    public ReadAloudController(ISpeechEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
    }

    /// <summary>The current Play / Pause / Stop state.</summary>
    public ReadAloudState State { get; private set; } = ReadAloudState.Stopped;

    /// <summary>True while speech is playing or paused (i.e. a read-through is active).</summary>
    public bool IsActive => State != ReadAloudState.Stopped;

    /// <summary>True when the current engine can suspend and continue an utterance.</summary>
    public bool SupportsPause => _engine.SupportsPause;

    public bool CanPause => State == ReadAloudState.Playing && (_staged || SupportsPause);

    public bool CanResume => State == ReadAloudState.Paused && (_staged || _completionPending || SupportsPause);

    public bool CanStop => IsActive;

    public bool CanMovePrevious => IsActive && _current >= 0;

    public bool CanMoveNext => IsActive && _current >= 0 && _current < _segments.Count - 1;

    /// <summary>The ordered, non-empty segments queued for the current read-through (empty when stopped).</summary>
    public IReadOnlyList<ReadAloudSegment> Segments => _segments;

    /// <summary>The index (into <see cref="Segments"/>) currently being spoken, or -1 when stopped.</summary>
    public int CurrentSegmentIndex => _current;

    /// <summary>
    /// Flattens <paramref name="document"/> into ordered, non-empty speakable segments, retaining authored
    /// paragraph/nested-table interleaving within each active logical cell. Whitespace-only
    /// paragraphs are omitted. The returned <see cref="ReadAloudSegment.ParagraphIndex"/> is the segment's
    /// position in this list, so it is stable for highlighting.
    /// </summary>
    public static IReadOnlyList<ReadAloudSegment> ExtractSegments(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var segments = new List<ReadAloudSegment>();
        foreach (var paragraph in EnumerateReadingOrder(document.Blocks))
        {
            var text = paragraph.PlainText;
            if (string.IsNullOrWhiteSpace(text))
                continue;
            segments.Add(new ReadAloudSegment(segments.Count, text.Trim()));
        }

        return segments;
    }

    /// <summary>
    /// Maps a renderer caret block to the first speakable segment at or after that body block. Tables count
    /// all non-empty cell paragraphs in reading order, matching <see cref="ExtractSegments"/>. A caret before
    /// the body maps to zero; a caret beyond the body maps one past the final segment and is subsequently
    /// clamped by <see cref="Start"/>.
    /// </summary>
    public static int MapCaretBlockToSegmentIndex(TextDocument document, int caretBlockIndex)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (caretBlockIndex <= 0 || document.Blocks.Count == 0)
            return 0;

        var blocksBeforeCaret = Math.Min(caretBlockIndex, document.Blocks.Count);
        return EnumerateReadingOrder(document.Blocks.Take(blocksBeforeCaret)).Count(IsSpeakable);
    }

    private static IEnumerable<Paragraph> EnumerateReadingOrder(IEnumerable<Block> blocks, int depth = 0)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph paragraph) { yield return paragraph; continue; }
            if (block is not Table table) continue;
            if (depth > 64) throw new InvalidOperationException("Nested body tables are too deep.");
            foreach (var row in table.Rows)
                foreach (var projected in TableGridProjection.ProjectRow(row))
                {
                    if (projected.Cell.VerticalMerge == VerticalMergeState.Continue) continue;
                    // This is the same model ordering primitive used by the native cell renderer and
                    // DOCX writer. Do not normalize missing hints or deduplicate source locations.
                    foreach (var nested in EnumerateReadingOrder(BodyTableCellOrder.Blocks(projected.Cell), depth + 1))
                        yield return nested;
                }
        }
    }

    private static bool IsSpeakable(Paragraph paragraph) =>
        !string.IsNullOrWhiteSpace(paragraph.PlainText);

    /// <summary>
    /// Starts the legacy document adapter from <paramref name="startParagraphIndex"/> (a segment index).
    /// The index is clamped into range; exact UI ranges use the captured-scope overload instead.
    /// Any in-progress read-through is stopped first. A no-op (stays <see cref="ReadAloudState.Stopped"/>)
    /// when the document has no speakable text.
    /// </summary>
    public void Start(TextDocument document, int startParagraphIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(document);

        Start(ExtractSegments(document), startParagraphIndex);
    }

    /// <summary>
    /// Starts a read-through from a precomputed segment plan. Presentation workflows use this overload to
    /// normalize a request once before handing the ordered speech sequence to the controller.
    /// </summary>
    public void Start(IReadOnlyList<ReadAloudSegment> segments, int startParagraphIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(segments);
        Start(new ReadAloudScope(segments, () => true), startParagraphIndex);
    }

    /// <summary>Starts an admitted scope without extracting or normalizing its supplied text.</summary>
    public void Start(ReadAloudScope scope, int startSegmentIndex = 0, bool initiallyPaused = false)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var generation = ++_generation;
        ClearAndStop(generation);
        if (generation != _generation || scope.Segments.Count == 0 || !CheckSource(scope, generation))
            return;

        _scope = scope;
        _segments = scope.Segments;
        _current = Math.Clamp(startSegmentIndex, 0, _segments.Count - 1);
        _staged = true;
        SetState(initiallyPaused ? ReadAloudState.Paused : ReadAloudState.Playing);
        if (generation != _generation || !CheckSource(generation)) return;
        if (!initiallyPaused) SpeakCurrent(generation);
    }

    /// <summary>Pauses the active utterance when the engine supports it.</summary>
    public bool Pause()
    {
        var generation = _generation;
        if (State != ReadAloudState.Playing || !CheckSource(generation))
            return false;

        if (_staged)
        {
            SetState(ReadAloudState.Paused);
            return generation == _generation && State == ReadAloudState.Paused && CheckSource(generation);
        }
        if (!SupportsPause) return false;
        var utterance = _utterance;
        _pauseRequested = true;
        var paused = _engine.TryPause();
        if (!IsCurrent(generation, utterance)) return false;
        _pauseRequested = false;
        if (paused) SetState(ReadAloudState.Paused);
        else if (_completionPending) Advance(generation);
        return paused && IsCurrent(generation, utterance) && State == ReadAloudState.Paused && CheckSource(generation);
    }

    /// <summary>Resumes a paused utterance when the engine supports it.</summary>
    public bool Resume()
    {
        var generation = _generation;
        if (State != ReadAloudState.Paused || !CheckSource(generation))
            return false;

        var utterance = _utterance;
        if (_staged || _completionPending)
        {
            var completed = _completionPending;
            // No utterance exists yet (or it has completed). Keep that fact through the state
            // notification so a reentrant Pause stages silence instead of touching a native engine.
            _staged = true;
            SetState(ReadAloudState.Playing);
            if (!IsCurrent(generation, utterance) || State != ReadAloudState.Playing) return false;
            if (completed) { _staged = false; Advance(generation); }
            else return SpeakCurrent(generation);
            return true;
        }
        if (!SupportsPause || !_engine.TryResume() || !IsCurrent(generation, utterance)) return false;
        _staged = _completionPending; // A backend may complete synchronously while resuming.
        SetState(ReadAloudState.Playing);
        if (!IsCurrent(generation, utterance) || State != ReadAloudState.Playing || !CheckSource(generation)) return false;
        if (IsCurrent(generation, utterance) && _completionPending && State == ReadAloudState.Playing)
        {
            _staged = false;
            Advance(generation);
        }
        return generation == _generation && State != ReadAloudState.Paused;
    }

    /// <summary>
    /// Toggles between playing and paused. Pausing a playing read-through suspends the current utterance;
    /// resuming a paused one continues it. A no-op when stopped (there is nothing to pause/resume).
    /// </summary>
    public void TogglePause()
    {
        switch (State)
        {
            case ReadAloudState.Playing:
                Pause();
                break;
            case ReadAloudState.Paused:
                Resume();
                break;
            case ReadAloudState.Stopped:
            default:
                break;
        }
    }

    /// <summary>Restarts the preceding segment, or the first segment when already at the beginning.</summary>
    public bool MovePrevious()
    {
        if (!CanMovePrevious)
            return false;

        return MoveTo(Math.Max(0, _current - 1));
    }

    /// <summary>Moves to and starts the next segment when one is available.</summary>
    public bool MoveNext()
    {
        if (!CanMoveNext)
        {
            // A disabled endpoint must not keep an invalid source alive when a transport request
            // arrives through a keyboard command or another caller rather than an enabled button.
            if (IsActive) CheckSource(_generation);
            return false;
        }

        return MoveTo(_current + 1);
    }

    /// <summary>Stops the read-through, cancelling any speech and clearing the queue. Idempotent.</summary>
    public void Stop()
    {
        var generation = ++_generation;
        ClearAndStop(generation);
    }

    private void ClearAndStop(long generation)
    {
        var changed = State != ReadAloudState.Stopped;
        ++_utterance;
        _scope = null;
        _segments = [];
        _current = -1;
        _completionAccepted = true;
        _completionPending = _staged = _pauseRequested = false;
        State = ReadAloudState.Stopped;
        // Invalidate state and callbacks before calling a potentially reentrant backend.
        if (changed) _engine.Stop();
        if (changed && generation == _generation) StateChanged?.Invoke();
    }

    private bool SpeakCurrent(long generation)
    {
        if (generation != _generation || State != ReadAloudState.Playing) return false;
        if (_current < 0 || _current >= _segments.Count || !CheckSource(generation))
        {
            if (generation == _generation) Stop();
            return false;
        }

        var utterance = ++_utterance;
        _completionAccepted = false;
        _completionPending = false;
        _staged = true;
        var segment = _segments[_current];
        SegmentStarted?.Invoke(segment);
        if (!IsCurrent(generation, utterance) || State != ReadAloudState.Playing || !CheckSource(generation))
            return false;
        _staged = false;
        if (_engine is ISpeechProgressEngine progressEngine)
        {
            var scope = _scope!;
            var index = _current;
            progressEngine.SpeakAsync(segment.Text,
                range => OnSegmentProgress(generation, utterance, scope, index, segment, range),
                () => OnSegmentCompleted(generation, utterance));
        }
        else _engine.SpeakAsync(segment.Text, () => OnSegmentCompleted(generation, utterance));
        return true;
    }

    private void OnSegmentProgress(long generation, long utterance, ReadAloudScope scope,
        int index, ReadAloudSegment segment, SpeechProgressRange range)
    {
        // Reject stale/paused/malformed reports before consulting a potentially UI-affine witness.
        if (!CanReportProgress(generation, utterance, scope, index) || !range.IsValidFor(segment.Text)
            || !CheckSource(generation) || !CanReportProgress(generation, utterance, scope, index)) return;
        var handlers = SegmentProgress;
        if (handlers is null) return;
        var progress = new ReadAloudProgress(scope, index, segment, range);
        foreach (Action<ReadAloudProgress> subscriber in handlers.GetInvocationList())
        {
            if (!CanReportProgress(generation, utterance, scope, index)) return;
            subscriber(progress);
            // An earlier observer may restart an identical scope or change its source in-place.
            if (!CanReportProgress(generation, utterance, scope, index) || !CheckSource(generation)) return;
        }
    }

    private bool CanReportProgress(long generation, long utterance, ReadAloudScope scope, int index) =>
        IsCurrent(generation, utterance) && State == ReadAloudState.Playing && !_staged && !_pauseRequested
        && !_completionAccepted && ReferenceEquals(_scope, scope) && _current == index;

    private bool MoveTo(int segmentIndex)
    {
        if (!CheckSource(_generation)) return false;
        var generation = ++_generation;
        ++_utterance;
        _completionAccepted = true;
        _completionPending = _pauseRequested = false;
        _staged = true;
        _current = segmentIndex;
        _engine.Stop();
        if (generation != _generation) return false;
        if (State == ReadAloudState.Paused)
            SetState(ReadAloudState.Playing);
        return SpeakCurrent(generation);
    }

    // Invoked by the engine when a segment finishes naturally. Advance to the next segment (if still
    // playing — a Stop in between clears the queue and we must not resurrect it); otherwise we are done.
    private void OnSegmentCompleted(long generation, long utterance)
    {
        // Hosts serialize transport and engine callbacks (Mac uses the UI dispatcher). Tokens also
        // reject queued, duplicate and reentrant callbacks; this is not a general concurrent lock.
        // Check identity/state before a source guard, which can be UI-affine in a renderer.
        if (!IsCurrent(generation, utterance) || _completionAccepted || !IsActive)
            return;

        _completionAccepted = true;
        if (State == ReadAloudState.Paused || _pauseRequested)
        {
            _completionPending = true;
            return;
        }
        Advance(generation);
    }

    private void Advance(long generation)
    {
        if (generation != _generation || State != ReadAloudState.Playing || !CheckSource(generation)) return;
        _completionPending = false;
        _current++;
        if (_current >= _segments.Count)
        {
            Stop();
            return;
        }

        SpeakCurrent(generation);
    }

    private bool IsCurrent(long generation, long utterance) => generation == _generation && utterance == _utterance;

    private bool CheckSource(long generation) =>
        generation == _generation && IsActive && _scope is { } scope && CheckSource(scope, generation);

    private bool CheckSource(ReadAloudScope scope, long generation)
    {
        if (generation != _generation) return false;
        var current = scope.IsCurrent;
        if (generation != _generation) return false;
        if (!current) Stop();
        return current;
    }

    private void SetState(ReadAloudState state)
    {
        if (State == state)
            return;
        State = state;
        StateChanged?.Invoke();
    }
}
